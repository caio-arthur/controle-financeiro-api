using Application.Common.Models;
using Application.Financeiro;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace API.Controllers;

[Authorize]
[EnableRateLimiting("PoliticaPadrao")]
public sealed class FinanceiroController(Financas financas) : ApiControllerBase
{
    [HttpGet("~/api/v1/relatorios/resumo")]
    public async Task<ActionResult<Resposta<Relatorio>>> Resumo([FromQuery] FiltroPeriodo filtro,
        [FromQuery] Guid? categoriaDespesaId, CancellationToken ct) =>
        HandleResult(Resposta.Success(await financas.Painel(filtro, categoriaDespesaId, ct)));

    [HttpGet("~/api/v1/relatorios/historico")]
    public async Task<ActionResult<Resposta<Relatorio>>> Historico([FromQuery] FiltroHistorico filtro, CancellationToken ct) =>
        HandleResult(Resposta.Success(await financas.Historico(filtro, ct)));

    [HttpGet("~/api/v1/relatorios/metas")]
    public async Task<ActionResult<Resposta<Relatorio>>> Execucao([FromQuery] FiltroPeriodo filtro, CancellationToken ct) =>
        HandleResult(Resposta.Success(await financas.Painel(filtro, null, ct)));

    [HttpGet("~/api/v1/categorias")]
    public async Task<ActionResult<Resposta<List<CategoriaDto>>>> Categorias([FromQuery] bool incluirArquivadas, CancellationToken ct) =>
        HandleResult(Resposta.Success(await financas.ListarCategorias(incluirArquivadas, ct)));

    [HttpPost("~/api/v1/categorias")]
    [ProducesResponseType<Resposta<CategoriaDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CriarCategoria(NovaCategoria dados,
        [FromHeader(Name = "Idempotency-Key")] string chave, CancellationToken ct)
    {
        var categoria = await financas.CriarCategoria(dados, chave, ct);
        return HandleCreated($"/api/v1/categorias/{categoria.Id}", categoria);
    }

    [HttpPatch("~/api/v1/categorias/{id:guid}")]
    public async Task<ActionResult<Resposta<CategoriaDto>>> EditarCategoria(Guid id, AlterarCategoria dados, CancellationToken ct) =>
        HandleResult(Resposta.Success(await financas.AlterarCategoria(id, dados, ct)));

    [HttpGet("~/api/v1/metas")]
    public async Task<ActionResult<Resposta<ResumoMetas>>> Metas(CancellationToken ct) =>
        HandleResult(Resposta.Success(await financas.ListarMetas(ct)));

    [HttpPut("~/api/v1/metas/{categoriaId:guid}")]
    public async Task<ActionResult<Resposta<CategoriaDto>>> Meta(Guid categoriaId, DefinirMeta dados, CancellationToken ct) =>
        HandleResult(Resposta.Success(await financas.DefinirMeta(categoriaId, dados, ct)));

    [HttpGet("~/api/v1/lancamentos")]
    public async Task<ActionResult<Resposta<PaginaLancamentos>>> Lancamentos([FromQuery] FiltroLancamentos filtro, CancellationToken ct) =>
        HandleResult(Resposta.Success(await financas.ListarLancamentos(filtro, ct)));

    [HttpPost("~/api/v1/lancamentos")]
    [ProducesResponseType<Resposta<LancamentoDto>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> CriarLancamento(NovoLancamento dados,
        [FromHeader(Name = "Idempotency-Key")] string chave, CancellationToken ct)
    {
        var item = await financas.CriarLancamento(dados, chave, ct);
        return HandleCreated($"/api/v1/lancamentos/{item.Id}", item);
    }

    [HttpPatch("~/api/v1/lancamentos/{id:guid}")]
    public async Task<ActionResult<Resposta<LancamentoDto>>> EditarLancamento(Guid id, AlterarLancamento dados, CancellationToken ct) =>
        HandleResult(Resposta.Success(await financas.EditarLancamento(id, dados, ct)));

    [HttpDelete("~/api/v1/lancamentos/{id:guid}")]
    public async Task<IActionResult> Cancelar(Guid id, [FromQuery] long versao, CancellationToken ct)
    {
        await financas.Cancelar(id, versao, ct);
        return NoContent();
    }
}
