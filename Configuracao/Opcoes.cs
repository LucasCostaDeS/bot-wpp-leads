namespace BotWppLeads.Configuracao;

/// <summary>
/// Configuração da WhatsApp Cloud API (seção "WhatsApp" do appsettings).
/// Os valores reais devem vir de variáveis de ambiente, por exemplo:
/// WhatsApp__TokenAcesso, WhatsApp__IdNumeroTelefone etc.
/// </summary>
public sealed class OpcoesWhatsApp
{
    /// <summary>Token de acesso da Graph API (temporário no teste, permanente em produção).</summary>
    public string TokenAcesso { get; set; } = string.Empty;

    /// <summary>Phone Number ID do número remetente (não é o número de telefone).</summary>
    public string IdNumeroTelefone { get; set; } = string.Empty;

    /// <summary>Token que você inventa e repete no painel da Meta para validar o webhook.</summary>
    public string TokenVerificacao { get; set; } = string.Empty;

    /// <summary>App Secret da Meta. Se preenchido, validamos a assinatura do webhook.</summary>
    public string SegredoApp { get; set; } = string.Empty;

    /// <summary>Versão da Graph API usada nas chamadas.</summary>
    public string VersaoApi { get; set; } = "v21.0";
}

/// <summary>Configuração administrativa (seção "Admin").</summary>
public sealed class OpcoesAdmin
{
    /// <summary>Chave exigida no cabeçalho X-Chave-Api para listar os leads.</summary>
    public string ChaveApi { get; set; } = string.Empty;
}

/// <summary>Caminhos dos arquivos locais (seção "Arquivos").</summary>
public sealed class OpcoesArquivos
{
    public string CaminhoFluxo { get; set; } = "fluxo.json";
    public string CaminhoLeads { get; set; } = "data/leads.json";
}
