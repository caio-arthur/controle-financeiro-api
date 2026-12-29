#nullable enable
using Domain.Common.Primitives;
using Domain.Financeiro;

namespace Domain.Entities;

public enum OrigemLancamento { Web = 1, WhatsApp = 2 }

public sealed class Lancamento : EntidadeAuditavel
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid TitularId { get; private set; }
    public Guid CategoriaId { get; private set; }
    public Natureza Natureza { get; private set; }
    public DateOnly Data { get; private set; }
    public long ValorCentavos { get; private set; }
    public string? Contraparte { get; private set; }
    public string? Observacao { get; private set; }
    public OrigemLancamento Origem { get; private set; }
    public DateTimeOffset? CanceladoEm { get; private set; }
    public long Versao { get; private set; } = 1;

    private Lancamento() { }

    public Lancamento(Guid titularId, Natureza natureza, Categoria categoria, DateOnly data,
        long valorCentavos, OrigemLancamento origem, string? contraparte = null, string? observacao = null)
    {
        if (!Enum.IsDefined(origem))
            throw new ArgumentOutOfRangeException(nameof(origem));

        TitularId = titularId;
        Natureza = natureza;
        Origem = origem;
        Aplicar(categoria, data, valorCentavos, contraparte, observacao);
    }

    public void Editar(Categoria categoria, DateOnly data, long valorCentavos,
        string? contraparte, string? observacao)
    {
        ExigirAtivo();
        Aplicar(categoria, data, valorCentavos, contraparte, observacao);
        Versao++;
    }

    private void Aplicar(Categoria categoria, DateOnly data, long valorCentavos,
        string? contraparte, string? observacao)
    {
        ArgumentNullException.ThrowIfNull(categoria);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(valorCentavos);
        if (data < Periodo.InicioControle)
            throw new ArgumentOutOfRangeException(nameof(data), "O controle começa em 01/01/2027.");
        if (categoria.TitularId != TitularId || categoria.Natureza != Natureza)
            throw new ArgumentException("Categoria incompatível com o titular ou a natureza.");
        if (categoria.Arquivada && CategoriaId != categoria.Id)
            throw new InvalidOperationException("Categoria arquivada não aceita novos lançamentos.");

        CategoriaId = categoria.Id;
        Data = data;
        ValorCentavos = valorCentavos;
        Contraparte = contraparte?.Trim();
        Observacao = observacao?.Trim();
    }

    public void Cancelar(DateTimeOffset instante)
    {
        ExigirAtivo();
        CanceladoEm = instante.ToUniversalTime();
        Versao++;
    }

    private void ExigirAtivo()
    {
        if (CanceladoEm.HasValue)
            throw new InvalidOperationException("Lançamento já cancelado.");
    }
}
