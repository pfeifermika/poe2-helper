namespace Poe2Helper.Affixes;

// Mehrere Mods nacheinander aus demselben Pool, genau durchgerechnet statt ausprobiert.
// Jeder gezogene Mod sperrt seine Gruppen und belegt einen Platz. Der Aufwand wächst mit jedem Zug, mehr als vier dauern zu lange.
internal sealed class DrawSeries
{
    public const int MaxDraws = 4;

    // Was beim Abziehen übrig bleibt, wenn nichts mehr kommen kann
    private const double Nothing = 1e-6;

    private readonly double[] _weights;
    private readonly double[] _hits;
    private readonly int[] _kinds;
    private readonly int[][] _excluded;
    private readonly int[] _blocks;
    private readonly int[] _free;
    private readonly double[] _open = new double[AffixKind.All.Count];
    private readonly double[] _openHits = new double[AffixKind.All.Count];

    // free: freie Plätze je Art. unknownWeight: was für Tiers ohne bekanntes Gewicht zählt.
    public DrawSeries(
        IReadOnlyList<(PoolMod Mod, IReadOnlyList<PoolTier> Tiers)> mods, int[] free, Func<PoolMod, PoolTier, bool>? isHit, double unknownWeight)
    {
        _free = free;
        _blocks = new int[mods.Count];
        _kinds = mods.Select(entry => entry.Mod.Kind == AffixKind.Prefix ? 0 : 1).ToArray();
        _weights = mods.Select(entry => entry.Tiers.Sum(tier => tier.Weight ?? unknownWeight)).ToArray();
        _hits = mods.Select(entry => isHit is null ? 0
            : entry.Tiers.Where(tier => isHit(entry.Mod, tier)).Sum(tier => tier.Weight ?? unknownWeight)).ToArray();
        _excluded = mods.Select(entry => Enumerable.Range(0, mods.Count)
            .Where(other => mods[other].Mod == entry.Mod || mods[other].Mod.Groups.Intersect(entry.Mod.Groups).Any()).ToArray()).ToArray();
        for (var i = 0; i < mods.Count; i++)
        {
            _open[_kinds[i]] += _weights[i];
            _openHits[_kinds[i]] += _hits[i];
        }
    }

    // Chance auf mindestens einen Treffer
    public double ChanceOfHit(int draws)
    {
        var total = OpenOf(_open);
        if (total < Nothing)
            return 0;
        var chance = OpenOf(_openHits) / total;
        if (draws == 1)
            return chance;
        for (var i = 0; i < _weights.Length; i++)
        {
            if (!CanCome(i) || _weights[i] <= _hits[i])
                continue;
            var missed = (_weights[i] - _hits[i]) / total;
            chance += missed * After(i, () => ChanceOfHit(draws - 1));
        }
        return chance;
    }

    // Chance je Mod, dass er unter den gezogenen ist
    public double[] ChanceOfEach(int draws)
    {
        var chances = new double[_weights.Length];
        Collect(chances, 1, draws);
        return chances;
    }

    private void Collect(double[] chances, double path, int draws)
    {
        var total = OpenOf(_open);
        if (total < Nothing)
            return;
        for (var i = 0; i < _weights.Length; i++)
        {
            if (!CanCome(i))
                continue;
            var chance = path * _weights[i] / total;
            chances[i] += chance;
            if (draws > 1)
            {
                After(i, () =>
                {
                    Collect(chances, chance, draws - 1);
                    return 0;
                });
            }
        }
    }

    private bool CanCome(int index) => _blocks[index] == 0 && _weights[index] > 0 && _free[_kinds[index]] > 0;

    private double OpenOf(double[] sums) => (_free[0] > 0 ? sums[0] : 0) + (_free[1] > 0 ? sums[1] : 0);

    private double After(int index, Func<double> next)
    {
        var (prefixes, suffixes, prefixHits, suffixHits) = (_open[0], _open[1], _openHits[0], _openHits[1]);
        _free[_kinds[index]]--;
        foreach (var other in _excluded[index])
        {
            if (_blocks[other]++ > 0)
                continue;
            _open[_kinds[other]] -= _weights[other];
            _openHits[_kinds[other]] -= _hits[other];
        }
        var result = next();
        foreach (var other in _excluded[index])
            _blocks[other]--;
        _free[_kinds[index]]++;
        (_open[0], _open[1], _openHits[0], _openHits[1]) = (prefixes, suffixes, prefixHits, suffixHits);
        return result;
    }
}
