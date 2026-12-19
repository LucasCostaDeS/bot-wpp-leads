using System.Security.Cryptography;
using System.Text;

namespace BotWppLeads.Servicos;

/// <summary>
/// Valida a assinatura X-Hub-Signature-256 que a Meta envia no webhook,
/// garantindo que o POST veio mesmo da Meta e não de um curioso.
/// Só é exigida se o App Secret estiver configurado.
/// </summary>
public static class ValidadorAssinaturaMeta
{
    public static bool Validar(string corpo, string? cabecalhoAssinatura, string segredoApp)
    {
        if (string.IsNullOrWhiteSpace(cabecalhoAssinatura))
            return false;

        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(segredoApp));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(corpo));
        var esperado = "sha256=" + Convert.ToHexString(hash).ToLowerInvariant();

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(esperado),
            Encoding.UTF8.GetBytes(cabecalhoAssinatura.Trim().ToLowerInvariant()));
    }
}
