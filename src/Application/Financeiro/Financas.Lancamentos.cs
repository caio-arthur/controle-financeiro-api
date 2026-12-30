#nullable enable
using Application.Common.Exceptions;
using Application.Common.Models;
using Domain.Entities;
using Domain.Financeiro;
using Microsoft.EntityFrameworkCore;

namespace Application.Financeiro;

public sealed partial class Financas
{
    private static void ValidarMovimento(Categoria categoria, Natureza natureza, DateOnly data, long valor,
        Guid? categoriaAnterior = null)
    {
        Validar(categoria.Natureza == natureza, "Categoria incompatível com a natureza.");
        Validar(!categoria.Arquivada || categoria.Id == categoriaAnterior, "Categoria arquivada.");
        Validar(data >= Periodo.InicioControle, "Data anterior a 01/01/2027.");
        Validar(valor > 0, "Informe valor positivo em centavos.");
    }

    public Task<LancamentoDto> CriarLancamento(NovoLancamento dados, string chave, CancellationToken ct,
        OrigemLancamento origem = OrigemLancamento.Web) =>
        Criar(origem == OrigemLancamento.Web ? "lancamentos" : "whatsapp", chave, dados, async () =>
        {
            Validar(Enum.IsDefined(dados.Natureza) && dados.CategoriaId != Guid.Empty, "Informe natureza e categoria.");
            var categoria = await CategoriaPorId(dados.CategoriaId, ct);
            ValidarMovimento(categoria, dados.Natureza, dados.Data, dados.ValorCentavos);
            var item = new Lancamento(titular, dados.Natureza, categoria, dados.Data,
                dados.ValorCentavos, origem, dados.Contraparte, dados.Observacao);
            db.Lancamentos.Add(item);
            return LancamentoDto.De(item);
        }, ct);

    private async Task<Lancamento> ParaAlteracao(Guid id, long versao, CancellationToken ct)
    {
        var item = await db.Lancamentos.SingleOrDefaultAsync(l => l.TitularId == titular && l.Id == id, ct)
            ?? throw new DomainException(Erro.NotFound);
        ConferirVersao(versao, item.Versao);
        Validar(item.CanceladoEm == null, "Lançamento cancelado.");
        return item;
    }

    public async Task<LancamentoDto> EditarLancamento(Guid id, AlterarLancamento dados, CancellationToken ct)
    {
        var item = await ParaAlteracao(id, dados.Versao, ct);
        Validar(dados.Data != null || dados.ValorCentavos != null || dados.CategoriaId != null ||
            dados.InformouContraparte || dados.InformouObservacao, "Informe uma alteração.");
        var categoria = await CategoriaPorId(dados.CategoriaId ?? item.CategoriaId, ct);
        var data = dados.Data ?? item.Data;
        var valor = dados.ValorCentavos ?? item.ValorCentavos;
        ValidarMovimento(categoria, item.Natureza, data, valor, item.CategoriaId);
        item.Editar(categoria, data, valor, dados.InformouContraparte ? dados.Contraparte : item.Contraparte,
            dados.InformouObservacao ? dados.Observacao : item.Observacao);
        await db.SaveChangesAsync(ct);
        return LancamentoDto.De(item);
    }

    public async Task Cancelar(Guid id, long versao, CancellationToken ct)
    {
        var item = await ParaAlteracao(id, versao, ct);
        item.Cancelar(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    public async Task<PaginaLancamentos> ListarLancamentos(FiltroLancamentos filtro, CancellationToken ct)
    {
        Validar(filtro.Pagina > 0 && filtro.Tamanho is >= 1 and <= 200 &&
            (long)(filtro.Pagina - 1) * filtro.Tamanho <= int.MaxValue, "Paginação inválida.");
        Validar((filtro.Inicio ?? Periodo.InicioControle) >= Periodo.InicioControle &&
            (filtro.Fim ?? DateOnly.MaxValue) >= (filtro.Inicio ?? Periodo.InicioControle), "Período inválido.");
        var consulta = Ativos.AsNoTracking();
        if (filtro.Inicio is { } inicio) consulta = consulta.Where(l => l.Data >= inicio);
        if (filtro.Fim is { } fim) consulta = consulta.Where(l => l.Data <= fim);
        if (filtro.Natureza is { } natureza)
        {
            Validar(Enum.IsDefined(natureza), "Natureza inválida.");
            consulta = consulta.Where(l => l.Natureza == natureza);
        }
        if (filtro.CategoriaId is { } id) consulta = consulta.Where(l => l.CategoriaId == id);
        if (!string.IsNullOrWhiteSpace(filtro.Busca))
        {
            var termo = filtro.Busca.Trim();
            consulta = consulta.Where(l => (l.Contraparte != null && l.Contraparte.Contains(termo))
                || (l.Observacao != null && l.Observacao.Contains(termo)));
        }

        var total = await consulta.CountAsync(ct);
        var itens = await consulta.OrderByDescending(l => l.Data).ThenBy(l => l.Id)
            .Skip((filtro.Pagina - 1) * filtro.Tamanho).Take(filtro.Tamanho)
            .Select(l => LancamentoDto.De(l)).ToListAsync(ct);
        return new PaginaLancamentos(total, filtro.Pagina, filtro.Tamanho, itens);
    }
}
