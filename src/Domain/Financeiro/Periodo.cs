#nullable enable
namespace Domain.Financeiro;

public sealed record Periodo
{
    public static readonly DateOnly InicioControle = new(2027, 1, 1);
    public DateOnly Inicio { get; }
    public DateOnly Fim { get; }
    public int Meses => (Fim.Year - Inicio.Year) * 12 + Fim.Month - Inicio.Month + 1;

    public Periodo(DateOnly inicio, DateOnly fim)
    {
        if (inicio < InicioControle || fim < inicio)
            throw new ArgumentException("Período inválido. Informe datas ordenadas a partir de 01/01/2027.");
        Inicio = inicio;
        Fim = fim;
    }

    public bool Contem(DateOnly data) => data >= Inicio && data <= Fim;

    public static Periodo UltimosMeses(DateOnly referencia, int quantidade)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantidade);
        if (referencia < InicioControle) referencia = InicioControle;
        var mes = new DateOnly(referencia.Year, referencia.Month, 1);
        var fim = new DateOnly(mes.Year, mes.Month, DateTime.DaysInMonth(mes.Year, mes.Month));
        var disponiveis = new Periodo(InicioControle, fim).Meses;
        return new Periodo(mes.AddMonths(1 - Math.Min(quantidade, disponiveis)), fim);
    }

    public static Periodo Historico(DateOnly referencia) =>
        new(InicioControle, UltimosMeses(referencia, 1).Fim);

    public static Periodo AcumuladoAno(DateOnly referencia) =>
        UltimosMeses(referencia, referencia.Month);

    public Periodo? ComparativoAnterior(int meses)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(meses);
        if (meses >= new Periodo(InicioControle, Inicio).Meses) return null;

        var inicio = Inicio.AddMonths(-meses);
        var fim = Fim.AddMonths(-meses);
        if (Fim.Day == DateTime.DaysInMonth(Fim.Year, Fim.Month))
            fim = new DateOnly(fim.Year, fim.Month, DateTime.DaysInMonth(fim.Year, fim.Month));
        return new Periodo(inicio, fim);
    }
}
