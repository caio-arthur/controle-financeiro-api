#nullable enable
using Application.Common.Exceptions;
using Application.Common.Models;
using Domain.Entities;
using Domain.Financeiro;
using Microsoft.EntityFrameworkCore;

namespace Application.Financeiro;

public record FiltroPeriodo(DateOnly? Inicio, DateOnly? Fim, string? Periodo);
public record FiltroHistorico(DateOnly? Inicio1, DateOnly? Fim1, DateOnly? Inicio2, DateOnly? Fim2,
    string? Periodo, string? CompararCom);

public record Desvio(decimal Atual, decimal? Base, decimal? Diferenca, decimal? VariacaoRelativa, bool? Favoravel)
{
    public static Desvio Calcular(decimal atual, decimal? referencia, bool despesa = false)
    {
        var variacao = referencia.HasValue ? new Variacao(atual, referencia.Value) : null;
        var diferenca = variacao?.Diferenca;
        return new(atual, referencia, diferenca, variacao?.VariacaoRelativa,
            diferenca is null or 0 ? null : despesa ? diferenca < 0 : diferenca > 0);
    }
}

public record Indicadores(Desvio Renda, Desvio Despesas, Desvio Economia, decimal? DiferencaTaxaEconomiaPp,
    decimal? DiferencaComprometimentoPp)
{
    public static Indicadores Comparar(ResumoFinanceiro atual, Orcamento? referencia, int divisor = 1)
    {
        var total = atual.Total;
        return new(Desvio.Calcular(total.Renda / divisor, referencia?.Renda),
            Desvio.Calcular(total.Despesas / divisor, referencia?.Despesas, true),
            Desvio.Calcular(total.Economia / divisor, referencia?.Economia),
            (total.TaxaEconomia - referencia?.TaxaEconomia) * 100,
            (referencia?.Renda is null or 0 ? null : total.Comprometimento - referencia.Despesas / referencia.Renda) * 100);
    }
}

public record LinhaRelatorio(Guid CategoriaId, string Nome, Natureza Natureza, bool Arquivada,
    Desvio Total, Desvio MediaMensal);
public record MesRelatorio(Periodo Periodo, Totais Total);
public record Evolucao(Periodo Periodo, decimal Despesas, decimal? PercentualRenda, long? MetaMensal);
public record DetalheDespesa(Guid CategoriaId, List<Evolucao> Evolucao);
public record Relatorio(ResumoFinanceiro Resumo, ResumoFinanceiro? Base, Orcamento? Planejado,
    Indicadores Totais, Indicadores Medias, List<LinhaRelatorio> Categorias,
    List<MesRelatorio> SerieMensal, DetalheDespesa? Detalhe);

public sealed partial class Financas
{
    private static Periodo Manual(DateOnly? inicio, DateOnly? fim)
    {
        Validar(inicio.HasValue && fim.HasValue && inicio >= Periodo.InicioControle && fim >= inicio,
            "Informe início e fim ordenados a partir de 01/01/2027.");
        return new Periodo(inicio!.Value, fim!.Value);
    }

