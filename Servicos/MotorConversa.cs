using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using BotWppLeads.Modelos;

namespace BotWppLeads.Servicos;

/// <summary>Etapas da triagem com cada cliente.</summary>
public enum EtapaConversa
{
    Inicio,
    AguardandoOpcao,
    AguardandoNome,
    AguardandoConsentimento,
    AguardandoDescricao,
    AguardandoUrgencia,
    PosAtendimento,
    ComHumano
}

/// <summary>Estado da conversa de um telefone (fica em memória).</summary>
public sealed class SessaoConversa
{
    public EtapaConversa Etapa { get; set; } = EtapaConversa.Inicio;
    public string? Nome { get; set; }
    public OpcaoFluxo? OpcaoEscolhida { get; set; }
    public bool? ConsentimentoLgpd { get; set; }
    public string? DescricaoCaso { get; set; }
    public OpcaoUrgencia? Urgencia { get; set; }

    /// <summary>Evita processar duas mensagens do mesmo cliente ao mesmo tempo.</summary>
    public SemaphoreSlim Trava { get; } = new(1, 1);

    public void LimparCaso(bool limparNome = false)
    {
        OpcaoEscolhida = null;
        ConsentimentoLgpd = null;
        DescricaoCaso = null;
        Urgencia = null;
        if (limparNome)
            Nome = null;
    }
}

/// <summary>
/// Máquina de estados da triagem jurídica:
/// boas-vindas → tipo de caso → nome → consentimento LGPD →
/// breve descrição → urgência → registro → resposta sem parecer jurídico
/// → falar com a advogada (handoff).
/// Sem consentimento, nada é persistido.
/// Não conhece WhatsApp nem HTTP: recebe texto e devolve MensagemSaida,
/// por isso o mesmo motor roda no webhook real e no /simular.
/// </summary>
public sealed class MotorConversa
{
    private const string IdHumano = "humano";
    private const string IdMenu = "menu";
    private const string IdConsentimentoSim = "consentimento-sim";
    private const string IdConsentimentoNao = "consentimento-nao";
    private const int TamanhoMaximoDescricao = 500;

    private readonly CarregadorFluxo _carregadorFluxo;
    private readonly IRepositorioLeads _leads;
    private readonly ILogger<MotorConversa> _log;
    private readonly ConcurrentDictionary<string, SessaoConversa> _sessoes = new();

    public MotorConversa(CarregadorFluxo carregadorFluxo, IRepositorioLeads leads, ILogger<MotorConversa> log)
    {
        _carregadorFluxo = carregadorFluxo;
        _leads = leads;
        _log = log;
    }

    public async Task<IReadOnlyList<MensagemSaida>> ProcessarAsync(string telefone, string texto)
    {
        var numero = SomenteDigitos(telefone);
        // 20 = tamanho da coluna Telefone no PostgreSQL (BotDbContext).
        if (numero.Length == 0 || numero.Length > 20)
            throw new ArgumentException("Telefone inválido.", nameof(telefone));

        var sessao = _sessoes.GetOrAdd(numero, _ => new SessaoConversa());

        await sessao.Trava.WaitAsync();
        try
        {
            return await ProcessarInternoAsync(numero, sessao, (texto ?? string.Empty).Trim());
        }
        finally
        {
            sessao.Trava.Release();
        }
    }

    private async Task<IReadOnlyList<MensagemSaida>> ProcessarInternoAsync(
        string telefone, SessaoConversa sessao, string texto)
    {
        var fluxo = _carregadorFluxo.Obter();
        var normalizado = Normalizar(texto);

        // Com atendimento humano assumido, o bot para de responder.
        // Só volta se o próprio cliente pedir o menu de novo.
        if (sessao.Etapa == EtapaConversa.ComHumano && !EhComandoMenu(normalizado))
            return Array.Empty<MensagemSaida>();

        if (EhComandoMenu(normalizado) && sessao.Etapa != EtapaConversa.Inicio)
        {
            sessao.LimparCaso(limparNome: sessao.ConsentimentoLgpd == false);
            sessao.Etapa = EtapaConversa.AguardandoOpcao;
            return new[] { Menu(fluxo) };
        }

        switch (sessao.Etapa)
        {
            case EtapaConversa.Inicio:
            case EtapaConversa.ComHumano: // chegou aqui pedindo o menu
                sessao.LimparCaso();
                sessao.Etapa = EtapaConversa.AguardandoOpcao;
                return new[]
                {
                    MensagemSaida.DeTexto(Preencher(fluxo.MensagemBoasVindas, fluxo, sessao)),
                    Menu(fluxo)
                };

            case EtapaConversa.AguardandoOpcao:
                return TratarEscolhaDeOpcao(sessao, fluxo, texto, normalizado);

            case EtapaConversa.AguardandoNome:
                return TratarNome(sessao, fluxo, texto);

            case EtapaConversa.AguardandoConsentimento:
                return TratarConsentimento(sessao, fluxo, texto, normalizado);

            case EtapaConversa.AguardandoDescricao:
                return TratarDescricao(sessao, fluxo, texto, normalizado);

            case EtapaConversa.AguardandoUrgencia:
                return await TratarUrgenciaAsync(telefone, sessao, fluxo, texto, normalizado);

            case EtapaConversa.PosAtendimento:
                return await TratarPosAtendimentoAsync(telefone, sessao, fluxo, normalizado);

            default:
                sessao.Etapa = EtapaConversa.AguardandoOpcao;
                return new[] { Menu(fluxo) };
        }
    }

