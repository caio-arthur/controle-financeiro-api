using Domain.Entities;
using Domain.Financeiro;
using Xunit;

namespace Domain.Tests;

public class FinanceiroTests
{
    private readonly Guid _titular = Guid.NewGuid();
    private readonly DateOnly _inicio = new(2027, 1, 1);

    private Lancamento Criar(Categoria categoria, DateOnly data, long valor) =>
        new(_titular, categoria.Natureza, categoria, data, valor, OrigemLancamento.Web);

    [Fact]
    public void CategoriaPreservaIdentidadeEImpedeNovosUsosAposArquivo()
    {
        var categoria = new Categoria(_titular, Natureza.Despesa, " lazer ");
        Assert.Equal("LAZER", categoria.NomeNormalizado);
        var item = Criar(categoria, _inicio, 1000);
        categoria.Renomear("Entretenimento", null);
        categoria.Arquivar();
        Assert.Equal(categoria.Id, item.CategoriaId);
        Assert.Throws<InvalidOperationException>(() => Criar(categoria, _inicio, 10));
        Assert.Throws<ArgumentException>(() => new Categoria(_titular, Natureza.Renda, " "));
    }

    [Fact]
    public void RejeitaOutroTitularOuNatureza()
    {
        var categoria = new Categoria(_titular, Natureza.Despesa, "Lazer");
        Assert.Throws<ArgumentException>(() => new Lancamento(Guid.NewGuid(), Natureza.Despesa,
            categoria, _inicio, 10, OrigemLancamento.Web));
        Assert.Throws<ArgumentException>(() => new Lancamento(_titular, Natureza.Renda,
            categoria, _inicio, 10, OrigemLancamento.Web));
    }

    [Fact]
    public void FalhaDeEdicaoPreservaEstadoEVersao()
    {
        var categoria = new Categoria(_titular, Natureza.Despesa, "Lazer");
        Assert.Throws<ArgumentOutOfRangeException>(() => Criar(categoria, _inicio.AddDays(-1), 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Criar(categoria, _inicio, 0));
        var item = Criar(categoria, _inicio, 1000);
        Assert.Throws<ArgumentOutOfRangeException>(() => item.Editar(categoria, _inicio.AddDays(-1), 20, null, null));
        Assert.Equal(1000, item.ValorCentavos);
        Assert.Equal(1, item.Versao);
        item.Editar(categoria, _inicio, 500, null, "Correção");
        Assert.Equal(2, item.Versao);
        item.Cancelar(DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(() => item.Editar(categoria, _inicio, 10, null, null));
    }

    [Fact]
    public void CorteELacunasRespeitamMesesCivis()
    {
        var janeiro = Periodo.UltimosMeses(_inicio, 12);
        Assert.Equal(1, janeiro.Meses);
        Assert.Null(janeiro.ComparativoAnterior(1));
        Assert.Throws<ArgumentException>(() => new Periodo(_inicio.AddDays(-1), _inicio));
        Assert.Throws<ArgumentException>(() => new Periodo(_inicio.AddDays(1), _inicio));
        Assert.Equal(2, new Periodo(new(2027, 1, 31), new(2027, 2, 1)).Meses);
        Assert.Equal(3, Periodo.Historico(new(2027, 3, 1)).Meses);
        Assert.Equal(new DateOnly(2028, 2, 29),
            Periodo.UltimosMeses(new(2028, 3, 1), 1).ComparativoAnterior(1)!.Fim);
    }

    [Fact]
    public void OrcamentoDistingueAusenciaDeZero()
    {
        var renda = new Categoria(_titular, Natureza.Renda, "Trabalho");
        var despesa = new Categoria(_titular, Natureza.Despesa, "Mercado");
        Orcamento Planejar() => Orcamento.Calcular(_titular, [renda, despesa], new(_inicio, new(2027, 2, 28)));
        Assert.Null(Planejar().Despesas);
        despesa.DefinirMeta(10000);
        Assert.Equal(120000m, despesa.Meta!.AnualCentavos);
        Assert.Equal(20000m, Planejar().Despesas);
        Assert.Null(Planejar().Economia);
        Assert.True(Planejar().Parcial);
        renda.DefinirMeta(0);
        Assert.False(Planejar().Parcial);
        Assert.Null(Planejar().TaxaEconomia);
        Assert.Equal(-20000m, Planejar().Economia);
        Assert.Throws<ArgumentOutOfRangeException>(() => renda.DefinirMeta(-1));
        renda.DefinirMeta(null);
        Assert.Null(renda.Meta);
    }

    [Fact]
    public void ConsolidaJaneiroEFevereiroSemCancelados()
    {
        var renda = new Categoria(_titular, Natureza.Renda, "Trabalho");
        var despesa = new Categoria(_titular, Natureza.Despesa, "Mercado");
        var cancelado = Criar(despesa, _inicio, 50);
        cancelado.Cancelar(DateTimeOffset.UtcNow);
        var fim = new DateOnly(2027, 2, 28);
        Lancamento[] itens = [Criar(renda, _inicio, 100000), Criar(renda, fim, 100000),
            Criar(despesa, _inicio, 50000), Criar(despesa, fim, 60000), cancelado,
            Criar(despesa, fim.AddDays(1), 100)];
        var resumo = ResumoFinanceiro.Calcular(_titular, new(_inicio, fim), itens);
        Assert.Equal(110000m, resumo.PorCategoria[despesa.Id]);
        Assert.Equal(90000m, resumo.Total.Economia);
        Assert.Equal(45000m, resumo.EconomiaMedia);
        Assert.Equal(0.45m, resumo.Total.TaxaEconomia);
        var fevereiro = Periodo.UltimosMeses(fim, 1);
        var atual = ResumoFinanceiro.Calcular(_titular, fevereiro, itens);
        var anterior = ResumoFinanceiro.Calcular(_titular, fevereiro.ComparativoAnterior(1)!, itens);
        var delta = new Variacao(atual.Total.Despesas, anterior.Total.Despesas);
        Assert.Equal(10000m, delta.Diferenca);
        Assert.Equal(0.2m, delta.VariacaoRelativa);
        Assert.Null(new Variacao(1, 0).VariacaoRelativa);
        Assert.Null(new Totais(0, 100).Comprometimento);
    }
}
