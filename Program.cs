using System.Text.Json;
using BotWppLeads.Configuracao;
using BotWppLeads.Dados;
using BotWppLeads.Servicos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

// Bot de WhatsApp para triagem de leads de advocacia imobiliária
// (WhatsApp Cloud API oficial da Meta).
// Endpoints:
//   GET  /          -> status simples
//   GET  /saude     -> health check
//   GET  /webhook   -> verificação do webhook pela Meta
//   POST /webhook   -> mensagens recebidas do WhatsApp
//   POST /simular   -> testa a conversa sem WhatsApp ({ telefone, texto })
//   GET  /leads     -> lista os leads (cabeçalho X-Chave-Api)
//
// Persistência: com ConnectionStrings:Padrao definida usa PostgreSQL
// (EF Core/Npgsql); sem connection string, usa data/leads.json.

var builder = WebApplication.CreateBuilder(args);

// Configuração (appsettings.json + variáveis de ambiente).
builder.Services.Configure<OpcoesWhatsApp>(builder.Configuration.GetSection("WhatsApp"));
builder.Services.Configure<OpcoesAdmin>(builder.Configuration.GetSection("Admin"));
builder.Services.Configure<OpcoesArquivos>(builder.Configuration.GetSection("Arquivos"));

var arquivos = builder.Configuration.GetSection("Arquivos").Get<OpcoesArquivos>() ?? new OpcoesArquivos();
var caminhoFluxo = ResolverCaminho(builder.Environment.ContentRootPath, arquivos.CaminhoFluxo);
var caminhoLeads = ResolverCaminho(builder.Environment.ContentRootPath, arquivos.CaminhoLeads);
var connectionString = builder.Configuration.GetConnectionString("Padrao");
var usarPostgres = !string.IsNullOrWhiteSpace(connectionString);

builder.Services.AddSingleton(sp => new CarregadorFluxo(
    caminhoFluxo, sp.GetRequiredService<ILogger<CarregadorFluxo>>()));

if (usarPostgres)
{
    builder.Services.AddDbContextFactory<BotDbContext>(opcoes =>
        opcoes.UseNpgsql(connectionString));
    builder.Services.AddSingleton<IRepositorioLeads, RepositorioLeadsBanco>();
}
else
{
    builder.Services.AddSingleton<IRepositorioLeads>(sp => new RepositorioLeadsJson(
        caminhoLeads, sp.GetRequiredService<ILogger<RepositorioLeadsJson>>()));
}

builder.Services.AddSingleton<MotorConversa>();
builder.Services.AddHttpClient<ClienteWhatsApp>();

var app = builder.Build();

if (usarPostgres)
{
    // Cria o banco/tabelas se ainda não existirem. Para evoluir o schema
    // com histórico, troque por migrations (passo a passo no README).
    var fabrica = app.Services.GetRequiredService<IDbContextFactory<BotDbContext>>();
    await using var db = await fabrica.CreateDbContextAsync();
    await db.Database.EnsureCreatedAsync();
    app.Logger.LogInformation("Persistência: PostgreSQL (EF Core/Npgsql).");
}
else
{
    app.Logger.LogWarning(
        "Sem ConnectionStrings:Padrao; usando fallback em arquivo JSON ({Caminho}).",
        caminhoLeads);
}

app.MapGet("/", (ClienteWhatsApp whats) => Results.Json(new
{
    servico = "Bot de triagem de leads de advocacia imobiliária no WhatsApp",
    status = "no ar",
    whatsAppConfigurado = whats.Configurado,
    persistencia = usarPostgres ? "postgresql" : "arquivo-json",
    teste = "POST /simular com { \"telefone\": \"5531999999999\", \"texto\": \"oi\" }"
}));

app.MapGet("/saude", () => Results.Json(new { status = "ok" }));

// Verificação do webhook: a Meta chama com hub.mode, hub.verify_token
// e hub.challenge; devolvemos o challenge se o token conferir.
app.MapGet("/webhook", (HttpRequest requisicao, IOptions<OpcoesWhatsApp> opcoes) =>
{
    var modo = requisicao.Query["hub.mode"].ToString();
    var token = requisicao.Query["hub.verify_token"].ToString();
    var desafio = requisicao.Query["hub.challenge"].ToString();

    var tokenEsperado = opcoes.Value.TokenVerificacao;
    if (modo == "subscribe" &&
        !string.IsNullOrWhiteSpace(tokenEsperado) &&
        string.Equals(token, tokenEsperado, StringComparison.Ordinal))
    {
        return Results.Text(desafio, "text/plain");
    }

    return Results.StatusCode(StatusCodes.Status403Forbidden);
});

