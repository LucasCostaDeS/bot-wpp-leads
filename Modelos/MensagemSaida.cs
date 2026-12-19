namespace BotWppLeads.Modelos;

/// <summary>Opção clicável de uma mensagem interativa.</summary>
public sealed record OpcaoMensagem(string Id, string Titulo, string Descricao);

/// <summary>
/// Mensagem que o bot quer enviar, independente do canal.
/// O motor de conversa produz estas mensagens; quem envia é o
/// ClienteWhatsApp (Graph API) ou o endpoint /simular (JSON).
/// Tipo: "texto", "botoes" (até 3 opções) ou "lista" (até 10 opções).
/// </summary>
public sealed class MensagemSaida
{
    public string Tipo { get; init; } = "texto";
    public string Texto { get; init; } = string.Empty;
    public List<OpcaoMensagem> Opcoes { get; init; } = new();

    public static MensagemSaida DeTexto(string texto) =>
        new() { Tipo = "texto", Texto = texto };

    /// <summary>
    /// Monta o menu no formato certo do WhatsApp:
    /// até 3 opções viram botões, de 4 a 10 viram lista interativa.
    /// </summary>
    public static MensagemSaida DeMenu(string texto, IEnumerable<OpcaoMensagem> opcoes)
    {
        var lista = opcoes.ToList();
        return new MensagemSaida
        {
            Tipo = lista.Count <= 3 ? "botoes" : "lista",
            Texto = texto,
            Opcoes = lista
        };
    }
}
