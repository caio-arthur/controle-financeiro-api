#nullable enable
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace Infrastructure.Persistence;

[Index(nameof(Estado), nameof(Proxima))]
public class Inbox
{
    [Key] public string Id { get; set; } = "";
    public Guid Titular { get; set; }
    public string De { get; set; } = "";
    public string Texto { get; set; } = "";
    public long Envio { get; set; }
    [ConcurrencyCheck] public string Estado { get; set; } = "Recebido";
    [ConcurrencyCheck] public long Proxima { get; set; }
    public int Tentativas { get; set; }
    public string Codigo { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string? Proposta { get; set; }
    public string? Original { get; set; }
    public Guid? LancamentoId { get; set; }
}

[Index(nameof(Estado), nameof(Proxima))]
public class RespostaWa
{
    [Key] public string Id { get; set; } = "";
    public Guid Titular { get; set; }
    public string Para { get; set; } = "";
    public string Texto { get; set; } = "";
    public long Limite { get; set; }
    [ConcurrencyCheck] public string Estado { get; set; } = "Pendente";
    [ConcurrencyCheck] public long Proxima { get; set; }
    public int Tentativas { get; set; }
    public string? Provedor { get; set; }
}
