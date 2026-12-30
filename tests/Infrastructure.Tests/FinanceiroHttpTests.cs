using API;
using Microsoft.AspNetCore.DataProtection;
using Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Infrastructure.Tests;

public sealed class FinanceiroHttpTests : IDisposable
{
    private readonly string arquivo = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.db");
    private readonly WebApplicationFactory<Program> fabrica;
    private readonly string chave = Guid.NewGuid().ToString("N");

    public FinanceiroHttpTests()
    {
        fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={arquivo};Pooling=False;Foreign Keys=True",
                ["Titular:Id"] = Guid.NewGuid().ToString(),
                ["Titular:Chave"] = chave
            }));
        });
        using var scope = fabrica.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(arquivo, db.Database.GetDbConnection().DataSource);
        db.Database.Migrate();
    }

    public void Dispose()
    {
        fabrica.Dispose();
        File.Delete(arquivo);
    }

    private async Task<HttpClient> Entrar()
    {
        var cliente = fabrica.CreateClient(new() { BaseAddress = new Uri("https://localhost/api/v1/") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetAsync("categorias")).StatusCode);
        var login = await cliente.PostAsJsonAsync("sessao", new { chave });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return cliente;
    }

    private static Task<HttpResponseMessage> Post(HttpClient cliente, string rota, object dados, string? chave = null)
    {
        var pedido = new HttpRequestMessage(HttpMethod.Post, rota) { Content = JsonContent.Create(dados) };
        pedido.Headers.Add("Idempotency-Key", chave ?? Guid.NewGuid().ToString());
        return cliente.SendAsync(pedido);
    }

    private static async Task<JsonElement> Criado(HttpResponseMessage resposta)
    {
        Assert.Equal(HttpStatusCode.Created, resposta.StatusCode);
        var dados = await Dados(resposta);
        Assert.EndsWith(dados.GetProperty("id").GetString(), resposta.Headers.Location?.ToString());
        return dados;
    }

    private static async Task<JsonElement> Dados(HttpResponseMessage resposta)
    {
        resposta.EnsureSuccessStatusCode();
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(corpo.GetProperty("sucesso").GetBoolean());
        Assert.Equal(JsonValueKind.Null, corpo.GetProperty("erro").ValueKind);
        return corpo.GetProperty("dados");
    }

    [Fact]
    public async Task RelatoriosComparamIntervalosMetasECancelamentos()
    {
        using var cliente = await Entrar();
        async Task<Guid> Categoria(string natureza) =>
            (await Criado(await Post(cliente, "categorias", new { natureza, nome = natureza }))).GetProperty("id").GetGuid();
        var renda = await Categoria("Renda");
        var despesa = await Categoria("Despesa");
        async Task<JsonElement> Registrar(Guid categoriaId, string natureza, string data, int valorCentavos) =>
            await Criado(await Post(cliente, "lancamentos", new { categoriaId, natureza, data, valorCentavos }));
        await Registrar(renda, "Renda", "2027-01-31", 100000);
        await Registrar(renda, "Renda", "2027-02-01", 100000);
        await Registrar(despesa, "Despesa", "2027-01-31", 50000);
        var item = await Registrar(despesa, "Despesa", "2027-02-01", 60000);
        var comparacao = await Dados(await cliente.GetAsync("relatorios/historico"));
        var gastos = comparacao.GetProperty("totais").GetProperty("despesas");
        Assert.Equal(10000, gastos.GetProperty("diferenca").GetDecimal());
        Assert.Equal(.2m, gastos.GetProperty("variacaoRelativa").GetDecimal());
        const string intervalo = "inicio=2027-01-31&fim=2027-02-01";
        var painel = await Dados(await cliente.GetAsync($"relatorios/resumo?{intervalo}&categoriaDespesaId={despesa}"));
        var resumo = painel.GetProperty("resumo");
        Assert.Equal(90000, resumo.GetProperty("total").GetProperty("economia").GetDecimal());
        Assert.Equal(.45m, resumo.GetProperty("total").GetProperty("taxaEconomia").GetDecimal());
        Assert.Equal(45000, resumo.GetProperty("economiaMedia").GetDecimal());
        Assert.Equal(.6m, painel.GetProperty("detalhe").GetProperty("evolucao")[1].GetProperty("percentualRenda").GetDecimal());
        (await cliente.PutAsJsonAsync($"metas/{despesa}", new { versao = 1, mensalCentavos = 50000 })).EnsureSuccessStatusCode();
        var metas = await Dados(await cliente.GetAsync($"relatorios/metas?{intervalo}"));
        Assert.Equal(100000, metas.GetProperty("planejado").GetProperty("despesas").GetDecimal());
        Assert.True(metas.GetProperty("planejado").GetProperty("parcial").GetBoolean());
        var id = item.GetProperty("id").GetGuid();
        (await cliente.DeleteAsync($"lancamentos/{id}?versao=1")).EnsureSuccessStatusCode();
        var livre = await Dados(await cliente.GetAsync("relatorios/historico?inicio1=2027-02-01&fim1=2027-03-31&inicio2=2027-01-01&fim2=2027-01-31"));
        Assert.Equal(0, livre.GetProperty("serieMensal")[1].GetProperty("total").GetProperty("renda").GetDecimal());
        Assert.Equal(-50000, livre.GetProperty("totais").GetProperty("despesas").GetProperty("diferenca").GetDecimal());
    }

    [Fact]
    public async Task RelatoriosSemDadosDistinguemBaseIndisponivelEDatasInvalidas()
    {
        using var cliente = await Entrar();
        var historico = await Dados(await cliente.GetAsync("relatorios/historico?periodo=3meses"));
        Assert.Equal(JsonValueKind.Null, historico.GetProperty("base").ValueKind);
        Assert.Equal(JsonValueKind.Null, historico.GetProperty("totais").GetProperty("renda").GetProperty("diferenca").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync("relatorios/resumo?inicio=2026-12-31&fim=2027-01-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync("relatorios/historico?inicio1=2027-01-01")).StatusCode);
    }

    [Fact]
    public async Task RepeticaoDePostEDuplicidadeDeNomeTemTratamentosDistintos()
    {
        using var cliente = await Entrar();
        var dados = new { nome = "Saúde", natureza = "Despesa" };
        var original = await Criado(await Post(cliente, "categorias", dados, "abc"));
        var repetido = await Criado(await Post(cliente, "categorias", dados, "abc"));
        Assert.Equal(original.GetProperty("id").GetGuid(), repetido.GetProperty("id").GetGuid());
        var outra = new { nome = "  SAÚDE ", natureza = "Despesa" };
        Assert.Equal(HttpStatusCode.Conflict, (await Post(cliente, "categorias", outra, "abc")).StatusCode);
        var duplicada = await Post(cliente, "categorias", outra);
        Assert.Equal(HttpStatusCode.Conflict, duplicada.StatusCode);
        Assert.Contains("CategoriaDuplicada", await duplicada.Content.ReadAsStringAsync());
        var segunda = await Criado(await Post(cliente, "categorias", new { nome = "Casa", natureza = "Despesa" }));
        var id = segunda.GetProperty("id").GetGuid();
        var renomear = await cliente.PatchAsJsonAsync($"categorias/{id}", new { versao = 1, nome = "saúde" });
        Assert.Equal(HttpStatusCode.Conflict, renomear.StatusCode);
    }

    [Fact]
    public async Task RecursosDeOutroTitularFicamForaDasConsultasEAlteracoes()
    {
        using var cliente = await Entrar();
        using var scope = fabrica.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var outro = Guid.NewGuid();
        var categoria = new Domain.Entities.Categoria(outro, Domain.Entities.Natureza.Despesa, "Privada");
        db.Categorias.Add(categoria);
        var item = new Domain.Entities.Lancamento(outro, categoria.Natureza, categoria,
            new DateOnly(2027, 1, 1), 1000, Domain.Entities.OrigemLancamento.Web);
        db.Lancamentos.Add(item);
        await db.SaveChangesAsync();

        var categorias = await Dados(await cliente.GetAsync("categorias"));
        Assert.Equal(0, categorias.GetArrayLength());
        var metas = await Dados(await cliente.GetAsync("metas"));
        Assert.Equal(0, metas.GetProperty("categorias").GetArrayLength());
        var lista = await Dados(await cliente.GetAsync("lancamentos"));
        Assert.Equal(0, lista.GetProperty("total").GetInt32());
        var meta = await cliente.PutAsJsonAsync($"metas/{categoria.Id}", new { versao = 1, mensalCentavos = 100 });
        Assert.Equal(HttpStatusCode.NotFound, meta.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.DeleteAsync($"lancamentos/{item.Id}?versao=1")).StatusCode);
    }

    [Fact]
    public async Task ValidaChavePeriodoCategoriaArquivadaEMetaOmitida()
    {
        using var cliente = await Entrar();
        var dados = new { nome = "Casa", natureza = "Despesa" };
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.PostAsJsonAsync("categorias", dados)).StatusCode);
        var categoria = await Criado(await Post(cliente, "categorias", dados));
        var id = categoria.GetProperty("id").GetGuid();
        var semValor = await cliente.PutAsJsonAsync($"metas/{id}", new { versao = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, semValor.StatusCode);
        var falha = await semValor.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(falha.GetProperty("sucesso").GetBoolean());
        Assert.Equal(400, falha.GetProperty("erro").GetProperty("codigo").GetInt32());
        var arquivar = await cliente.PatchAsJsonAsync($"categorias/{id}", new { versao = 1, arquivada = true });
        Assert.True((await Dados(arquivar)).GetProperty("arquivada").GetBoolean());
        Assert.Empty((await Dados(await cliente.GetAsync("categorias"))).EnumerateArray());
        Assert.Single((await Dados(await cliente.GetAsync("categorias?incluirArquivadas=true"))).EnumerateArray());
        foreach (var rota in new[] { "metas", "relatorios/resumo" })
        {
            var resumo = await Dados(await cliente.GetAsync(rota));
            Assert.Empty(resumo.GetProperty("categorias").EnumerateArray());
        }
        var compra = new { categoriaId = id, natureza = "Despesa", data = "2027-03-01", valorCentavos = 100 };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(cliente, "lancamentos", compra)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetAsync("lancamentos?inicio=2027-02-01&fim=2027-01-01")).StatusCode);
    }

    [Fact]
    public async Task MetaCompartilhaVersaoComCategoria()
    {
        using var cliente = await Entrar();
        var categoria = await Criado(await Post(cliente, "categorias", new { nome = "Lazer", natureza = "Despesa" }));
        var id = categoria.GetProperty("id").GetGuid();
        var meta = new { versao = 1, mensalCentavos = 10000 };
        (await cliente.PutAsJsonAsync($"metas/{id}", meta)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PutAsJsonAsync($"metas/{id}", meta)).StatusCode);
        var conflito = await cliente.PatchAsJsonAsync($"categorias/{id}", new { versao = 1, nome = "Viagem" });
        Assert.Equal(HttpStatusCode.Conflict, conflito.StatusCode);
        Assert.Contains("ConflitoVersao", await conflito.Content.ReadAsStringAsync());
        var metas = await Dados(await cliente.GetAsync("metas"));
        Assert.Equal(120000, metas.GetProperty("categorias")[0].GetProperty("anualCentavos").GetInt64());
        var limpar = new { versao = 2, mensalCentavos = (long?)null };
        (await cliente.PutAsJsonAsync($"metas/{id}", limpar)).EnsureSuccessStatusCode();
        var invalida = await cliente.PutAsJsonAsync($"metas/{id}", new { versao = 3, mensalCentavos = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, invalida.StatusCode);
    }

    [Fact]
    public async Task LancamentoRespeitaCorteVersaoCancelamentoEMetas()
    {
        using var cliente = await Entrar();
        var categoria = await Criado(await Post(cliente, "categorias", new { nome = "Lazer", natureza = "Despesa" }));
        var categoriaId = categoria.GetProperty("id").GetGuid();
        var dados = new { categoriaId, natureza = "Despesa", data = "2027-02-01", valorCentavos = 1000, observacao = "Cinema" };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(cliente, "lancamentos", dados with { data = "2026-12-31" })).StatusCode);
        var item = await Criado(await Post(cliente, "lancamentos", dados, "compra"));
        await Criado(await Post(cliente, "lancamentos", dados, "compra"));
        var rota = $"lancamentos/{item.GetProperty("id").GetGuid()}";
        var edicao = new { versao = 1, valorCentavos = 1200 };
        (await cliente.PatchAsJsonAsync(rota, edicao)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.PatchAsJsonAsync(rota, edicao)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await cliente.DeleteAsync(rota + "?versao=1")).StatusCode);
        var lista = await Dados(await cliente.GetAsync("lancamentos?busca=Cinema&inicio=2027-02-01&fim=2027-02-01"));
        Assert.Equal(1, lista.GetProperty("total").GetInt32());
        var metas = await Dados(await cliente.GetAsync("metas"));
        Assert.Equal(600, metas.GetProperty("categorias")[0].GetProperty("mediaMensalCentavos").GetInt64());
        Assert.Equal(HttpStatusCode.NoContent, (await cliente.DeleteAsync(rota + "?versao=2")).StatusCode);
        var final = await Dados(await cliente.GetAsync("lancamentos"));
        Assert.Equal(0, final.GetProperty("total").GetInt32());
    }
}
