#nullable enable
using System.Text.Json.Serialization;
using Domain.Entities;
using Domain.Financeiro;

namespace Application.Financeiro;

public record NovaCategoria(Natureza Natureza, string Nome, string? Descricao);

public record AlterarCategoria(long Versao, string? Nome, bool? Arquivada)
{
    public string? Descricao
    {
        get;
        init { field = value; InformouDescricao = true; }
    }
    [JsonIgnore] public bool InformouDescricao { get; private set; }
}

public record DefinirMeta(long Versao, [property: JsonRequired] long? MensalCentavos);

public record NovoLancamento(Natureza Natureza, DateOnly Data, long ValorCentavos,
    Guid CategoriaId, string? Contraparte, string? Observacao);

public record AlterarLancamento(long Versao, DateOnly? Data, long? ValorCentavos, Guid? CategoriaId)
{
    public string? Contraparte
    {
        get;
        init { field = value; InformouContraparte = true; }
    }
    public string? Observacao
    {
        get;
        init { field = value; InformouObservacao = true; }
    }
    [JsonIgnore] public bool InformouContraparte { get; private set; }
    [JsonIgnore] public bool InformouObservacao { get; private set; }
}

public class FiltroLancamentos
{
    public DateOnly? Inicio { get; init; }
    public DateOnly? Fim { get; init; }
    public Natureza? Natureza { get; init; }
    public Guid? CategoriaId { get; init; }
    public string? Busca { get; init; }
    public int Pagina { get; init; } = 1;
    public int Tamanho { get; init; } = 50;
}

public record CategoriaDto(Guid Id, Natureza Natureza, string Nome, string? Descricao, bool Arquivada, long Versao)
{
    public static CategoriaDto De(Categoria c) => new(c.Id, c.Natureza, c.Nome, c.Descricao, c.Arquivada, c.Versao);
}

public record LancamentoDto(Guid Id, Guid CategoriaId, Natureza Natureza, DateOnly Data,
    long ValorCentavos, string? Contraparte, string? Observacao, OrigemLancamento Origem, long Versao)
{
    public static LancamentoDto De(Lancamento l) => new(l.Id, l.CategoriaId, l.Natureza, l.Data,
        l.ValorCentavos, l.Contraparte, l.Observacao, l.Origem, l.Versao);
}

public record Criacao(Guid TitularId, string Recurso, string Chave, string Assinatura, string Resposta);

public record PaginaLancamentos(int Total, int Pagina, int Tamanho, List<LancamentoDto> Itens);

public record MetaCategoria(Guid CategoriaId, string Nome, Natureza Natureza, bool Arquivada, long Versao,
    decimal TotalCentavos, decimal MediaMensalCentavos, long? MensalCentavos, decimal? AnualCentavos);

public record ResumoMetas(Periodo Periodo, List<MetaCategoria> Categorias, Orcamento Mensal, Orcamento Anual);
