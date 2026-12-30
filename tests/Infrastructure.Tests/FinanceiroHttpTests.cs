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
                ["Titular:Chave"] = chave,
                ["WhatsApp:From"] = "5511",
                ["WhatsApp:PhoneId"] = "123",
                ["WhatsApp:AppSecret"] = "teste",
                ["WhatsApp:Enabled"] = "false"
            }));
        });
        using var scope = fabrica.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(arquivo, db.Database.GetDbConnection().DataSource);
        db.Database.Migrate();
    }

    [Fact]
    public async Task CanalRecuperaReservaSemDuplicarMovimento()
    {
        using var cliente = await Entrar();
        await Criado(await Post(cliente, "categorias", new { natureza = "Despesa", nome = "Lazer e Entretenimento" }));
        async Task<HttpStatusCode> Enviar(string id, string body, string from = "5511", string secret = "teste")
        {
            var mensagem = new { id, from, timestamp = "1800000000", type = "text", text = new { body } };
            var value = new { metadata = new { phone_number_id = "123" }, messages = new[] { mensagem } };
            var payload = JsonSerializer.SerializeToUtf8Bytes(new { entry = new[] { new { changes = new[] { new { value } } } } });
            using var req = new HttpRequestMessage(HttpMethod.Post, "/webhooks/whatsapp") { Content = new ByteArrayContent(payload) };
            var mac = System.Security.Cryptography.HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(secret), payload);
            req.Headers.Add("X-Hub-Signature-256", "sha256=" + Convert.ToHexString(mac));
            return (await cliente.SendAsync(req)).StatusCode;
        }
        const string compra = "gasto de R$ 10 com cerveja";
        Assert.Equal(HttpStatusCode.Unauthorized, await Enviar("x", compra, secret: "outra"));
        Assert.Equal(HttpStatusCode.OK, await Enviar("y", compra, "999"));
        Assert.Equal(HttpStatusCode.OK, await Enviar("a", compra));
        Assert.Equal(HttpStatusCode.OK, await Enviar("a", compra));
        using var scope = fabrica.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var entrada = await db.Entradas.SingleAsync();
        entrada.Estado = "Processando";
        entrada.Proxima = 1;
        await db.SaveChangesAsync();
        var worker = fabrica.Services.GetRequiredService<CanalWorker>();
        await worker.Ciclo(default);
        await Enviar("a", compra);
        await worker.Ciclo(default);
        db.ChangeTracker.Clear();
        Assert.Equal(1000, (await db.Lancamentos.SingleAsync()).ValorCentavos);
        Assert.Equal("Registrei R$ 10,00 em Lazer e Entretenimento.", (await db.Respostas.SingleAsync()).Texto);
        await Enviar("b", compra);
        await worker.Ciclo(default);
        Assert.Equal(2, await db.Lancamentos.CountAsync());
        await Enviar("c", "Gastei com cerveja");
        await worker.Ciclo(default);
        Assert.Equal("Aguardando", (await db.Entradas.SingleAsync(i => i.Id == "c")).Estado);
        await Enviar("d", "12,50");
        await worker.Ciclo(default);
        await Enviar("e", "sim");
        await worker.Ciclo(default);
        Assert.Equal(3250, await db.Lancamentos.SumAsync(l => l.ValorCentavos));
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetAsync("whatsapp")).StatusCode);
    }

    private sealed class Provedor : HttpMessageHandler, IHttpClientFactory
    {
        public int Chamadas;
        public HttpClient CreateClient(string name) => new(this, false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Chamadas++;
            if (Chamadas == 1) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            if (Chamadas == 2) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { messages = new[] { new { id = "meta" } } })
            });
            throw new HttpRequestException();
        }
    }

    [Fact]
    public async Task OutboxRecuperaIndisponibilidadeEIsolaEnvioIncerto()
    {
        using var scope = fabrica.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Titular:Id"] = sp.GetRequiredService<IConfiguration>()["Titular:Id"],
            ["WhatsApp:From"] = "5511", ["WhatsApp:PhoneId"] = "123",
            ["WhatsApp:Version"] = "v1.0", ["WhatsApp:AccessToken"] = "fake"
        }).Build();
        using var fake = new Provedor();
        using var worker = new CanalWorker(sp.GetRequiredService<IServiceScopeFactory>(), config, fake,
            TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<CanalWorker>.Instance);
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var agora = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        async Task Adicionar(string id, long limite)
        {
            db.Respostas.Add(new RespostaWa { Id = id, Titular = Guid.Parse(config["Titular:Id"]!), Para = "5511",
                Texto = "teste", Limite = limite });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await worker.Ciclo(default);
        }
        await Adicionar("1", agora + 500);
        var r = await db.Respostas.SingleAsync();
        Assert.Equal("Pendente", r.Estado);
        Assert.True(r.Proxima > agora);
        r.Proxima = 0;
        await db.SaveChangesAsync();
        await worker.Ciclo(default);
        await db.Entry(r).ReloadAsync();
        Assert.Equal("meta", r.Provedor);
        Assert.Equal(2, r.Tentativas);
        await Adicionar("2", agora + 500);
        await Adicionar("3", agora - 1);
        Assert.Equal("Revisar", (await db.Respostas.SingleAsync(x => x.Id == "2")).Estado);
        Assert.Equal("Somente web", (await db.Respostas.SingleAsync(x => x.Id == "3")).Estado);
        Assert.Equal(3, fake.Chamadas);
    }

    private sealed class Modelo : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var payload = await request.Content!.ReadAsStringAsync(ct);
            Assert.DoesNotContain("5511", payload);
            Assert.DoesNotContain("12345", payload);
            if (payload.Contains("cinema")) return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { choices = new[] { new { message = new { content = "{\"indice\":0}" } } } })
            };
        }
    }

    [Fact]
    public async Task IaExigeConfirmacaoEDeixaPendenciaSemCota()
    {
        using var cliente = await Entrar();
        await Criado(await Post(cliente, "categorias", new { natureza = "Despesa", nome = "Lazer" }));
        using var scope = fabrica.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Titular:Id"] = sp.GetRequiredService<IConfiguration>()["Titular:Id"],
            ["WhatsApp:From"] = "5511", ["WhatsApp:AiKey"] = "fake"
        }).Build();
        using var modelo = new Modelo();
        using var worker = new CanalWorker(sp.GetRequiredService<IServiceScopeFactory>(), cfg, modelo,
            TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<CanalWorker>.Instance);
        var db = sp.GetRequiredService<ApplicationDbContext>();
        foreach (var texto in new[] { "gastei 12345 com teatro", "gastei 12345 com cinema" })
        {
            db.Entradas.Add(new Inbox { Id = texto, Titular = Guid.Parse(cfg["Titular:Id"]!), De = "5511",
                Texto = texto, Envio = 1800000000 });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            await worker.Ciclo(default);
        }
        Assert.Equal(2, await db.Entradas.CountAsync(i => i.Estado == "Aguardando"));
        Assert.Contains("Confirma", (await db.Respostas.SingleAsync(r => r.Id.Contains("teatro"))).Texto);
        Assert.Contains("categoria", (await db.Respostas.SingleAsync(r => r.Id.Contains("cinema"))).Texto);
        Assert.Empty(await db.Lancamentos.ToListAsync());
    }

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2099-12-31")]
    public async Task McpNegociaEDescobreFerramentas(string versao)
    {
        using var scope = fabrica.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var servidor = new ServidorMcp(db, new Inbox { Titular = Guid.NewGuid(), Id = "msg" });
        Task<JsonElement> Pedir(string method, object parametros) =>
            servidor.Atender(JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = method, method, @params = parametros }), default);
        async Task<int> Codigo(string method, object parametros) =>
            (await Pedir(method, parametros)).GetProperty("error").GetProperty("code").GetInt32();

        Assert.Equal(-32002, await Codigo("tools/list", new {}));
        Assert.Equal(-32602, await Codigo("initialize", new {}));
        var info = new { protocolVersion = versao, capabilities = new {}, clientInfo = new { name = "teste", version = "1" } };
        var resposta = await Pedir("initialize", info);
        Assert.Equal("initialize", resposta.GetProperty("id").GetString());
        var inicio = resposta.GetProperty("result");
        Assert.Equal("2025-06-18", inicio.GetProperty("protocolVersion").GetString());
        Assert.False(inicio.GetProperty("capabilities").GetProperty("tools").GetProperty("listChanged").GetBoolean());
        Assert.Equal(-32002, await Codigo("tools/call", new { name = "listar_categorias" }));
        var aviso = await servidor.Atender(JsonSerializer.SerializeToElement(new
        {
            jsonrpc = "2.0", method = "notifications/initialized"
        }), default);
        Assert.Equal(JsonValueKind.Undefined, aviso.ValueKind);
        Assert.Equal(-32600, await Codigo("initialize", info));
        var lista = (await Pedir("tools/list", new {})).GetProperty("result").GetProperty("tools");
        Assert.Equal(new[] { "listar_categorias", "consultar_resumo", "registrar_lancamento" },
            lista.EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        foreach (var t in lista.EnumerateArray())
        {
            var schema = t.GetProperty("inputSchema");
            Assert.Equal("object", schema.GetProperty("type").GetString());
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        }
        Assert.Equal(-32601, await Codigo("tools/delete", new {}));
        Assert.Equal(-32602, await Codigo("tools/call", new { name = "excluir" }));
        Assert.Equal(-32602, await Codigo("tools/call", new { name = "registrar_lancamento", arguments = new { titular = Guid.NewGuid() } }));
        Assert.Empty(await db.Lancamentos.ToListAsync());
        var cliente = new McpLocal(db, new Inbox { Titular = Guid.NewGuid() });
        await Assert.ThrowsAsync<InvalidOperationException>(() => cliente.Chamar<int>("excluir", new {}, default));
        var totais = await cliente.Chamar<Domain.Financeiro.Totais>("consultar_resumo",
            new { inicio = "2027-01-01", fim = "2027-01-31" }, default);
        Assert.Equal(0, totais.Despesas);
    }

    [Fact]
    public async Task McpMantemTitularEIdempotenciaEntreSessoes()
    {
        using var cliente = await Entrar();
        var categoria = await Criado(await Post(cliente, "categorias", new { natureza = "Despesa", nome = "Cinema" }));
        using var scope = fabrica.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var titular = Guid.Parse(sp.GetRequiredService<IConfiguration>()["Titular:Id"]!);
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var dados = new { natureza = "Despesa", data = "2027-01-10", valorCentavos = 1200,
            categoriaId = categoria.GetProperty("id").GetGuid() };
        var outro = new McpLocal(db, new Inbox { Titular = Guid.NewGuid(), Id = "outra" });
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            outro.Chamar<Application.Financeiro.LancamentoDto>("registrar_lancamento", dados, default));
        Assert.Empty(await db.Lancamentos.ToListAsync());
        foreach (var id in new[] { "primeira", "confirmacao" })
        {
            var canal = new McpLocal(db, new Inbox { Titular = titular, Id = id, Original = "primeira" });
            await canal.Chamar<Application.Financeiro.LancamentoDto>("registrar_lancamento", dados, default);
            var resumo = await canal.Chamar<Domain.Financeiro.Totais>("consultar_resumo",
                new { inicio = "2027-01-01", fim = "2027-01-31" }, default);
            Assert.Equal(1200, resumo.Despesas);
        }
        Assert.Equal(titular, (await db.Lancamentos.SingleAsync()).TitularId);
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
