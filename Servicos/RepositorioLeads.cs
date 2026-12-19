using System.Text.Json;
using BotWppLeads.Modelos;

namespace BotWppLeads.Servicos;

/// <summary>
/// Persistência dos leads. Duas implementações:
/// - RepositorioLeadsBanco (EF Core + PostgreSQL), quando há connection string;
/// - RepositorioLeadsJson (arquivo local), fallback sem banco configurado.
/// Um lead por telefone: se o cliente voltar, o registro é atualizado.
/// </summary>
public interface IRepositorioLeads
{
    Task<Lead> SalvarOuAtualizarAsync(RegistroLead registro);
    Task AtualizarStatusAsync(string telefone, string status);
    Task<IReadOnlyList<Lead>> ListarAsync();
}

/// <summary>
/// Fallback em arquivo JSON local (data/leads.json), para rodar e testar
/// sem banco. Em produção com mais de uma instância, use o PostgreSQL.
/// </summary>
public sealed class RepositorioLeadsJson : IRepositorioLeads
{
    private static readonly JsonSerializerOptions OpcoesJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _caminho;
    private readonly ILogger<RepositorioLeadsJson> _log;
    private readonly SemaphoreSlim _trava = new(1, 1);

    public RepositorioLeadsJson(string caminho, ILogger<RepositorioLeadsJson> log)
    {
        _caminho = caminho;
        _log = log;
    }

    public async Task<Lead> SalvarOuAtualizarAsync(RegistroLead registro)
    {
        await _trava.WaitAsync();
        try
        {
            var leads = await LerAsync();
            var lead = leads.FirstOrDefault(l => l.Telefone == registro.Telefone);

            if (lead is null)
            {
                lead = new Lead { Telefone = registro.Telefone };
                leads.Add(lead);
            }

            Aplicar(lead, registro);
            await GravarAsync(leads);
            _log.LogInformation(
                "Lead salvo em JSON: opção {Opcao}, urgência {Urgencia}, status {Status}.",
                lead.OpcaoId, lead.Urgencia, lead.Status);
            return lead;
        }
        finally
        {
            _trava.Release();
        }
    }

    public async Task AtualizarStatusAsync(string telefone, string status)
    {
        await _trava.WaitAsync();
        try
        {
            var leads = await LerAsync();
            var lead = leads.FirstOrDefault(l => l.Telefone == telefone);
            if (lead is null)
                return;

            lead.Status = status;
            lead.AtualizadoEm = DateTimeOffset.UtcNow;
            await GravarAsync(leads);
        }
        finally
        {
            _trava.Release();
        }
    }

    public async Task<IReadOnlyList<Lead>> ListarAsync()
    {
        await _trava.WaitAsync();
        try
        {
            var leads = await LerAsync();
            return leads.OrderByDescending(l => l.AtualizadoEm).ToList();
        }
        finally
        {
            _trava.Release();
        }
    }

    internal static void Aplicar(Lead lead, RegistroLead registro)
    {
        lead.Nome = registro.Nome;
        lead.Telefone = registro.Telefone;
        lead.OpcaoId = registro.OpcaoId;
        lead.OpcaoTitulo = registro.OpcaoTitulo;
        lead.DescricaoCaso = registro.DescricaoCaso;
        lead.Urgencia = registro.Urgencia;
        lead.ConsentimentoLgpd = registro.ConsentimentoLgpd;
        lead.ConsentimentoEm = registro.ConsentimentoLgpd ? DateTimeOffset.UtcNow : null;
        lead.Status = registro.Status;
        lead.AtualizadoEm = DateTimeOffset.UtcNow;
    }

    private async Task<List<Lead>> LerAsync()
    {
        if (!File.Exists(_caminho))
            return new List<Lead>();

        var json = await File.ReadAllTextAsync(_caminho);
        if (string.IsNullOrWhiteSpace(json))
            return new List<Lead>();

        try
        {
            return JsonSerializer.Deserialize<List<Lead>>(json, OpcoesJson) ?? new List<Lead>();
        }
        catch (JsonException ex)
        {
            _log.LogError(ex, "data/leads.json está inválido; começando com lista vazia.");
            return new List<Lead>();
        }
    }

    private async Task GravarAsync(List<Lead> leads)
    {
        var pasta = Path.GetDirectoryName(_caminho);
        if (!string.IsNullOrEmpty(pasta))
            Directory.CreateDirectory(pasta);

        // Grava em arquivo temporário e substitui, para não corromper
        // o leads.json se o processo cair no meio da escrita.
        var temporario = _caminho + ".tmp";
        var json = JsonSerializer.Serialize(leads, OpcoesJson);
        await File.WriteAllTextAsync(temporario, json);
        File.Move(temporario, _caminho, overwrite: true);
    }
}