    private IReadOnlyList<MensagemSaida> TratarEscolhaDeOpcao(
        SessaoConversa sessao, FluxoConversa fluxo, string texto, string normalizado)
    {
        var opcao = EncontrarOpcao(fluxo, texto, normalizado);
        if (opcao is null)
        {
            return new[]
            {
                MensagemSaida.DeMenu(
                    Preencher(fluxo.MensagemOpcaoInvalida, fluxo, sessao),
                    OpcoesDoMenu(fluxo))
            };
        }

        sessao.OpcaoEscolhida = opcao;

        // Se já sabemos o nome (cliente voltou ao menu), vai direto ao consentimento.
        if (!string.IsNullOrWhiteSpace(sessao.Nome))
            return PerguntarConsentimento(sessao, fluxo);

        sessao.Etapa = EtapaConversa.AguardandoNome;
        return new[] { MensagemSaida.DeTexto(Preencher(fluxo.PerguntaNome, fluxo, sessao)) };
    }

    private IReadOnlyList<MensagemSaida> TratarNome(
        SessaoConversa sessao, FluxoConversa fluxo, string texto)
    {
        var nome = texto.Trim();
        if (nome.Length < 2 || !nome.Any(char.IsLetter))
            return new[] { MensagemSaida.DeTexto(Preencher(fluxo.MensagemNomeInvalido, fluxo, sessao)) };

        // Nome fica só na sessão até haver consentimento para registrar.
        // Corta em 150 = tamanho da coluna Nome no PostgreSQL (BotDbContext),
        // para um nome gigante não derrubar o registro do lead.
        sessao.Nome = Cortar(nome, 150);
        return PerguntarConsentimento(sessao, fluxo);
    }

    private IReadOnlyList<MensagemSaida> PerguntarConsentimento(
        SessaoConversa sessao, FluxoConversa fluxo)
    {
        sessao.Etapa = EtapaConversa.AguardandoConsentimento;
        return new[]
        {
            MensagemSaida.DeMenu(
                Preencher(fluxo.PerguntaConsentimento, fluxo, sessao),
                new[]
                {
                    new OpcaoMensagem(IdConsentimentoSim, "Sim, pode registrar", string.Empty),
                    new OpcaoMensagem(IdConsentimentoNao, "Não, prefiro não", string.Empty)
                })
        };
    }

    private IReadOnlyList<MensagemSaida> TratarConsentimento(
        SessaoConversa sessao, FluxoConversa fluxo, string texto, string normalizado)
    {
        var resposta = InterpretarSimNao(texto, normalizado);
        if (resposta is null)
            return PerguntarConsentimento(sessao, fluxo);

        sessao.ConsentimentoLgpd = resposta.Value;

        if (!resposta.Value)
        {
            // Sem consentimento: não coleta descrição e não persiste nada.
            sessao.Etapa = EtapaConversa.PosAtendimento;
            return new[]
            {
                MensagemSaida.DeTexto(Preencher(fluxo.MensagemSemConsentimento, fluxo, sessao)),
                MenuPosAtendimento(fluxo, sessao)
            };
        }

        sessao.Etapa = EtapaConversa.AguardandoDescricao;
        return new[] { MensagemSaida.DeTexto(Preencher(fluxo.PerguntaDescricao, fluxo, sessao)) };
    }

    private IReadOnlyList<MensagemSaida> TratarDescricao(
        SessaoConversa sessao, FluxoConversa fluxo, string texto, string normalizado)
    {
        var prefereExplicarDepois =
            normalizado.Contains("prefiro explicar") ||
            normalizado is "pular" or "depois" or "explico depois";

        if (!prefereExplicarDepois && texto.Trim().Length < 10)
            return new[] { MensagemSaida.DeTexto(Preencher(fluxo.MensagemDescricaoInvalida, fluxo, sessao)) };

        // Guarda só um resumo curto; documentos e dados sensíveis ficam fora do bot.
        sessao.DescricaoCaso = prefereExplicarDepois
            ? "Cliente preferiu explicar diretamente à advogada."
            : Cortar(texto.Trim(), TamanhoMaximoDescricao);

        sessao.Etapa = EtapaConversa.AguardandoUrgencia;
        return new[] { MenuUrgencia(fluxo, sessao) };
    }

