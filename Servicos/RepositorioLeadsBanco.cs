using BotWppLeads.Dados;
using BotWppLeads.Modelos;
using Microsoft.EntityFrameworkCore;

namespace BotWppLeads.Servicos;

/// <summary>
/// Persistência principal com EF Core + PostgreSQL (provider Npgsql).
/// Usa IDbContextFactory porque o repositório é singleton e o
/// DbContext não é thread-safe: cada operação cria o seu contexto.
/// </summary>
public sealed class RepositorioLeadsBanco : IRepositorioLeads
{
    private readonly IDbContextFactory<BotDbContext> _fabricaContexto;
    private readonly ILogger<RepositorioLeadsBanco> _log;

    // Serializa as escritas nesta instância para evitar corrida no
    // índice único de telefone quando o mesmo cliente manda duas mensagens.
    private readonly SemaphoreSlim _travaEscrita = new(1, 1);

    public RepositorioLeadsBanco(
        IDbContextFactory<BotDbContext> fabricaContexto,
        ILogger<RepositorioLeadsBanco> log)
    {
        _fabricaContexto = fabricaContexto;
        _log = log;
    }

    public async Task<Lead> SalvarOuAtualizarAsync(RegistroLead registro)
    {
        await _travaEscrita.WaitAsync();
        try
        {
            await using var db = await _fabricaContexto.CreateDbContextAsync();
            var lead = await db.Leads.FirstOrDefaultAsync(l => l.Telefone == registro.Telefone);

            if (lead is null)
            {
                lead = new Lead { Telefone = registro.Telefone };
                db.Leads.Add(lead);
            }

            RepositorioLeadsJson.Aplicar(lead, registro);
            await db.SaveChangesAsync();

            _log.LogInformation(
                "Lead salvo no PostgreSQL: opção {Opcao}, urgência {Urgencia}, status {Status}.",
                lead.OpcaoId, lead.Urgencia, lead.Status);
            return lead;
        }
        finally
        {
            _travaEscrita.Release();
        }
    }

    public async Task AtualizarStatusAsync(string telefone, string status)
    {
        await _travaEscrita.WaitAsync();
        try
        {
            await using var db = await _fabricaContexto.CreateDbContextAsync();
            var lead = await db.Leads.FirstOrDefaultAsync(l => l.Telefone == telefone);
            if (lead is null)
                return;

            lead.Status = status;
            lead.AtualizadoEm = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }
        finally
        {
            _travaEscrita.Release();
        }
    }

    public async Task<IReadOnlyList<Lead>> ListarAsync()
    {
        await using var db = await _fabricaContexto.CreateDbContextAsync();
        return await db.Leads
            .AsNoTracking()
            .OrderByDescending(l => l.AtualizadoEm)
            .ToListAsync();
    }
}
