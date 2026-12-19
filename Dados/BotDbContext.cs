using BotWppLeads.Modelos;
using Microsoft.EntityFrameworkCore;

namespace BotWppLeads.Dados;

/// <summary>
/// Contexto do EF Core. Provider principal: PostgreSQL (Npgsql).
/// Para outro banco, troque o pacote e a chamada UseNpgsql
/// no Program.cs; este contexto não muda.
/// </summary>
public sealed class BotDbContext : DbContext
{
    public BotDbContext(DbContextOptions<BotDbContext> opcoes) : base(opcoes)
    {
    }

    public DbSet<Lead> Leads => Set<Lead>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Lead>(entidade =>
        {
            entidade.ToTable("Leads");
            entidade.HasKey(l => l.Id);

            entidade.Property(l => l.Id).HasMaxLength(32);
            entidade.Property(l => l.Nome).HasMaxLength(150).IsRequired();
            entidade.Property(l => l.Telefone).HasMaxLength(20).IsRequired();
            entidade.Property(l => l.OpcaoId).HasMaxLength(60).IsRequired();
            entidade.Property(l => l.OpcaoTitulo).HasMaxLength(120).IsRequired();
            entidade.Property(l => l.DescricaoCaso).HasMaxLength(500);
            entidade.Property(l => l.Urgencia).HasMaxLength(80);
            entidade.Property(l => l.Status).HasMaxLength(40).IsRequired();

            // Um lead por telefone; busca rápida por status (fila da advogada).
            entidade.HasIndex(l => l.Telefone).IsUnique();
            entidade.HasIndex(l => l.Status);
        });
    }
}
