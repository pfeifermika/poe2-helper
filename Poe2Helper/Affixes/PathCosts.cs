namespace Poe2Helper.Affixes;

// Was ein Weg kostet, als Verteilung. Entries: Kosten je Versuch mit dem Anteil, der klappt, aufhört oder neu anfängt.
internal sealed class PathCosts(IReadOnlyList<(double Cost, double Success, double Stop, double Restart)> entries, double average)
{
    private const int Bins = 2_000;
    private const int MostRounds = 60;
    private const double Tiny = 1e-9;

    private readonly bool _hasRestart = entries.Any(entry => entry.Restart > 0);

    // So viel gibt man in diesem Anteil der Fälle höchstens aus
    public double Within(double share)
    {
        if (average <= 0)
            return 0;
        // Seltene teure Fälle ziehen den Durchschnitt weit nach oben, deshalb sucht sich das Raster seine Größe
        var limit = average;
        for (var round = 0; round < MostRounds; round++)
        {
            double sum = 0;
            var found = -1.0;
            foreach (var (cost, _, any) in SumUpTo(limit))
            {
                sum += any;
                if (sum < share - Tiny)
                    continue;
                found = cost;
                break;
            }
            if (found >= limit / 4 || found >= 0 && !_hasRestart)
                return found;
            limit = found < 0 ? limit * 2 : Math.Max(found * 2, limit / 100);
        }
        return limit;
    }

    public double ChanceFor(double budget) => SumUpTo(budget).Where(total => total.Cost <= budget * (1 + Tiny)).Sum(total => total.Success);

    // Mit Neuanfang kommen die Kosten aller Versuche zusammen. Dafür rechnet ein Raster, ein Wert zwischen zwei Stufen teilt sich auf beide auf.
    private IEnumerable<(double Cost, double Success, double Any)> SumUpTo(double limit)
    {
        if (!_hasRestart)
            return entries.OrderBy(entry => entry.Cost).Select(entry => (entry.Cost, entry.Success, entry.Success + entry.Stop));

        var unit = limit / (Bins - 1);
        var (success, any, again) = (new double[Bins], new double[Bins], new double[Bins]);
        foreach (var entry in entries.Where(entry => entry.Cost <= limit))
        {
            var bin = entry.Cost / unit;
            var lower = Math.Min((int)(bin + Tiny), Bins - 1);
            for (var i = lower; i <= lower + 1 && i < Bins; i++)
            {
                var part = i == lower ? Math.Min(1, 1 - (bin - lower)) : bin - lower;
                success[i] += part * entry.Success;
                any[i] += part * (entry.Success + entry.Stop);
                again[i] += part * entry.Restart;
            }
        }
        var steps = Enumerable.Range(1, Bins - 1).Where(i => again[i] > 0).ToArray();
        for (var i = 0; i < Bins; i++)
        {
            foreach (var step in steps)
            {
                if (step > i)
                    break;
                success[i] += again[step] * success[i - step];
                any[i] += again[step] * any[i - step];
            }
            success[i] /= 1 - again[0];
            any[i] /= 1 - again[0];
        }
        return Enumerable.Range(0, Bins).Select(i => (i * unit, success[i], any[i]));
    }
}
