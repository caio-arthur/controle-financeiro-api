using Domain.Entities;
using Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Infrastructure.Tests;

public sealed class PersistenciaTests : IDisposable
{
    private readonly SqliteConnection _conexao = new("Data Source=:memory:;Foreign Keys=True");
    private readonly Guid _titular = Guid.NewGuid();

    public PersistenciaTests()
    {
        _conexao.Open();
        using var db = Contexto();
        db.Database.Migrate();
    }

    private ApplicationDbContext Contexto() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conexao,
            sqlite => sqlite.MigrationsHistoryTable("migrations")).Options);

    public void Dispose() => _conexao.Dispose();

    [Fact]
    public async Task MigraSemPendenciasEDistingueMetaZeroDeAusente()
    {
        using var db = Contexto();
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var categoria = new Categoria(_titular, Natureza.Despesa, "Lazer");
        categoria.DefinirMeta(0);
        db.Categorias.Add(categoria);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var salva = await db.Categorias.SingleAsync();
        Assert.Equal(salva.Id, salva.Meta!.CategoriaId);
        Assert.Equal(0, salva.Meta.MensalCentavos);
        salva.DefinirMeta(null);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        Assert.Null((await db.Categorias.SingleAsync()).Meta);
    }

    [Fact]
    public async Task UnicidadeConsideraTitularNaturezaENomeNormalizado()
    {
        using var db = Contexto();
        db.Categorias.AddRange(new Categoria(_titular, Natureza.Despesa, "Saúde"),
            new Categoria(_titular, Natureza.Renda, "Saúde"),
            new Categoria(Guid.NewGuid(), Natureza.Despesa, "Saúde"));
        await db.SaveChangesAsync();

        db.Categorias.Add(new Categoria(_titular, Natureza.Despesa, "  SAÚDE "));
        var erro = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(2067, Assert.IsType<SqliteException>(erro.InnerException).SqliteExtendedErrorCode);
        Assert.Equal(3, await db.Categorias.CountAsync());
    }

    [Fact]
    public async Task AlteracaoDeMetaNaoSobrescreveVersaoMaisRecente()
    {
        using var primeiro = Contexto();
        using var segundo = Contexto();
        var categoria = new Categoria(_titular, Natureza.Despesa, "Aluguel");
        primeiro.Categorias.Add(categoria);
        await primeiro.SaveChangesAsync();
        var antiga = await segundo.Categorias.SingleAsync();
        categoria.DefinirMeta(12000);
        await primeiro.SaveChangesAsync();
        antiga.DefinirMeta(5000);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => segundo.SaveChangesAsync());

        using var leitura = Contexto();
        var atual = await leitura.Categorias.SingleAsync();
        Assert.Equal(2, atual.Versao);
        Assert.Equal(12000, atual.Meta!.MensalCentavos);
    }

    [Fact]
    public async Task CancelamentoConcorrentePreservaEdicaoConfirmada()
    {
        using var primeiro = Contexto();
        using var segundo = Contexto();
        var categoria = new Categoria(_titular, Natureza.Despesa, "Lazer");
        var data = new DateOnly(2027, 1, 1);
        var item = new Lancamento(_titular, Natureza.Despesa, categoria, data, 1000, OrigemLancamento.WhatsApp);
        primeiro.Categorias.Add(categoria);
        primeiro.Lancamentos.Add(item);
        await primeiro.SaveChangesAsync();
        var antigo = await segundo.Lancamentos.SingleAsync();
        item.Editar(categoria, data, 1500, null, null);
        await primeiro.SaveChangesAsync();
        antigo.Cancelar(DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => segundo.SaveChangesAsync());

        using var leitura = Contexto();
        var atual = await leitura.Lancamentos.SingleAsync();
        Assert.Equal(1500, atual.ValorCentavos);
        Assert.Null(atual.CanceladoEm);
        Assert.Equal(2, atual.Versao);
    }
}
