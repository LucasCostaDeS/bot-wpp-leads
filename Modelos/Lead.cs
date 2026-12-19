namespace BotWppLeads.Modelos;

/// <summary>
/// Lead/caso capturado pelo bot, salvo em JSON local ou PostgreSQL.
/// Guarda somente o necessário para retorno: contato, tipo de caso,
/// resumo breve, urgência e consentimento. Não guarda documentos.
/// Status possíveis: "novo" e "aguardando-atendimento".
/// </summary>
public sealed class Lead
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Nome { get; set; } = string.Empty;

    /// <summary>Telefone só com dígitos, com DDI (ex.: 5531999999999).</summary>
    public string Telefone { get; set; } = string.Empty;

    public string OpcaoId { get; set; } = string.Empty;
    public string OpcaoTitulo { get; set; } = string.Empty;

    /// <summary>Resumo breve informado pelo cliente (limitado pelo motor).</summary>
    public string DescricaoCaso { get; set; } = string.Empty;

    public string Urgencia { get; set; } = string.Empty;
    public bool ConsentimentoLgpd { get; set; }
    public DateTimeOffset? ConsentimentoEm { get; set; }
    public string Status { get; set; } = "novo";
    public DateTimeOffset CriadoEm { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset AtualizadoEm { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Dados de uma triagem concluída, prontos para persistir.</summary>
public sealed record RegistroLead(
    string Nome,
    string Telefone,
    string OpcaoId,
    string OpcaoTitulo,
    string DescricaoCaso,
    string Urgencia,
    bool ConsentimentoLgpd,
    string Status);
