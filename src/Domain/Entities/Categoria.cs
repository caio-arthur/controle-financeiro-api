#nullable enable
using Domain.Common.Primitives;

namespace Domain.Entities;

public enum Natureza { Renda = 1, Despesa = 2 }

public sealed class Categoria : EntidadeAuditavel
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid TitularId { get; private set; }
    public Natureza Natureza { get; private set; }
    public string Nome { get; private set; } = null!;
    public string NomeNormalizado { get; private set; } = null!;
    public string? Descricao { get; private set; }
    public bool Arquivada { get; private set; }
    public Meta? Meta { get; private set; }
    public long Versao { get; private set; } = 1;

    private Categoria() { }

    public Categoria(Guid titularId, Natureza natureza, string nome, string? descricao = null)
    {
        if (titularId == Guid.Empty || !Enum.IsDefined(natureza))
            throw new ArgumentException("Titular ou natureza inválidos.");

        TitularId = titularId;
        Natureza = natureza;
        DefinirNome(nome, descricao);
    }

    private void DefinirNome(string nome, string? descricao)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nome);
        Nome = nome.Trim();
        NomeNormalizado = Nome.ToUpperInvariant();
        Descricao = descricao?.Trim();
    }

    public void Renomear(string nome, string? descricao)
    {
        DefinirNome(nome, descricao);
        Versao++;
    }

    public void Arquivar()
    {
        if (Arquivada) return;
        Arquivada = true;
        Versao++;
    }

    public void DefinirMeta(long? centavos)
    {
        if (centavos < 0)
            throw new ArgumentOutOfRangeException(nameof(centavos));

        if (centavos is null)
            Meta = null;
        else if (Meta is null)
            Meta = new Meta(Id, centavos.Value);
        else
            Meta.Alterar(centavos.Value);

        Versao++;
    }
}

public sealed class Meta
{
    public Guid CategoriaId { get; private set; }
    public long MensalCentavos { get; private set; }
    public decimal AnualCentavos => MensalCentavos * 12m;

    internal Meta(Guid categoriaId, long mensalCentavos)
    {
        CategoriaId = categoriaId;
        Alterar(mensalCentavos);
    }

    internal void Alterar(long centavos)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(centavos);
        MensalCentavos = centavos;
    }
}
