using Application.Financeiro;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace API.Controllers;

[Authorize]
[ApiController]
[EnableRateLimiting("PoliticaPadrao")]
[Route("api/v1")]
public sealed class FinanceiroController(Financas financas) : ControllerBase
{
    [HttpGet("categorias")]
    public Task<List<CategoriaDto>> Categorias(CancellationToken ct) => financas.ListarCategorias(ct);

    [HttpPost("categorias")]
    public async Task<IActionResult> CriarCategoria(NovaCategoria dados,
        [FromHeader(Name = "Idempotency-Key")] string chave, CancellationToken ct)
    {
        var categoria = await financas.CriarCategoria(dados, chave, ct);
        return Created($"/api/v1/categorias/{categoria.Id}", categoria);
    }

    [HttpPatch("categorias/{id:guid}")]
    public Task<CategoriaDto> EditarCategoria(Guid id, AlterarCategoria dados, CancellationToken ct) =>
        financas.AlterarCategoria(id, dados, ct);

    [HttpGet("metas")]
    public Task<ResumoMetas> Metas(CancellationToken ct) => financas.ListarMetas(ct);

    [HttpPut("metas/{categoriaId:guid}")]
    public Task<CategoriaDto> Meta(Guid categoriaId, DefinirMeta dados, CancellationToken ct) =>
        financas.DefinirMeta(categoriaId, dados, ct);

    [HttpGet("lancamentos")]
    public Task<PaginaLancamentos> Lancamentos([FromQuery] FiltroLancamentos filtro, CancellationToken ct) =>
        financas.ListarLancamentos(filtro, ct);

    [HttpPost("lancamentos")]
    public async Task<IActionResult> CriarLancamento(NovoLancamento dados,
        [FromHeader(Name = "Idempotency-Key")] string chave, CancellationToken ct)
    {
        var item = await financas.CriarLancamento(dados, chave, ct);
        return Created($"/api/v1/lancamentos/{item.Id}", item);
    }

    [HttpPatch("lancamentos/{id:guid}")]
    public Task<LancamentoDto> EditarLancamento(Guid id, AlterarLancamento dados, CancellationToken ct) =>
        financas.EditarLancamento(id, dados, ct);

    [HttpDelete("lancamentos/{id:guid}")]
    public async Task<IActionResult> Cancelar(Guid id, [FromQuery] long versao, CancellationToken ct)
    {
        await financas.Cancelar(id, versao, ct);
        return NoContent();
    }
}
