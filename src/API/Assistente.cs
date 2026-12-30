#nullable enable
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Application.Financeiro;
using Domain.Entities;
using Domain.Financeiro;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace API;

internal record Proposta(long? Valor, DateOnly? Data, Guid? Categoria, string Descricao, Natureza? Tipo);

internal class Assistente(ApplicationDbContext db, Inbox item, IConfiguration config, IHttpClientFactory clients)
{
    private readonly McpLocal mcp = new(db, item);
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    private static string Reais(decimal valor) => "R$ " + (valor / 100).ToString("N2", Br);
    private static readonly Regex Datas = new(@"\b(\d{1,2}/\d{1,2}/\d{4}|anteontem|ontem|hoje)\b");
    private static readonly Regex Valores = new(@"(?<![\d.,/-])\b\d+(?:\.\d{3})*(?:,\d{1,2})?\b(?![.,/]\d)");

    public async Task<string> Interpretar(CancellationToken ct)
    {
        var dia = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeSeconds(item.Envio),
            TimeZoneInfo.FindSystemTimeZoneById(config["WhatsApp:Zone"] ?? "America/Sao_Paulo")).DateTime);
        var texto = item.Texto.Trim().ToLower(Br);
        if (texto is "resumo" or "resumo mensal" && dia >= Periodo.InicioControle)
        {
            var inicio = new DateOnly(dia.Year, dia.Month, 1);
            var total = await mcp.Chamar<Totais>("consultar_resumo",
                new FiltroPeriodo(inicio, inicio.AddMonths(1).AddDays(-1), null), ct);
            return $"Renda {Reais(total.Renda)}, despesas {Reais(total.Despesas)}.";
        }
        if (texto.StartsWith("corrigir") || texto.StartsWith("cancelar lançamento"))
            return "Faça correções e cancelamentos de lançamentos pela web.";

        var categorias = await mcp.Chamar<List<CategoriaDto>>("listar_categorias", new {}, ct);
        var codigo = Regex.Match(texto, @"#[a-f0-9]{10}\b");
        texto = texto.Replace(codigo.Success ? codigo.Value : "#inexistente", "").Trim();
        var pendentes = db.Entradas.Where(i => i.Titular == item.Titular && i.De == item.De &&
            i.Estado == "Aguardando" && i.Envio <= item.Envio);
        var novo = Regex.IsMatch(texto, @"\b(gastei|gasto|paguei|despesa|recebi|renda|ganhei)\b");
        Inbox? anterior = null;
        if (codigo.Success || !novo)
        {
            if (codigo.Success) pendentes = pendentes.Where(p => p.Codigo == codigo.Value.Substring(1));
            var opcoes = await pendentes.Take(4).ToListAsync(ct);
            if (opcoes.Count > 1) return "Identifique a proposta com " + string.Join(" ou ", opcoes.Select(p => "#" + p.Codigo));
            anterior = opcoes.SingleOrDefault();
            if (codigo.Success && anterior == null) return "Proposta indisponível.";
        }
        if (texto == "cancelar" || texto == "não")
        {
            if (anterior == null) return "Nenhuma proposta selecionada.";
            anterior.Estado = "Cancelado";
            return "Proposta cancelada.";
        }
        var previa = anterior == null ? null : JsonSerializer.Deserialize<Proposta>(anterior.Proposta!);
        item.Original = anterior?.Original ?? anterior?.Id;
        if (anterior != null) anterior.Estado = "Respondido";
        var datas = Datas.Matches(texto);
        DateOnly? data = previa == null ? dia : previa.Data;
        if (datas.Count > 0)
        {
            data = datas[0].Value switch
            {
                "hoje" => dia,
                "ontem" => dia.AddDays(-1),
                "anteontem" => dia.AddDays(-2),
                var d => DateOnly.TryParseExact(d, "d/M/yyyy", Br, DateTimeStyles.None, out var parsed) ? parsed : null
            };
        }
        var resto = Datas.Replace(texto, " ");
        if (datas.Count > 1 || resto.Contains('/') || Regex.IsMatch(resto, @"\b(amanhã|segunda|terça|quarta|quinta|sexta|sábado|domingo|dia|semana|mês)\b"))
            data = null;
        var numeros = Valores.Matches(resto);
        long? valor = previa?.Valor;
        if (numeros.Count > 0)
            valor = numeros.Count == 1 && decimal.TryParse(numeros[0].Value, NumberStyles.Number, Br, out var v)
                && v > 0 && v <= long.MaxValue / 100 ? (long)(v * 100) : null;
        var semValor = Valores.Replace(resto, "");
        if (Regex.IsMatch(semValor, @"\d") || Regex.IsMatch(resto, @"[-+]\s*(r\$\s*)?\d"))
            valor = null;
        var descricao = Regex.Replace(semValor, @"\br\$|\b(gastei|gasto|de|com|em|paguei|recebi|ganhei|despesa|renda|reais|no|na|sim|confirmar)\b", "").Trim(' ', '.', ',');
        var tipo = Regex.IsMatch(texto, @"\b(recebi|ganhei|renda)\b") ? Natureza.Renda :
            novo ? Natureza.Despesa : previa?.Tipo;
        var nomes = categorias.Where(c => resto.Contains(c.Nome.ToLower(Br)) ||
            c.Nome.Equals("Lazer e Entretenimento", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(resto, @"\bcerveja\b") ||
            config.GetSection("WhatsApp:Aliases").GetChildren().Any(a => a.Value == c.Nome && resto.Contains(a.Key.ToLower(Br)))).ToList();
        var categoria = nomes.Count == 0 ? categorias.Find(c => c.Id == previa?.Categoria) : nomes.Count == 1 ? nomes[0] : null;
        var confirmar = texto is "sim" or "confirmar";
        var proposta = new Proposta(valor, data, categoria?.Id, previa?.Descricao ?? descricao, tipo);

        string Pedir(string pergunta)
        {
            item.Estado = "Aguardando";
            item.Proposta = JsonSerializer.Serialize(proposta);
            return $"#{item.Codigo} {pergunta} Para desistir, responda cancelar #{item.Codigo}.";
        }

        if (data == null || data < Periodo.InicioControle)
        {
            proposta = proposta with { Data = null };
            return Pedir("O controle começa em 01/01/2027. Informe uma data válida (dd/mm/aaaa).");
        }
        if (valor == null) return Pedir("Qual o valor em reais?");
        if (categoria == null && nomes.Count == 0 && descricao.Length > 0)
        {
            categoria = await Sugerir(descricao, categorias.Where(c => tipo == null || c.Natureza == tipo).ToList(), ct);
            if (categoria != null)
            {
                proposta = proposta with { Categoria = categoria.Id, Tipo = categoria.Natureza };
                return Pedir($"Confirma {categoria.Natureza} de {Reais(valor.Value)} em {categoria.Nome}, {data:dd/MM/yyyy}? Responda sim.");
            }
        }
        if (categoria == null || tipo != null && tipo != categoria.Natureza)
            return Pedir("Informe uma categoria compatível: " + string.Join(", ", categorias.Select(c => c.Nome)));
        if (tipo == null || anterior != null && !confirmar ||
            Regex.IsMatch(texto, @"\b(não|talvez|ou|quanto|estorno)\b|\?") ||
            Regex.IsMatch(texto, @"\b(recebi|ganhei|renda)\b") && Regex.IsMatch(texto, @"\b(gastei|gasto|paguei|despesa)\b"))
        {
            proposta = proposta with { Tipo = categoria.Natureza };
            return Pedir($"Confirma {categoria.Natureza} de {Reais(valor.Value)} em {categoria.Nome}, {data:dd/MM/yyyy}? Responda sim.");
        }
        Movimento = new(tipo.Value, data.Value, valor.Value, categoria.Id, null, proposta.Descricao);
        return $"Registrei {Reais(valor.Value)} em {categoria.Nome}.";
    }

    public NovoLancamento? Movimento { get; private set; }

    public async Task Registrar(CancellationToken ct)
    {
        if (Movimento == null) return;
        var criado = await mcp.Chamar<LancamentoDto>("registrar_lancamento", Movimento, ct);
        item.LancamentoId = criado.Id;
    }

    private async Task<CategoriaDto?> Sugerir(string descricao, List<CategoriaDto> permitidas, CancellationToken ct)
    {
        if (config["WhatsApp:AiKey"] is not { Length: > 0 } chave || permitidas.Count == 0 ||
            !Regex.IsMatch(descricao, @"^[\p{L} ]{2,80}$")) return null;
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://openrouter.ai/api/v1/chat/completions");
        req.Headers.Authorization = new("Bearer", chave);
        req.Content = JsonContent.Create(new
        {
            model = "openrouter/free",
            messages = new[] { new { role = "user", content = "Classifique a descrição pelo índice (base zero), -1 se incerto. " +
                JsonSerializer.Serialize(new { descricao, categorias = permitidas.Select(c => c.Nome) }) } },
            response_format = new { type = "json_schema", json_schema = new { name = "categoria", strict = true,
                schema = new { type = "object", properties = new { indice = new { type = "integer" } },
                    required = new[] { "indice" }, additionalProperties = false } } }
        });
        try
        {
            using var res = await clients.CreateClient("canal").SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return null;
            var body = await res.Content.ReadFromJsonAsync<JsonElement>(ct);
            using var json = JsonDocument.Parse(body.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()!);
            return permitidas.ElementAtOrDefault(json.RootElement.GetProperty("indice").GetInt32());
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }
}
