using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BotWppLeads.Configuracao;
using BotWppLeads.Modelos;
using Microsoft.Extensions.Options;

namespace BotWppLeads.Servicos;

/// <summary>
/// Envia mensagens pela WhatsApp Cloud API oficial da Meta (Graph API).
/// Token e Phone Number ID vêm da configuração/variáveis de ambiente.
/// Sem configuração, apenas registra aviso no log (o /simular segue funcionando).
/// </summary>
public sealed class ClienteWhatsApp
{
    private readonly HttpClient _http;
    private readonly OpcoesWhatsApp _opcoes;
    private readonly ILogger<ClienteWhatsApp> _log;

    public ClienteWhatsApp(HttpClient http, IOptions<OpcoesWhatsApp> opcoes, ILogger<ClienteWhatsApp> log)
    {
        _http = http;
        _opcoes = opcoes.Value;
        _log = log;
    }

    public bool Configurado =>
        !string.IsNullOrWhiteSpace(_opcoes.TokenAcesso) &&
        !string.IsNullOrWhiteSpace(_opcoes.IdNumeroTelefone);

    public Task<bool> EnviarTextoAsync(string telefone, string texto) =>
        EnviarAsync(telefone, MensagemSaida.DeTexto(texto));

    public async Task<bool> EnviarAsync(string telefone, MensagemSaida mensagem)
    {
        if (!Configurado)
        {
            _log.LogWarning(
                "WhatsApp não configurado (token/phone number id vazios); mensagem para {Telefone} não enviada. Use o /simular para testar.",
                telefone);
            return false;
        }

        var payload = MontarPayload(telefone, mensagem);
        var url = $"https://graph.facebook.com/{_opcoes.VersaoApi}/{_opcoes.IdNumeroTelefone}/messages";

        using var requisicao = new HttpRequestMessage(HttpMethod.Post, url);
        requisicao.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _opcoes.TokenAcesso);
        requisicao.Content = new StringContent(
            JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        try
        {
            using var resposta = await _http.SendAsync(requisicao);
            if (resposta.IsSuccessStatusCode)
                return true;

            var corpo = await resposta.Content.ReadAsStringAsync();
            _log.LogError(
                "Graph API respondeu {Status} ao enviar para {Telefone}: {Corpo}",
                (int)resposta.StatusCode, telefone, corpo);
            return false;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Falha de rede ao enviar mensagem para {Telefone}.", telefone);
            return false;
        }
    }

    /// <summary>
    /// Monta o JSON no formato da Cloud API para texto, botões ou lista.
    /// Limites da Meta: título de botão até 20 caracteres, item de lista
    /// até 24 e descrição até 72; cortamos aqui para não tomar erro 400.
    /// </summary>
    private static object MontarPayload(string telefone, MensagemSaida mensagem)
    {
        switch (mensagem.Tipo)
        {
            case "botoes":
                return new
                {
                    messaging_product = "whatsapp",
                    recipient_type = "individual",
                    to = telefone,
                    type = "interactive",
                    interactive = new
                    {
                        type = "button",
                        body = new { text = mensagem.Texto },
                        action = new
                        {
                            buttons = mensagem.Opcoes.Take(3).Select(opcao => new
                            {
                                type = "reply",
                                reply = new { id = opcao.Id, title = Cortar(opcao.Titulo, 20) }
                            }).ToArray()
                        }
                    }
                };

            case "lista":
                return new
                {
                    messaging_product = "whatsapp",
                    recipient_type = "individual",
                    to = telefone,
                    type = "interactive",
                    interactive = new
                    {
                        type = "list",
                        body = new { text = mensagem.Texto },
                        action = new
                        {
                            button = "Ver opções",
                            sections = new[]
                            {
                                new
                                {
                                    title = "Opções",
                                    rows = mensagem.Opcoes.Take(10).Select(opcao => new
                                    {
                                        id = opcao.Id,
                                        title = Cortar(opcao.Titulo, 24),
                                        description = Cortar(opcao.Descricao, 72)
                                    }).ToArray()
                                }
                            }
                        }
                    }
                };

            default: // texto
                return new
                {
                    messaging_product = "whatsapp",
                    recipient_type = "individual",
                    to = telefone,
                    type = "text",
                    text = new { preview_url = false, body = mensagem.Texto }
                };
        }
    }

    private static string Cortar(string? valor, int maximo)
    {
        var texto = valor ?? string.Empty;
        return texto.Length <= maximo ? texto : texto[..maximo];
    }
}
