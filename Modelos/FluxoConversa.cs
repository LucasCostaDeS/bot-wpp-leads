namespace BotWppLeads.Modelos;

/// <summary>
/// Fluxo de conversa carregado do arquivo fluxo.json.
/// É aqui que o escritório personaliza o bot sem recompilar:
/// textos, tipos de caso, urgências e respostas automáticas.
/// Nos textos dá para usar {nome}, {negocio} e {opcao}.
/// </summary>
public sealed class FluxoConversa
{
    public string NomeNegocio { get; set; } = "Escritório de Advocacia Imobiliária";
    public string MensagemBoasVindas { get; set; } = "Olá! Seja bem-vindo(a) ao {negocio}.";
    public string PerguntaMenu { get; set; } = "Qual é o assunto do seu caso?";
    public string PerguntaNome { get; set; } = "Qual é o seu nome completo?";
    public string MensagemNomeInvalido { get; set; } = "Não consegui entender seu nome. Pode repetir?";
    public string PerguntaConsentimento { get; set; } =
        "Posso registrar seu nome, telefone e um resumo do caso apenas para retorno do contato?";
    public string MensagemSemConsentimento { get; set; } =
        "Sem problemas. Sem sua autorização, não registro seus dados.";
    public string PerguntaDescricao { get; set; } =
        "Descreva brevemente o caso, sem enviar documentos ou dados sensíveis.";
    public string MensagemDescricaoInvalida { get; set; } =
        "Pode resumir um pouco mais? Ou responda: prefiro explicar depois.";
    public string PerguntaUrgencia { get; set; } = "Qual é a urgência?";
    public string MensagemUrgenciaInvalida { get; set; } = "Não entendi a urgência. Escolha uma opção:";
    public string MensagemOpcaoInvalida { get; set; } = "Não entendi essa opção. Escolha uma das opções abaixo:";
    public string MensagemFinal { get; set; } =
        "Obrigado, {nome}. Registrei seu caso de \"{opcao}\" para avaliação.";
    public string MensagemHumano { get; set; } =
        "Certo, {nome}. Seu caso foi marcado como aguardando atendimento.";
    public string MensagemHumanoSemRegistro { get; set; } =
        "Certo. Como você não autorizou o registro, não salvei seus dados.";
    public string PerguntaPosAtendimento { get; set; } =
        "Quer falar com a advogada agora ou voltar ao menu?";
    public List<OpcaoFluxo> Opcoes { get; set; } = new();
    public List<OpcaoUrgencia> OpcoesUrgencia { get; set; } = new();
}

/// <summary>Um tipo de caso do menu principal.</summary>
public sealed class OpcaoFluxo
{
    /// <summary>Identificador estável da opção (vem no clique do botão/lista).</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Texto do botão/item da lista (o WhatsApp limita o tamanho).</summary>
    public string Titulo { get; set; } = string.Empty;

    /// <summary>Descrição curta exibida na lista interativa.</summary>
    public string Descricao { get; set; } = string.Empty;

    /// <summary>Resposta automática, sem parecer jurídico, enviada ao concluir a triagem.</summary>
    public string Resposta { get; set; } = string.Empty;

    /// <summary>Se true, após a triagem transfere para atendimento humano.</summary>
    public bool FalarComHumano { get; set; }
}

/// <summary>Uma opção de urgência apresentada em botões.</summary>
public sealed class OpcaoUrgencia
{
    public string Id { get; set; } = string.Empty;
    public string Titulo { get; set; } = string.Empty;
    public string Descricao { get; set; } = string.Empty;
}
