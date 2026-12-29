#nullable enable
using Domain.Entities;

namespace Domain.Financeiro;

// Valores em centavos. As razões são frações, sem arredondamento para apresentação.
public sealed record Totais(decimal Renda, decimal Despesas)
{
    public decimal Economia => Renda - Despesas;
    public decimal? TaxaEconomia => Renda == 0 ? null : Economia / Renda;
    public decimal? Comprometimento => Renda == 0 ? null : Despesas / Renda;
}

public sealed record Variacao(decimal Atual, decimal Base)
{
    public decimal Diferenca => Atual - Base;
    public decimal? VariacaoRelativa => Base == 0 ? null : Diferenca / Base;
}

public sealed record ResumoFinanceiro(Periodo Periodo, Totais Total,
    IReadOnlyDictionary<Guid, decimal> PorCategoria)
{
    public Totais MediaMensal => new(Total.Renda / Periodo.Meses, Total.Despesas / Periodo.Meses);
    public decimal EconomiaMedia => Total.Economia / Periodo.Meses;

    public static ResumoFinanceiro Calcular(Guid titularId, Periodo periodo, IEnumerable<Lancamento> movimentos)
    {
        var ativos = movimentos.Where(l => l.TitularId == titularId && l.CanceladoEm is null
            && periodo.Contem(l.Data)).ToList();
        var categorias = ativos.GroupBy(l => l.CategoriaId)
            .ToDictionary(g => g.Key, g => g.Sum(l => (decimal)l.ValorCentavos));
        decimal Soma(Natureza natureza) =>
            ativos.Where(l => l.Natureza == natureza).Sum(l => (decimal)l.ValorCentavos);

        return new ResumoFinanceiro(periodo, new Totais(Soma(Natureza.Renda), Soma(Natureza.Despesa)), categorias);
    }
}
