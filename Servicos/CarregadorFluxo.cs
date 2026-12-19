using System.Text.Json;
using BotWppLeads.Modelos;

namespace BotWppLeads.Servicos;

/// <summary>
/// Carrega o fluxo.json e recarrega automaticamente quando o arquivo muda.
/// Assim dá para ajustar menu e respostas sem recompilar e sem reiniciar.
/// Se uma edição deixar o JSON inválido, mantém o último fluxo válido.
/// </summary>
public sealed class CarregadorFluxo
{
    private static readonly JsonSerializerOptions OpcoesJson = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly string _caminho;
    private readonly ILogger<CarregadorFluxo> _log;
    private readonly object _trava = new();

    private FluxoConversa _fluxoAtual;
    private DateTime _ultimaAlteracao;

    public CarregadorFluxo(string caminho, ILogger<CarregadorFluxo> log)
    {
        _caminho = caminho;
        _log = log;
        _fluxoAtual = LerArquivo();
        _ultimaAlteracao = File.GetLastWriteTimeUtc(_caminho);
    }

    public FluxoConversa Obter()
    {
        lock (_trava)
        {
            var alteracao = File.GetLastWriteTimeUtc(_caminho);
            if (alteracao == _ultimaAlteracao)
                return _fluxoAtual;

            try
            {
                _fluxoAtual = LerArquivo();
                _ultimaAlteracao = alteracao;
                _log.LogInformation("fluxo.json recarregado de {Caminho}.", _caminho);
            }
            catch (Exception ex)
            {
                // Não derruba o bot por erro de edição: segue com o fluxo anterior.
                _log.LogError(ex, "Erro ao recarregar fluxo.json; mantendo o fluxo anterior.");
                _ultimaAlteracao = alteracao;
            }

            return _fluxoAtual;
        }
    }

    private FluxoConversa LerArquivo()
    {
        if (!File.Exists(_caminho))
            throw new FileNotFoundException($"Arquivo de fluxo não encontrado: {_caminho}", _caminho);

        var json = File.ReadAllText(_caminho);
        var fluxo = JsonSerializer.Deserialize<FluxoConversa>(json, OpcoesJson)
            ?? throw new InvalidOperationException("fluxo.json está vazio ou inválido.");

        Validar(fluxo);
        return fluxo;
    }

    private static void Validar(FluxoConversa fluxo)
    {
        // "opcoes": null no JSON sobrescreve o valor padrão da classe.
        if (fluxo.Opcoes is null || fluxo.OpcoesUrgencia is null)
            throw new InvalidOperationException("fluxo.json precisa das listas opcoes e opcoesUrgencia.");

        if (fluxo.Opcoes.Count == 0)
            throw new InvalidOperationException("fluxo.json precisa de pelo menos uma opção no menu.");

        // A lista interativa do WhatsApp aceita no máximo 10 itens.
        if (fluxo.Opcoes.Count > 10)
            throw new InvalidOperationException("fluxo.json tem mais de 10 opções; o WhatsApp aceita no máximo 10.");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var opcao in fluxo.Opcoes)
        {
            if (opcao is null || string.IsNullOrWhiteSpace(opcao.Id) || string.IsNullOrWhiteSpace(opcao.Titulo))
                throw new InvalidOperationException("Toda opção do fluxo.json precisa de id e titulo.");

            if (!ids.Add(opcao.Id))
                throw new InvalidOperationException($"Opção duplicada no fluxo.json: {opcao.Id}");

            if (!opcao.FalarComHumano && string.IsNullOrWhiteSpace(opcao.Resposta))
                throw new InvalidOperationException($"A opção '{opcao.Id}' precisa de uma resposta automática.");
        }

        if (fluxo.OpcoesUrgencia.Count == 0 || fluxo.OpcoesUrgencia.Count > 10)
            throw new InvalidOperationException("fluxo.json precisa de 1 a 10 opções de urgência.");

        var idsUrgencia = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var urgencia in fluxo.OpcoesUrgencia)
        {
            if (urgencia is null || string.IsNullOrWhiteSpace(urgencia.Id) || string.IsNullOrWhiteSpace(urgencia.Titulo))
                throw new InvalidOperationException("Toda urgência do fluxo.json precisa de id e titulo.");

            if (!idsUrgencia.Add(urgencia.Id))
                throw new InvalidOperationException($"Urgência duplicada no fluxo.json: {urgencia.Id}");
        }
    }
}