    private async Task<IReadOnlyList<MensagemSaida>> TratarUrgenciaAsync(
        string telefone, SessaoConversa sessao, FluxoConversa fluxo, string texto, string normalizado)
    {
        var urgencia = EncontrarUrgencia(fluxo, texto, normalizado);
        if (urgencia is null)
        {
            return new[]
            {
                MensagemSaida.DeMenu(
                    Preencher(fluxo.MensagemUrgenciaInvalida, fluxo, sessao),
                    OpcoesDeUrgencia(fluxo))
            };
        }

        sessao.Urgencia = urgencia;
        return await ConcluirAtendimentoAsync(telefone, sessao, fluxo);
    }

    /// <summary>Registra o lead (só com consentimento) e responde sem parecer jurídico.</summary>
    private async Task<IReadOnlyList<MensagemSaida>> ConcluirAtendimentoAsync(
        string telefone, SessaoConversa sessao, FluxoConversa fluxo)
    {
        var opcao = sessao.OpcaoEscolhida
            ?? throw new InvalidOperationException("ConcluirAtendimento sem opção escolhida.");
        var nome = sessao.Nome ?? string.Empty;

        if (sessao.ConsentimentoLgpd != true)
            throw new InvalidOperationException("Triagem concluída sem consentimento LGPD.");

        var status = opcao.FalarComHumano ? "aguardando-atendimento" : "novo";
        await _leads.SalvarOuAtualizarAsync(new RegistroLead(
            Nome: nome,
            Telefone: telefone,
            OpcaoId: opcao.Id,
            OpcaoTitulo: opcao.Titulo,
            DescricaoCaso: sessao.DescricaoCaso ?? string.Empty,
            Urgencia: sessao.Urgencia?.Titulo ?? string.Empty,
            ConsentimentoLgpd: true,
            Status: status));

        if (opcao.FalarComHumano)
        {
            sessao.Etapa = EtapaConversa.ComHumano;
            _log.LogInformation("Handoff: caso {Opcao} aguardando a advogada.", opcao.Id);
            return new[] { MensagemSaida.DeTexto(Preencher(fluxo.MensagemHumano, fluxo, sessao)) };
        }

        sessao.Etapa = EtapaConversa.PosAtendimento;
        return new[]
        {
            MensagemSaida.DeTexto(Preencher(opcao.Resposta, fluxo, sessao)),
            MensagemSaida.DeTexto(Preencher(fluxo.MensagemFinal, fluxo, sessao)),
            MenuPosAtendimento(fluxo, sessao)
        };
    }

    private async Task<IReadOnlyList<MensagemSaida>> TratarPosAtendimentoAsync(
        string telefone, SessaoConversa sessao, FluxoConversa fluxo, string normalizado)
    {
        if (normalizado == IdHumano || normalizado.Contains("advogada") ||
            normalizado.Contains("atendente") || normalizado.Contains("humano"))
        {
            sessao.Etapa = EtapaConversa.ComHumano;

            if (sessao.ConsentimentoLgpd == true)
            {
                await _leads.AtualizarStatusAsync(telefone, "aguardando-atendimento");
                _log.LogInformation("Handoff pós-triagem registrado.");
                return new[] { MensagemSaida.DeTexto(Preencher(fluxo.MensagemHumano, fluxo, sessao)) };
            }

            _log.LogInformation("Handoff sem registro, por falta de consentimento.");
            return new[] { MensagemSaida.DeTexto(Preencher(fluxo.MensagemHumanoSemRegistro, fluxo, sessao)) };
        }

        if (normalizado == IdMenu || normalizado.Contains("menu") || normalizado.Contains("voltar"))
        {
            sessao.LimparCaso(limparNome: sessao.ConsentimentoLgpd == false);
            sessao.Etapa = EtapaConversa.AguardandoOpcao;
            return new[] { Menu(fluxo) };
        }

        return new[] { MenuPosAtendimento(fluxo, sessao) };
    }

    private static MensagemSaida Menu(FluxoConversa fluxo) =>
        MensagemSaida.DeMenu(fluxo.PerguntaMenu, OpcoesDoMenu(fluxo));

    private static MensagemSaida MenuUrgencia(FluxoConversa fluxo, SessaoConversa sessao) =>
        MensagemSaida.DeMenu(
            Preencher(fluxo.PerguntaUrgencia, fluxo, sessao),
            OpcoesDeUrgencia(fluxo));