    private async Task<Periodo> Resolver(FiltroPeriodo filtro, CancellationToken ct)
    {
        if (filtro.Inicio != null || filtro.Fim != null)
        {
            Validar(filtro.Periodo == null, "Escolha datas ou período automático.");
            return Manual(filtro.Inicio, filtro.Fim);
        }

        var referencia = await Ativos.MaxAsync(l => (DateOnly?)l.Data, ct) ??
            DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "America/Sao_Paulo").DateTime);
        return filtro.Periodo switch
        {
            null or "ultimoMes" => Periodo.UltimosMeses(referencia, 1),
            "3meses" => Periodo.UltimosMeses(referencia, 3),
            "6meses" => Periodo.UltimosMeses(referencia, 6),
            "12meses" => Periodo.UltimosMeses(referencia, 12),
            "ano" => Periodo.AcumuladoAno(referencia),
            "historico" => Periodo.Historico(referencia),
            _ => throw new DomainException(new Erro(400, "DadosInvalidos", "Período desconhecido."))
        };
    }

    public async Task<Relatorio> Historico(FiltroHistorico filtro, CancellationToken ct)
    {
        if (filtro.Inicio1 != null || filtro.Fim1 != null || filtro.Inicio2 != null || filtro.Fim2 != null)
        {
            Validar(filtro.Periodo == null && filtro.CompararCom == null, "Informe apenas as quatro datas.");
            return await Montar(Manual(filtro.Inicio1, filtro.Fim1), Manual(filtro.Inicio2, filtro.Fim2), false, null, ct);
        }

        var mensal = filtro.Periodo is null or "ultimoMes";
        Validar(filtro.Periodo != "historico" && (filtro.CompararCom is null or "anoAnterior" ||
            mensal && filtro.CompararCom == "mesAnterior"), "Comparação inválida.");
        var atual = await Resolver(new(null, null, filtro.Periodo), ct);
        var deslocamento = mensal && filtro.CompararCom != "anoAnterior" ? 1 : 12;
        return await Montar(atual, atual.ComparativoAnterior(deslocamento), false, null, ct);
    }

    public async Task<Relatorio> Painel(FiltroPeriodo filtro, Guid? categoriaDespesaId, CancellationToken ct) =>
        await Montar(await Resolver(filtro, ct), null, true, categoriaDespesaId, ct);

    private async Task<Relatorio> Montar(Periodo periodo, Periodo? anterior, bool metas, Guid? detalhe, CancellationToken ct)
    {
        var categorias = await Categorias.AsNoTracking().OrderBy(c => c.Nome).ThenBy(c => c.Id).ToListAsync(ct);
        var selecionada = detalhe.HasValue
            ? categorias.SingleOrDefault(c => c.Id == detalhe) ?? throw new DomainException(Erro.NotFound)
            : null;
        Validar(selecionada == null || selecionada.Natureza == Natureza.Despesa, "Selecione uma despesa.");

        var consulta = Ativos.AsNoTracking();
        var movimentos = anterior == null
            ? await consulta.Where(l => l.Data >= periodo.Inicio && l.Data <= periodo.Fim).ToListAsync(ct)
            : await consulta.Where(l => (l.Data >= periodo.Inicio && l.Data <= periodo.Fim) ||
                (l.Data >= anterior.Inicio && l.Data <= anterior.Fim)).ToListAsync(ct);
        var atual = ResumoFinanceiro.Calcular(titular, periodo, movimentos);
        var historico = anterior == null ? null : ResumoFinanceiro.Calcular(titular, anterior, movimentos);
        var categoriasComMovimento = movimentos.Select(l => l.CategoriaId).ToHashSet();
        categorias.RemoveAll(c => c.Arquivada && c.Meta == null && !categoriasComMovimento.Contains(c.Id));
        var planejado = metas ? Orcamento.Calcular(titular, categorias, periodo) : null;
        var referencia = historico == null ? planejado : new Orcamento(historico.Total.Renda, historico.Total.Despesas, false);
        var mesesBase = anterior?.Meses ?? periodo.Meses;
        var mediaBase = new Orcamento(referencia?.Renda / mesesBase, referencia?.Despesas / mesesBase,
            referencia?.Parcial ?? false);
        var linhas = categorias.Select(c =>
        {
            var valor = atual.PorCategoria.GetValueOrDefault(c.Id);
            decimal? alvo = metas ? (decimal?)c.Meta?.MensalCentavos * periodo.Meses
                : historico?.PorCategoria.GetValueOrDefault(c.Id);
            var despesa = c.Natureza == Natureza.Despesa;
            return new LinhaRelatorio(c.Id, c.Nome, c.Natureza, c.Arquivada,
                Desvio.Calcular(valor, alvo, despesa),
                Desvio.Calcular(valor / periodo.Meses, alvo / mesesBase, despesa));
        }).ToList();

        var grupos = movimentos.GroupBy(l => (l.Data.Year, l.Data.Month)).ToDictionary(g => g.Key);
        var serie = new List<MesRelatorio>();
        var evolucao = new List<Evolucao>();
        for (var i = 0; i < periodo.Meses; i++)
        {
            var inicio = new DateOnly(periodo.Inicio.Year, periodo.Inicio.Month, 1).AddMonths(i);
            var mes = new Periodo(i == 0 ? periodo.Inicio : inicio,
                i == periodo.Meses - 1 ? periodo.Fim : inicio.AddMonths(1).AddDays(-1));
            var resumo = ResumoFinanceiro.Calcular(titular, mes, grupos.GetValueOrDefault((inicio.Year, inicio.Month))?.AsEnumerable() ?? []);
            serie.Add(new(mes, resumo.Total));
            if (selecionada != null)
            {
                var valor = resumo.PorCategoria.GetValueOrDefault(selecionada.Id);
                evolucao.Add(new(mes, valor, resumo.Total.Renda == 0 ? null : valor / resumo.Total.Renda,
                    selecionada.Meta?.MensalCentavos));
            }
        }
        return new(atual, historico, planejado, Indicadores.Comparar(atual, referencia),
            Indicadores.Comparar(atual, mediaBase, periodo.Meses), linhas, serie,
            selecionada == null ? null : new(selecionada.Id, evolucao));
    }
}
