#nullable enable
using Application.Common.Exceptions;
using Application.Common.Interfaces;
using Application.Common.Models;
using Domain.Entities;
using Domain.Financeiro;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text.Json;

namespace Application.Financeiro;

public sealed partial class Financas(IApplicationDbContext db, ICurrentUserService usuario)
{
    private readonly Guid titular = usuario.UserId ?? throw new DomainException(Erro.Unauthorized);
    private IQueryable<Categoria> Categorias => db.Categorias.Where(c => c.TitularId == titular);
    private IQueryable<Lancamento> Ativos => db.Lancamentos.Where(l => l.TitularId == titular && l.CanceladoEm == null);

    private static void Validar(bool valido, string mensagem)
    {
        if (!valido) throw new DomainException(new Erro(400, "DadosInvalidos", mensagem));
    }

    private static void ConferirVersao(long esperada, long atual)
    {
        Validar(esperada > 0, "Informe a versão atual.");
        if (esperada != atual) throw new DbUpdateConcurrencyException();
    }

    private async Task<Categoria> CategoriaPorId(Guid id, CancellationToken ct) =>
        await Categorias.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new DomainException(Erro.NotFound);

    // O recibo e o recurso são persistidos juntos no mesmo SaveChanges.
    private async Task<T> Criar<T>(string recurso, string chave, object entrada, Func<Task<T>> executar, CancellationToken ct)
    {
        Validar(!string.IsNullOrWhiteSpace(chave) && chave.Length <= 128, "Informe Idempotency-Key de até 128 caracteres.");
        var assinatura = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(entrada)));
        Task<Criacao?> Consultar() => db.Criacoes.AsNoTracking().SingleOrDefaultAsync(
            x => x.TitularId == titular && x.Recurso == recurso && x.Chave == chave, ct);

        T Repetir(Criacao recibo)
        {
            if (recibo.Assinatura != assinatura)
                throw new DomainException(new Erro(409, "ChaveReutilizada", "Chave já utilizada com outros dados."));
            return JsonSerializer.Deserialize<T>(recibo.Resposta)!;
        }

        if (await Consultar() is { } anterior) return Repetir(anterior);
        var resposta = await executar();
        db.Criacoes.Add(new Criacao(titular, recurso, chave, assinatura, JsonSerializer.Serialize(resposta)));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            if (await Consultar() is { } concorrente) return Repetir(concorrente);
            throw;
        }
        return resposta;
    }

    public Task<List<CategoriaDto>> ListarCategorias(bool incluirArquivadas, CancellationToken ct) =>
        Categorias.Where(c => incluirArquivadas || !c.Arquivada).AsNoTracking().OrderBy(c => c.Nome).Select(c => CategoriaDto.De(c)).ToListAsync(ct);

    public Task<CategoriaDto> CriarCategoria(NovaCategoria dados, string chave, CancellationToken ct) =>
        Criar("categorias", chave, dados, () =>
        {
            Validar(Enum.IsDefined(dados.Natureza) && !string.IsNullOrWhiteSpace(dados.Nome), "Informe natureza e nome válidos.");
            var categoria = new Categoria(titular, dados.Natureza, dados.Nome, dados.Descricao);
            db.Categorias.Add(categoria);
            return Task.FromResult(CategoriaDto.De(categoria));
        }, ct);

    public async Task<CategoriaDto> AlterarCategoria(Guid id, AlterarCategoria dados, CancellationToken ct)
    {
        var categoria = await CategoriaPorId(id, ct);
        ConferirVersao(dados.Versao, categoria.Versao);
        Validar(dados.Nome != null || dados.InformouDescricao || dados.Arquivada == true, "Informe uma alteração.");
        Validar(dados.Arquivada != false || !categoria.Arquivada, "Não é possível reativar uma categoria arquivada.");
        if (dados.Nome != null || dados.InformouDescricao)
        {
            var nome = dados.Nome ?? categoria.Nome;
            Validar(!string.IsNullOrWhiteSpace(nome), "Nome obrigatório.");
            categoria.Renomear(nome, dados.InformouDescricao ? dados.Descricao : categoria.Descricao);
        }
        if (dados.Arquivada == true) categoria.Arquivar();
        await db.SaveChangesAsync(ct);
        return CategoriaDto.De(categoria);
    }

    public async Task<CategoriaDto> DefinirMeta(Guid id, DefinirMeta dados, CancellationToken ct)
    {
        var categoria = await CategoriaPorId(id, ct);
        ConferirVersao(dados.Versao, categoria.Versao);
        Validar(dados.MensalCentavos is null or >= 0, "Meta mensal não pode ser negativa.");
        categoria.DefinirMeta(dados.MensalCentavos);
        await db.SaveChangesAsync(ct);
        return CategoriaDto.De(categoria);
    }

    public async Task<ResumoMetas> ListarMetas(CancellationToken ct)
    {
        var categorias = await Categorias.AsNoTracking().ToListAsync(ct);
        var totais = await Ativos.GroupBy(l => l.CategoriaId)
            .Select(g => new { Id = g.Key, Total = g.Sum(l => (decimal)l.ValorCentavos), Ultima = g.Max(l => l.Data) })
            .ToListAsync(ct);
        var referencia = totais.Count == 0
            ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "America/Sao_Paulo").DateTime)
            : totais.Max(t => t.Ultima);
        var periodo = Periodo.Historico(referencia);
        var valores = totais.ToDictionary(t => t.Id, t => t.Total);
        categorias.RemoveAll(c => c.Arquivada && c.Meta == null && !valores.ContainsKey(c.Id));
        var linhas = categorias.OrderBy(c => c.Nome).Select(c =>
        {
            var total = valores.GetValueOrDefault(c.Id);
            var media = decimal.Round(total / periodo.Meses, 0, MidpointRounding.AwayFromZero);
            return new MetaCategoria(c.Id, c.Nome, c.Natureza, c.Arquivada, c.Versao,
                total, media, c.Meta?.MensalCentavos, c.Meta?.AnualCentavos);
        }).ToList();
        var mensal = Orcamento.Calcular(titular, categorias, new Periodo(periodo.Inicio, periodo.Inicio));
        var anual = new Orcamento(mensal.Renda * 12, mensal.Despesas * 12, mensal.Parcial);
        return new ResumoMetas(periodo, linhas, mensal, anual);
    }
}
