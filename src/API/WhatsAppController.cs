using System.Security.Cryptography;
using System.Text.Json;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Application.Common.Interfaces;

namespace API;

[ApiController]
public class WhatsAppController(IConfiguration config, ApplicationDbContext db) : ControllerBase
{
    [HttpGet("/webhooks/whatsapp")]
    public IActionResult Verificar()
    {
        var q = Request.Query;
        return config["WhatsApp:VerifyToken"] is { Length: > 0 } token &&
            q["hub.mode"] == "subscribe" && q["hub.verify_token"] == token
            ? Content(q["hub.challenge"].ToString()) : StatusCode(403);
    }

    [HttpPost("/webhooks/whatsapp")]
    [RequestSizeLimit(1048576)]
    public async Task<IActionResult> Receber(CancellationToken ct)
    {
        if (config["WhatsApp:AppSecret"] is not { Length: > 0 } segredo ||
            config["WhatsApp:PhoneId"] is not { Length: > 0 } destino ||
            config["WhatsApp:From"] is not { Length: > 0 } numero ||
            !Guid.TryParse(config["Titular:Id"], out var titular) || titular == Guid.Empty)
            return StatusCode(503);

        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, ct);
        var hash = HMACSHA256.HashData(System.Text.Encoding.UTF8.GetBytes(segredo), buffer.ToArray());
        var assinatura = Request.Headers["X-Hub-Signature-256"].ToString();
        if (!assinatura.StartsWith("sha256=") || assinatura.Length != 71 ||
            !assinatura[7..].All(Uri.IsHexDigit))
            return Unauthorized();
        if (!CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(assinatura[7..])))
            return Unauthorized();

        try
        {
            using var doc = JsonDocument.Parse(buffer.ToArray());
            foreach (var entry in doc.RootElement.GetProperty("entry").EnumerateArray())
            foreach (var change in entry.GetProperty("changes").EnumerateArray())
            {
                var value = change.GetProperty("value");
                if (!value.TryGetProperty("messages", out var messages) ||
                    value.GetProperty("metadata").GetProperty("phone_number_id").GetString() != destino) continue;
                foreach (var m in messages.EnumerateArray())
                {
                    if (m.GetProperty("from").GetString() != numero || m.GetProperty("type").GetString() != "text") continue;
                    var id = m.GetProperty("id").GetString();
                    if (string.IsNullOrWhiteSpace(id) || !long.TryParse(m.GetProperty("timestamp").GetString(), out var t)
                        || t < 0 || t > 253402300799) return BadRequest();
                    if (await db.Entradas.FindAsync([id], ct) != null) continue;
                    db.Entradas.Add(new Inbox { Id = id, Titular = titular, De = numero, Envio = t,
                        Texto = m.GetProperty("text").GetProperty("body").GetString() });
                }
            }
            await db.SaveChangesAsync(ct);
            return Ok();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return BadRequest();
        }
        catch (Exception) { return StatusCode(503); }
    }

    [Authorize, HttpGet("/api/v1/whatsapp")]
    public async Task<IActionResult> Historico([FromServices] ICurrentUserService user, CancellationToken ct)
    {
        var dados = await db.Entradas.Where(i => i.Titular == user.UserId)
            .OrderByDescending(i => i.Envio).Take(50)
            .Select(i => new { i.Codigo, i.Estado, i.Texto,
                Retorno = db.Respostas.Where(r => r.Id == i.Id).Select(r => new { r.Texto, r.Estado }).FirstOrDefault() })
            .ToListAsync(ct);
        return Ok(new { dados });
    }
}
