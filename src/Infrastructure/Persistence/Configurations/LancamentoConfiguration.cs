using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public sealed class LancamentoConfiguration : IEntityTypeConfiguration<Lancamento>
{
    public void Configure(EntityTypeBuilder<Lancamento> builder)
    {
        builder.ToTable("lancamentos", tabela =>
        {
            tabela.HasCheckConstraint("CK_ValorPositivo", "ValorCentavos > 0");
            tabela.HasCheckConstraint("CK_InicioControle", "Data >= '2027-01-01'");
        });
        builder.Property(l => l.Versao).IsConcurrencyToken();
        builder.HasIndex(l => new { l.TitularId, l.Data, l.Natureza, l.CategoriaId });
        builder.HasOne<Categoria>().WithMany()
            .HasForeignKey(l => new { l.CategoriaId, l.TitularId, l.Natureza })
            .HasPrincipalKey(c => new { c.Id, c.TitularId, c.Natureza })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
