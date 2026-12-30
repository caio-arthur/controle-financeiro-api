using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Text.Json;

namespace API;

public class CanalWorker(IServiceScopeFactory scopes, IConfiguration config, IHttpClientFactory clients,
    TimeProvider clock, ILogger<CanalWorker> logger) : BackgroundService
{
    private long Agora => clock.GetUtcNow().ToUnixTimeSeconds();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try { await Ciclo(ct); }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Falha no ciclo do WhatsApp. Nova tentativa no próximo ciclo.");
            }
        }
    }

    public async Task Ciclo(CancellationToken ct)
    {
        if (!Guid.TryParse(config["Titular:Id"], out var titular)) return;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var agora = Agora;
        var numero = config["WhatsApp:From"];
        var item = await db.Entradas.Where(i => i.Titular == titular && i.De == numero &&
            (i.Estado == "Recebido" || i.Estado == "Processando") && i.Proxima <= agora)
            .OrderBy(i => i.Envio).ThenBy(i => i.Id).FirstOrDefaultAsync(ct);
        if (item != null)
        {
            item.Estado = "Processando";
            item.Proxima = agora + 120;
            item.Tentativas++;
            await db.SaveChangesAsync(ct);
            try
            {
                var assistente = new Assistente(db, item, config, clients);
                var resposta = await assistente.Interpretar(ct);
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                await assistente.Registrar(ct);
                if (item.Estado == "Processando") item.Estado = "Concluído";
                db.Respostas.Add(new RespostaWa { Id = item.Id, Titular = titular, Para = item.De,
                    Texto = resposta, Limite = item.Envio + 86400 });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                db.ChangeTracker.Clear();
                await db.Entradas.Where(i => i.Id == item.Id && i.Estado == "Processando" && i.Proxima == item.Proxima)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.Estado, item.Tentativas >= 5 ? "Falha" : "Recebido")
                        .SetProperty(i => i.Proxima, agora + (15L << item.Tentativas)), ct);
            }
        }
        db.ChangeTracker.Clear();
        var envio = await db.Respostas.Where(r => r.Titular == titular && r.Para == numero &&
            (r.Estado == "Pendente" || r.Estado == "Enviando") && r.Proxima <= agora)
            .OrderBy(r => r.Limite).FirstOrDefaultAsync(ct);
        if (envio == null) return;
        if (envio.Estado == "Enviando") envio.Estado = "Revisar";
        else if (envio.Limite <= Agora + 60) envio.Estado = "Somente web";
        else if (config["WhatsApp:AccessToken"] is { Length: > 0 } token &&
            config["WhatsApp:PhoneId"] is { Length: > 0 } phone && phone.All(char.IsAsciiDigit) &&
            System.Text.RegularExpressions.Regex.IsMatch(config["WhatsApp:Version"] ?? "", @"^v\d+\.\d+$"))
        {
            envio.Estado = "Enviando";
            envio.Proxima = Agora + 120;
            envio.Tentativas++;
            await db.SaveChangesAsync(ct);
            envio.Estado = "Revisar";
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post,
                    $"https://graph.facebook.com/{config["WhatsApp:Version"]}/{phone}/messages");
                req.Headers.Authorization = new("Bearer", token);
                req.Content = JsonContent.Create(new { messaging_product = "whatsapp", to = envio.Para,
                    type = "text", text = new { body = envio.Texto } });
                using var result = await clients.CreateClient("canal").SendAsync(req, ct);
                if (result.IsSuccessStatusCode)
                {
                    var json = await result.Content.ReadFromJsonAsync<JsonElement>(ct);
                    envio.Provedor = json.GetProperty("messages")[0].GetProperty("id").GetString();
                    if (!string.IsNullOrEmpty(envio.Provedor)) envio.Estado = "Enviado";
                }
                else if (result.StatusCode == HttpStatusCode.TooManyRequests || (int)result.StatusCode >= 500)
                {
                    envio.Estado = envio.Tentativas >= 5 ? "Falha" : "Pendente";
                    envio.Proxima = Agora + (15L << envio.Tentativas);
                }
                else if (result.StatusCode != HttpStatusCode.RequestTimeout) envio.Estado = "Falha";
            }
            catch (Exception) when (!ct.IsCancellationRequested) { envio.Estado = "Revisar"; }
        }
        await db.SaveChangesAsync(ct);
    }
}
