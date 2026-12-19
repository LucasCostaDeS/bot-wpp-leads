using System.Text.Json;

namespace BotWppLeads.Servicos;

/// <summary>
/// Mensagem recebida pelo webhook. Texto nulo = tipo não suportado
/// (áudio, imagem etc.), para o bot responder pedindo texto.
/// </summary>
public sealed record MensagemRecebida(string Telefone, string? Texto, string? IdMensagem);

/// <summary>
/// Extrai as mensagens do payload do webhook da Meta:
/// entry[].changes[].value.messages[].
/// Notificações de status (entregue/lido) não têm "messages" e são ignoradas.
/// </summary>
public static class InterpretadorWebhook
{
    public static List<MensagemRecebida> ExtrairMensagens(JsonElement raiz)
    {
        var mensagens = new List<MensagemRecebida>();

        // TryGetProperty lança exceção se o elemento não for objeto;
        // por isso conferimos o ValueKind antes de cada acesso.
        if (raiz.ValueKind != JsonValueKind.Object ||
            !raiz.TryGetProperty("entry", out var entradas) ||
            entradas.ValueKind != JsonValueKind.Array)
            return mensagens;

        foreach (var entrada in entradas.EnumerateArray())
        {
            if (entrada.ValueKind != JsonValueKind.Object ||
                !entrada.TryGetProperty("changes", out var mudancas) ||
                mudancas.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var mudanca in mudancas.EnumerateArray())
            {
                if (mudanca.ValueKind != JsonValueKind.Object ||
                    !mudanca.TryGetProperty("value", out var valor) ||
                    valor.ValueKind != JsonValueKind.Object ||
                    !valor.TryGetProperty("messages", out var lista) ||
                    lista.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var mensagem in lista.EnumerateArray())
                {
                    var telefone = ObterTexto(mensagem, "from");
                    if (string.IsNullOrWhiteSpace(telefone))
                        continue;

                    mensagens.Add(new MensagemRecebida(
                        telefone,
                        ExtrairTexto(mensagem),
                        ObterTexto(mensagem, "id")));
                }
            }
        }

        return mensagens;
    }

    private static string? ExtrairTexto(JsonElement mensagem)
    {
        var tipo = ObterTexto(mensagem, "type");

        switch (tipo)
        {
            case "text":
                return mensagem.TryGetProperty("text", out var texto)
                    ? ObterTexto(texto, "body")
                    : null;

            case "interactive":
                // Clique em botão ou item de lista: o id é a opção escolhida.
                if (!mensagem.TryGetProperty("interactive", out var interativo))
                    return null;

                if (interativo.TryGetProperty("button_reply", out var botao))
                    return ObterTexto(botao, "id") ?? ObterTexto(botao, "title");

                if (interativo.TryGetProperty("list_reply", out var item))
                    return ObterTexto(item, "id") ?? ObterTexto(item, "title");

                return null;

            case "button":
                // Resposta de botão de template.
                return mensagem.TryGetProperty("button", out var botaoTemplate)
                    ? ObterTexto(botaoTemplate, "payload") ?? ObterTexto(botaoTemplate, "text")
                    : null;

            default:
                return null;
        }
    }

    private static string? ObterTexto(JsonElement elemento, string propriedade) =>
        elemento.ValueKind == JsonValueKind.Object &&
        elemento.TryGetProperty(propriedade, out var valor) &&
        valor.ValueKind == JsonValueKind.String
            ? valor.GetString()
            : null;
}
