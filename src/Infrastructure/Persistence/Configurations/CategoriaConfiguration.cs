using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Configurations;

public sealed class CategoriaConfiguration : IEntityTypeConfiguration<Categoria>
{
    public void Configure(EntityTypeBuilder<Categoria> builder)
    {
        builder.ToTable("categorias", tabela =>
            tabela.HasCheckConstraint("CK_MetaNaoNegativa", "MetaMensalCentavos >= 0"));
        builder.Property(c => c.Versao).IsConcurrencyToken();
        builder.HasIndex(c => new { c.TitularId, c.Natureza, c.NomeNormalizado }).IsUnique();

        // A meta compartilha a linha e a versão da categoria. NULL distingue ausência de zero.
        builder.OwnsOne(c => c.Meta, meta =>
        {
            meta.WithOwner().HasForeignKey(m => m.CategoriaId);
            meta.Property(m => m.MensalCentavos).HasColumnName("MetaMensalCentavos");
            meta.Ignore(m => m.AnualCentavos);
        });
    }
}