// Mensagens recebidas: processa no motor e responde pela Graph API.
app.MapPost("/webhook", async (
    HttpRequest requisicao,
    MotorConversa motor,
    ClienteWhatsApp whats,
    IOptions<OpcoesWhatsApp> opcoes,
    ILogger<Program> log) =>
{
    string corpo;
    using (var leitor = new StreamReader(requisicao.Body))
        corpo = await leitor.ReadToEndAsync();

    // Se o App Secret estiver configurado, exige assinatura válida da Meta.
    var segredo = opcoes.Value.SegredoApp;
    if (!string.IsNullOrWhiteSpace(segredo))
    {
        var assinatura = requisicao.Headers["X-Hub-Signature-256"].ToString();
        if (!ValidadorAssinaturaMeta.Validar(corpo, assinatura, segredo))
        {
            log.LogWarning("Webhook recusado: assinatura inválida.");
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }
    }

    try
    {
        using var documento = JsonDocument.Parse(corpo);
        var mensagens = InterpretadorWebhook.ExtrairMensagens(documento.RootElement);

        foreach (var mensagem in mensagens)
        {
            // Erro numa mensagem não pode engolir as outras do mesmo
            // payload: respondemos 200 e a Meta não reenvia o evento.
            try
            {
                if (mensagem.Texto is null)
                {
                    await whats.EnviarTextoAsync(
                        mensagem.Telefone,
                        "Consigo ler só mensagens de texto por aqui. Pode me escrever o que você precisa? 😊");
                    continue;
                }

                var respostas = await motor.ProcessarAsync(mensagem.Telefone, mensagem.Texto);
                foreach (var resposta in respostas)
                    await whats.EnviarAsync(mensagem.Telefone, resposta);
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Erro ao processar mensagem do webhook.");
            }
        }
    }
    catch (Exception ex)
    {
        // Responde 200 mesmo com erro interno para a Meta não reenviar
        // o mesmo evento em loop; o erro fica registrado no log.
        // Não registramos o corpo do webhook: pode conter dados do cliente.
        log.LogError(ex, "Erro ao processar webhook.");
    }

    return Results.Ok();
});

// Simulador local: mesma conversa, sem precisar do WhatsApp.
app.MapPost("/simular", async (RequisicaoSimulacao requisicao, MotorConversa motor) =>
{
    if (string.IsNullOrWhiteSpace(requisicao.Telefone) ||
        string.IsNullOrWhiteSpace(requisicao.Texto))
    {
        return Results.BadRequest(new { erro = "Informe telefone e texto." });
    }

    try
    {
        var respostas = await motor.ProcessarAsync(requisicao.Telefone, requisicao.Texto);
        return Results.Json(new
        {
            telefone = requisicao.Telefone,
            respostas = respostas.Select(r => new
            {
                tipo = r.Tipo,
                texto = r.Texto,
                opcoes = r.Opcoes.Select(o => new
                {
                    id = o.Id,
                    titulo = o.Titulo,
                    descricao = o.Descricao
                })
            })
        });
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { erro = ex.Message });
    }
});

// Lista os leads capturados. Protegido por chave simples de configuração.
app.MapGet("/leads", async (
    HttpRequest requisicao,
    IRepositorioLeads leads,
    IOptions<OpcoesAdmin> opcoes) =>
{
    var chaveEsperada = opcoes.Value.ChaveApi;
    var chaveInformada = requisicao.Headers["X-Chave-Api"].ToString();

    if (string.IsNullOrWhiteSpace(chaveEsperada) ||
        !string.Equals(chaveInformada, chaveEsperada, StringComparison.Ordinal))
    {
        return Results.StatusCode(StatusCodes.Status401Unauthorized);
    }

    var lista = await leads.ListarAsync();
    var status = requisicao.Query["status"].ToString();
    if (!string.IsNullOrWhiteSpace(status))
        lista = lista.Where(l => string.Equals(l.Status, status, StringComparison.OrdinalIgnoreCase)).ToList();

    return Results.Json(new { total = lista.Count, leads = lista });
});

app.Run();

static string ResolverCaminho(string raiz, string caminho) =>
    Path.IsPathRooted(caminho) ? caminho : Path.Combine(raiz, caminho);

/// <summary>Corpo do POST /simular.</summary>
public sealed record RequisicaoSimulacao(string Telefone, string Texto);
