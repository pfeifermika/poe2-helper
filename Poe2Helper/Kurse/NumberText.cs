using System.Globalization;

namespace Poe2Helper.Kurse;

internal static class NumberText
{
    public const double Smallest = 0.01;

    public static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static string Amount(double value) => value.ToString("#,0.###", German);

    public static string Rate(double value)
    {
        if (value >= 1000)
        {
            var step = Math.Pow(10, Math.Floor(Math.Log10(value)) - 3);
            return (Math.Round(value / step) * step).ToString("#,0", German);
        }
        return value switch
        {
            >= 100 => value.ToString("0", German),
            >= 10 => value.ToString("0.#", German),
            >= 0.1 => value.ToString("0.##", German),
            >= Smallest => value.ToString("0.###", German),
            0 => "0",
            _ => "< 0,01",
        };
    }
}
