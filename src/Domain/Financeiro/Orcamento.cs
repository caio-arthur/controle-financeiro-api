#nullable enable
using Domain.Entities;

namespace Domain.Financeiro;

public sealed record Orcamento(decimal? Renda, decimal? Despesas, bool Parcial)
{
    public decimal? Economia => Renda - Despesas;
    public decimal? TaxaEconomia => Renda is null or 0 ? null : Economia / Renda;

    // A consulta deve carregar a meta de cada categoria, inclusive as sem movimento.
    public static Orcamento Calcular(Guid titularId, IEnumerable<Categoria> categorias, Periodo periodo)
    {
        var itens = categorias.Where(c => c.TitularId == titularId).ToList();
        decimal? Planejado(Natureza natureza)
        {
            var metas = itens.Where(c => c.Natureza == natureza && c.Meta != null)
                .Select(c => (decimal)c.Meta!.MensalCentavos).ToList();
            return metas.Count == 0 ? null : metas.Sum() * periodo.Meses;
        }

        var renda = Planejado(Natureza.Renda);
        var despesas = Planejado(Natureza.Despesa);
        return new Orcamento(renda, despesas, renda is null || despesas is null || itens.Any(c => c.Meta is null));
    }
}
