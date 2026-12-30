using Infrastructure.Persistence;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace API;

internal class McpLocal(ApplicationDbContext db, Inbox entrada)
{
    internal const string Versao = "2025-06-18";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict
    };

    private readonly ServidorMcp servidor = new(db, entrada);
    private HashSet<string> ferramentas;
    private int sequencia;

    private async Task<JsonElement> Solicitar(string metodo, object parametros, CancellationToken ct)
    {
        var id = ++sequencia;
        var pedido = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id, method = metodo, @params = parametros }, Json);
        var resposta = await servidor.Atender(pedido, ct);
        if (resposta.GetProperty("jsonrpc").GetString() != "2.0" || resposta.GetProperty("id").GetInt32() != id ||
            resposta.TryGetProperty("error", out _))
            throw new InvalidOperationException("Resposta MCP inválida ou pedido rejeitado.");
        return resposta.GetProperty("result");
    }

    private async Task Iniciar(CancellationToken ct)
    {
        var inicio = await Solicitar("initialize", new
        {
            protocolVersion = Versao, capabilities = new {},
            clientInfo = new { name = "assistente-financeiro", version = "1.0" }
        }, ct);
        if (inicio.GetProperty("protocolVersion").GetString() != Versao ||
            !inicio.GetProperty("capabilities").TryGetProperty("tools", out _))
            throw new InvalidOperationException("Servidor MCP incompatível.");

        await servidor.Atender(JsonSerializer.SerializeToElement(new
        {
            jsonrpc = "2.0", method = "notifications/initialized"
        }), ct);
        var lista = await Solicitar("tools/list", new {}, ct);
        ferramentas = lista.GetProperty("tools").EnumerateArray()
            .Where(t => t.GetProperty("inputSchema").GetProperty("type").GetString() == "object")
            .Select(t => t.GetProperty("name").GetString()).ToHashSet(StringComparer.Ordinal);
    }

    public async Task<T> Chamar<T>(string name, object arguments, CancellationToken ct)
    {
        if (ferramentas == null) await Iniciar(ct);
        if (!ferramentas.Contains(name)) throw new InvalidOperationException("Ferramenta MCP indisponível.");
        var resultado = await Solicitar("tools/call", new { name, arguments }, ct);
        if (resultado.GetProperty("isError").GetBoolean())
            throw new InvalidOperationException("A ferramenta financeira recusou a operação.");
        return JsonSerializer.Deserialize<T>(resultado.GetProperty("content")[0].GetProperty("text").GetString(), Json);
    }
}