    private static MensagemSaida MenuPosAtendimento(FluxoConversa fluxo, SessaoConversa sessao) =>
        MensagemSaida.DeMenu(
            Preencher(fluxo.PerguntaPosAtendimento, fluxo, sessao),
            new[]
            {
                new OpcaoMensagem(IdHumano, "Falar com a advogada", string.Empty),
                new OpcaoMensagem(IdMenu, "Voltar ao menu", string.Empty)
            });

    private static List<OpcaoMensagem> OpcoesDoMenu(FluxoConversa fluxo) =>
        fluxo.Opcoes
            .Select(o => new OpcaoMensagem(o.Id, o.Titulo, o.Descricao))
            .ToList();

    private static List<OpcaoMensagem> OpcoesDeUrgencia(FluxoConversa fluxo) =>
        fluxo.OpcoesUrgencia
            .Select(o => new OpcaoMensagem(o.Id, o.Titulo, o.Descricao))
            .ToList();

    private static bool? InterpretarSimNao(string texto, string normalizado)
    {
        if (string.Equals(texto.Trim(), IdConsentimentoSim, StringComparison.OrdinalIgnoreCase) ||
            normalizado is "sim" or "autorizo" or "pode" or "pode registrar" or "concordo")
            return true;

        if (string.Equals(texto.Trim(), IdConsentimentoNao, StringComparison.OrdinalIgnoreCase) ||
            normalizado is "nao" or "não" or "prefiro nao" or "nao autorizo" or "não autorizo")
            return false;

        return null;
    }

    /// <summary>
    /// Aceita a opção pelo id (clique), pelo número digitado ou por parte do título.
    /// </summary>
    private static OpcaoFluxo? EncontrarOpcao(FluxoConversa fluxo, string texto, string normalizado)
    {
        var porId = fluxo.Opcoes.FirstOrDefault(o =>
            string.Equals(o.Id, texto.Trim(), StringComparison.OrdinalIgnoreCase));
        if (porId is not null)
            return porId;

        if (int.TryParse(texto.Trim(), out var numero) &&
            numero >= 1 && numero <= fluxo.Opcoes.Count)
            return fluxo.Opcoes[numero - 1];

        if (normalizado.Length >= 3)
        {
            return fluxo.Opcoes.FirstOrDefault(o =>
                Normalizar(o.Titulo).Contains(normalizado) ||
                normalizado.Contains(Normalizar(o.Titulo)));
        }

        return null;
    }

    private static OpcaoUrgencia? EncontrarUrgencia(FluxoConversa fluxo, string texto, string normalizado)
    {
        var porId = fluxo.OpcoesUrgencia.FirstOrDefault(o =>
            string.Equals(o.Id, texto.Trim(), StringComparison.OrdinalIgnoreCase));
        if (porId is not null)
            return porId;

        if (int.TryParse(texto.Trim(), out var numero) &&
            numero >= 1 && numero <= fluxo.OpcoesUrgencia.Count)
            return fluxo.OpcoesUrgencia[numero - 1];

        if (normalizado.Contains("urgente") || normalizado.Contains("prazo") ||
            normalizado.Contains("notificacao") || normalizado.Contains("citacao"))
            return fluxo.OpcoesUrgencia.FirstOrDefault(o => o.Id == "urgente");

        if (normalizado.Length >= 3)
        {
            return fluxo.OpcoesUrgencia.FirstOrDefault(o =>
                Normalizar(o.Titulo).Contains(normalizado) ||
                normalizado.Contains(Normalizar(o.Titulo)));
        }

        return null;
    }

    private static bool EhComandoMenu(string normalizado) =>
        normalizado is "menu" or "reiniciar" or "inicio" or "comecar" or "voltar ao menu";

    /// <summary>Troca {nome}, {negocio} e {opcao} nos textos do fluxo.</summary>
    private static string Preencher(string modelo, FluxoConversa fluxo, SessaoConversa sessao)
    {
        var primeiroNome = (sessao.Nome ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault() ?? string.Empty;

        return modelo
            .Replace("{nome}", primeiroNome)
            .Replace("{negocio}", fluxo.NomeNegocio)
            .Replace("{opcao}", sessao.OpcaoEscolhida?.Titulo ?? string.Empty);
    }

    private static string Cortar(string valor, int maximo) =>
        valor.Length <= maximo ? valor : valor[..maximo];

    private static string SomenteDigitos(string valor) =>
        new(valor.Where(char.IsDigit).ToArray());

    /// <summary>Minúsculas e sem acento, para comparar o que o cliente digitou.</summary>
    private static string Normalizar(string valor)
    {
        var decomposto = valor.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposto.Length);

        foreach (var c in decomposto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }

        return sb.ToString();
    }
}
