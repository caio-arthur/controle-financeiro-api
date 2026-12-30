using Application.Common.Exceptions;
using Application.Common.Interfaces;
using Application.Financeiro;
using Domain.Entities;
using Infrastructure.Persistence;
using System.Text.Json;

namespace API;

// Uma sessão por entrada. A identidade e a chave de escrita ficam no servidor.
internal class ServidorMcp(ApplicationDbContext db, Inbox entrada) : ICurrentUserService
{
    public Guid? UserId => entrada.Titular;
    public bool IsAuthenticated => true;
    private enum Fase { Nova, Negociada, Pronta }
    private Fase fase;

    private static readonly object[] ferramentas =
    [
        new { name = "listar_categorias", description = "Lista categorias ativas do titular.",
            inputSchema = new { type = "object", properties = new {}, additionalProperties = false } },
        new { name = "consultar_resumo", description = "Consulta renda e despesas em centavos no intervalo inclusivo.",
            inputSchema = new { type = "object", additionalProperties = false,
                required = new[] { "inicio", "fim" }, properties = new {
                    inicio = new { type = "string", format = "date" },
                    fim = new { type = "string", format = "date" },
                    periodo = new { type = "null" }
                } } },
        new { name = "registrar_lancamento", description = "Registra um movimento confirmado para a mensagem atual.",
            inputSchema = new { type = "object", additionalProperties = false,
                required = new[] { "natureza", "data", "valorCentavos", "categoriaId" }, properties = new {
                    natureza = new { type = "string", @enum = new[] { "Renda", "Despesa" } },
                    data = new { type = "string", format = "date" },
                    valorCentavos = new { type = "integer", minimum = 1 },
                    categoriaId = new { type = "string", format = "uuid" },
                    contraparte = new { type = new[] { "string", "null" } },
                    observacao = new { type = new[] { "string", "null" } }
                } } }
    ];

    private static bool Texto(JsonElement obj, string nome) =>
        obj.TryGetProperty(nome, out var campo) && campo.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(campo.GetString());

    internal async Task<JsonElement> Atender(JsonElement pedido, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        JsonElement id = default;
        JsonElement Erro(int code, string message) => JsonSerializer.SerializeToElement(new
        {
            jsonrpc = "2.0", id = id.ValueKind == JsonValueKind.Undefined ? (object)null : id, error = new { code, message }
        });
        JsonElement Ok(object result) => JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id, result });
        JsonElement Invalido() => Erro(-32602, "Parâmetros inválidos.");

        if (pedido.ValueKind != JsonValueKind.Object || !Texto(pedido, "jsonrpc") ||
            pedido.GetProperty("jsonrpc").GetString() != "2.0" || !Texto(pedido, "method"))
            return Erro(-32600, "Pedido inválido.");
        var metodo = pedido.GetProperty("method").GetString();
        if (!pedido.TryGetProperty("id", out id))
        {
            if (metodo == "notifications/initialized" && fase == Fase.Negociada)
                fase = Fase.Pronta;
            return default;
        }
        if (id.ValueKind is not (JsonValueKind.Number or JsonValueKind.String))
            return Erro(-32600, "Identificador inválido.");
        if (metodo == "ping") return Ok(new {});
        var p = pedido.TryGetProperty("params", out var parametros) ? parametros : JsonSerializer.SerializeToElement(new {});
        if (p.ValueKind != JsonValueKind.Object) return Invalido();
        if (metodo == "initialize")
        {
            if (fase != Fase.Nova) return Erro(-32600, "Sessão já inicializada.");
            if (!Texto(p, "protocolVersion") || !p.TryGetProperty("capabilities", out var caps) ||
                caps.ValueKind != JsonValueKind.Object || !p.TryGetProperty("clientInfo", out var info) ||
                info.ValueKind != JsonValueKind.Object || !Texto(info, "name") || !Texto(info, "version"))
                return Invalido();
            // Com uma única versão suportada, ela também é a contraproposta.
            fase = Fase.Negociada;
            return Ok(new { protocolVersion = McpLocal.Versao, capabilities = new { tools = new { listChanged = false } },
                serverInfo = new { name = "financas-local", version = "1.0" } });
        }
        if (fase != Fase.Pronta) return Erro(-32002, "Inicialização incompleta.");
        if (metodo == "tools/list")
        {
            if (p.TryGetProperty("cursor", out _)) return Invalido();
            return Ok(new { tools = ferramentas });
        }
        if (metodo != "tools/call") return Erro(-32601, "Método inexistente.");
        if (!Texto(p, "name")) return Invalido();
        var args = p.TryGetProperty("arguments", out var argumentos) ? argumentos : JsonSerializer.SerializeToElement(new {});
        if (args.ValueKind != JsonValueKind.Object) return Invalido();

        var app = new Financas(db, this);
        try
        {
            object resultado;
            switch (p.GetProperty("name").GetString())
            {
                case "listar_categorias":
                    if (args.EnumerateObject().Any()) return Invalido();
                    resultado = await app.ListarCategorias(false, ct);
                    break;
                case "consultar_resumo":
                    var filtro = args.Deserialize<FiltroPeriodo>(McpLocal.Json);
                    if (filtro.Inicio == null || filtro.Fim == null || filtro.Periodo != null) return Invalido();
                    resultado = (await app.Painel(filtro, null, ct)).Resumo.Total;
                    break;
                case "registrar_lancamento":
                    var dados = args.Deserialize<NovoLancamento>(McpLocal.Json);
                    if (!args.TryGetProperty("natureza", out var tipo) || tipo.GetString() is not ("Renda" or "Despesa") ||
                        dados.ValorCentavos <= 0 || dados.CategoriaId == Guid.Empty || !args.TryGetProperty("data", out _))
                        return Invalido();
                    var chave = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(entrada.Original ?? entrada.Id)));
                    resultado = await app.CriarLancamento(dados, chave, ct, OrigemLancamento.WhatsApp);
                    break;
                default: return Erro(-32602, "Ferramenta desconhecida.");
            }
            return Ok(new { isError = false, content = new[] { new { type = "text", text = JsonSerializer.Serialize(resultado, McpLocal.Json) } } });
        }
        catch (JsonException) { return Invalido(); }
        catch (DomainException)
        {
            return Ok(new { isError = true, content = new[] { new { type = "text", text = "Operação financeira recusada." } } });
        }
    }
}
