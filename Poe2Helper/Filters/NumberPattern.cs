namespace Poe2Helper.Filters;

// Die Suche im Spiel kann nicht rechnen, Bereiche gehen nur über Ziffern.
internal static class NumberPattern
{
    // So viel steht höchstens in einer Zeile
    private const int Highest = 999;

    public static string AtLeast(int low) => Between(low, Highest);

    // 43 bis 60 wird zu (4[3-9]|5\d|60)
    public static string Between(int low, int high)
    {
        var parts = new List<string>();
        while (low <= high)
        {
            // Größter ganzer Block ab hier, also 1, 10 oder 100 Zahlen
            var size = 1;
            while (low >= size * 10 && low % (size * 10) == 0 && low + size * 10 - 1 <= high)
                size *= 10;
            var first = low / size % 10;
            var last = first;
            while (last < 9 && low + (last - first + 2) * size - 1 <= high)
                last++;

            var start = low / (size * 10);
            parts.Add((start > 0 ? start.ToString() : "") + Digits(first, last) + string.Concat(Enumerable.Repeat(@"\d", size.ToString().Length - 1)));
            low += (last - first + 1) * size;
        }
        return parts is [var only] ? only : $"({string.Join('|', parts)})";
    }

    private static string Digits(int first, int last) => (last - first) switch
    {
        0 => first.ToString(),
        9 => @"\d",
        1 => $"[{first}{last}]",
        _ => $"[{first}-{last}]",
    };
}
