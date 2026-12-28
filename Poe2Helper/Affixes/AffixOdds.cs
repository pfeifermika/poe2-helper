namespace Poe2Helper.Affixes;

// Ohne Chance ist sie unbekannt
internal sealed record TierOdds(PoolTier Tier, bool IsPossible, double? Chance);

internal sealed record ModOdds(string Name, string Kind, double? Chance, IReadOnlyList<TierOdds> Tiers, string? Lord = null)
{
    public string Key => ModKey.Of(Kind, Name);
}

// Losses: wie wahrscheinlich welcher Mod weggeht
internal sealed record Outcome(string? Problem, IReadOnlyList<ModOdds> Mods, IReadOnlyDictionary<ItemAffix, double> Losses)
{
    public static Outcome Fail(string problem) => new(problem, [], new Dictionary<ItemAffix, double>());
}

// Rechnet aus, was ein Orb aus dem Item machen kann.
// Annahme: Die Seite wird nicht vorher gewählt, gezogen wird aus allen Mods der freien Plätze zusammen.
internal static class AffixOdds
{
    private const string NothingFits = "Dafür gibt es hier keinen passenden Mod.";

    private sealed record Draw(IReadOnlyList<(PoolMod Mod, IReadOnlyList<PoolTier> Tiers)> Mods)
    {
        public double Total { get; } = Mods.Sum(entry => entry.Tiers.Sum(tier => tier.Weight ?? 0));
    }

    public static Outcome Calculate(AffixItem item, OrbChoice choice)
    {
        if (item.Lock is { } reason)
            return Outcome.Fail(reason);
        var (orb, strength, omen, lord, essence, marked) = choice;
        var minLevel = strength?.MinLevel ?? 0;
        return orb.Effect switch
        {
            OrbEffect.Add or OrbEffect.Upgrade or OrbEffect.Desecrate => Add(item, orb.Effect, minLevel, omen?.Kind, lord?.Label),
            OrbEffect.Essence when essence is null => Outcome.Fail(NothingFits),
            OrbEffect.Essence when IsOn(item, essence) => Outcome.Fail("Der Mod ist schon drauf."),
            OrbEffect.Essence when item.IsMagic => FreeKinds(item, item.Affixes, false, essence.Kind).Count > 0
                ? Success([])
                : Outcome.Fail($"Alle {essence.Kind}-Plätze sind belegt."),
            OrbEffect.Reforge or OrbEffect.Bloodmark when marked is null => Outcome.Fail("Wähle oben den Mod, der weg soll."),
            OrbEffect.Reforge => Reforge(item, minLevel, marked!),
            OrbEffect.Bloodmark => Bloodmark(item, marked!),
            _ => Remove(item, orb.Effect, minLevel, omen, essence),
        };
    }

    private static Outcome Success(IReadOnlyList<ModOdds> mods) => new(null, mods, new Dictionary<ItemAffix, double>());

    private static Outcome Add(AffixItem item, OrbEffect effect, int minLevel, string? side, string? lord)
    {
        var isMagic = item.IsMagic && effect != OrbEffect.Upgrade;
        var free = FreeKinds(item, item.Affixes, isMagic, side);
        if (free.Count == 0)
            return Outcome.Fail(side is null ? "Alle Plätze sind belegt." : $"Alle {side}-Plätze sind belegt.");

        var draw = DrawFrom(item, item.Affixes, free, minLevel);
        var mods = Combine([(1, draw)]);
        if (effect == OrbEffect.Desecrate)
            mods = lord is null
                ? [.. BoneMods(item, free, minLevel), .. mods.Select(WithoutChance)]
                : BoneMods(item, free, minLevel).Where(mod => mod.Lord == lord).ToList();
        return mods.Count == 0 ? Outcome.Fail(NothingFits) : Success(mods);
    }

    private static Outcome Remove(AffixItem item, OrbEffect effect, int minLevel, OrbOmen? omen, SpecialMod? essence)
    {
        var removable = item.Affixes.Where(affix => !affix.IsFractured).ToList();
        if (omen is { Kind: null })
        {
            var lowest = removable.Min(affix => affix.Level);
            removable = removable.Where(affix => affix.Level == lowest).ToList();
        }
        else if (omen is not null)
        {
            removable = removable.Where(affix => affix.Kind == omen.Kind).ToList();
        }
        // Ist die Seite der Essenz voll, muss dort Platz werden
        if (effect == OrbEffect.Essence && FreeKinds(item, item.Affixes, item.IsMagic, essence!.Kind).Count == 0)
        {
            removable = removable.Where(affix => affix.Kind == essence.Kind).ToList();
            if (removable.Count == 0)
                return Outcome.Fail($"Alle {essence.Kind}-Plätze sind belegt.");
        }
        if (removable.Count == 0)
            return Outcome.Fail("Hier kann kein Mod weg.");

        var draws = new List<(ItemAffix Lost, Draw Draw)>();
        if (effect == OrbEffect.Swap)
        {
            foreach (var affix in removable)
            {
                var rest = item.Affixes.Where(other => !ReferenceEquals(other, affix)).ToList();
                var draw = DrawFrom(item, rest, FreeKinds(item, rest, item.IsMagic, null), minLevel);
                if (draw.Mods.Count > 0)
                    draws.Add((affix, draw));
            }
            if (draws.Count == 0)
                return Outcome.Fail(NothingFits);
            removable = draws.Select(entry => entry.Lost).ToList();
        }

        var chance = 1.0 / removable.Count;
        // Zwei verborgene Mods sehen gleich aus
        var losses = new Dictionary<ItemAffix, double>(ReferenceEqualityComparer.Instance);
        foreach (var affix in removable)
            losses[affix] = chance;
        return new Outcome(null, Combine(draws.Select(entry => (chance, entry.Draw)).ToList()), losses);
    }

    // Am Reforging Bench wird aus dem markierten Mod ein neuer auf derselben Seite
    private static Outcome Reforge(AffixItem item, int minLevel, ItemAffix marked)
    {
        var rest = item.Affixes.Where(affix => !ReferenceEquals(affix, marked)).ToList();
        var mods = Combine([(1, DrawFrom(item, rest, [marked.Kind], minLevel))]);
        return mods.Count == 0 ? Outcome.Fail(NothingFits) : Replacing(marked, mods);
    }

    // Laut Guides sind alle Mods des Bloodvial gleich wahrscheinlich, Gewichte sind nicht bekannt
    private static Outcome Bloodmark(AffixItem item, ItemAffix marked)
    {
        var taken = item.Affixes.Where(affix => !ReferenceEquals(affix, marked)).SelectMany(affix => affix.Groups).ToHashSet();
        var blood = item.Pool.Specials
            .Where(mod => mod.Source == SpecialMod.BloodSource && mod.Level <= item.Level && !mod.Groups.Any(taken.Contains))
            .ToList();
        if (blood.Count == 0)
            return Outcome.Fail(NothingFits);
        var chance = 1.0 / blood.Count;
        return Replacing(marked, blood.OrderBy(mod => mod.Name, StringComparer.Ordinal)
            .Select(mod => new ModOdds(mod.Name, mod.Kind, chance, [new TierOdds(new PoolTier(1, mod.Level, null, mod.Text), true, chance)]))
            .ToList());
    }

    private static Outcome Replacing(ItemAffix marked, IReadOnlyList<ModOdds> mods) =>
        new(null, mods, new Dictionary<ItemAffix, double>(ReferenceEqualityComparer.Instance) { [marked] = 1 });

    private static bool IsOn(AffixItem item, SpecialMod mod)
    {
        var taken = item.Affixes.SelectMany(affix => affix.Groups).ToHashSet();
        return mod.IsChoice ? mod.Groups.All(taken.Contains) : mod.Groups.Any(taken.Contains);
    }

    private static List<string> FreeKinds(AffixItem item, IReadOnlyList<ItemAffix> affixes, bool isMagic, string? side) => AffixKind.All
        .Where(kind => side is null || side == kind)
        .Where(kind => affixes.Count(affix => affix.Kind == kind) < item.SlotsFor(kind, isMagic))
        .ToList();

    private static Draw DrawFrom(AffixItem item, IReadOnlyList<ItemAffix> affixes, List<string> kinds, int minLevel)
    {
        var taken = affixes.SelectMany(affix => affix.Groups).ToHashSet();
        return new Draw(item.Pool.Mods
            .Where(mod => kinds.Contains(mod.Kind) && !mod.Groups.Any(taken.Contains))
            .Select(mod => (mod, (IReadOnlyList<PoolTier>)mod.Tiers.Where(tier => tier.Level <= item.Level && tier.Level >= minLevel).ToList()))
            .Where(entry => entry.Item2.Count > 0)
            .ToList());
    }

    private static List<ModOdds> Combine(IReadOnlyList<(double Chance, Draw Draw)> draws)
    {
        var possible = new Dictionary<PoolMod, HashSet<PoolTier>>(ReferenceEqualityComparer.Instance);
        var chances = new Dictionary<PoolTier, double>(ReferenceEqualityComparer.Instance);
        foreach (var (chance, draw) in draws)
        {
            foreach (var (mod, tiers) in draw.Mods)
            {
                if (!possible.TryGetValue(mod, out var all))
                    possible[mod] = all = new HashSet<PoolTier>(ReferenceEqualityComparer.Instance);
                all.UnionWith(tiers);
                foreach (var tier in tiers)
                {
                    if (tier.Weight is { } weight)
                        chances[tier] = chances.GetValueOrDefault(tier) + chance * weight / draw.Total;
                }
            }
        }

        return possible.Select(entry =>
        {
            var tiers = entry.Key.Tiers
                .Select(tier => new TierOdds(tier, entry.Value.Contains(tier), chances.TryGetValue(tier, out var chance) ? chance : null))
                .ToList();
            double? total = tiers.Any(tier => tier.Chance is not null) ? tiers.Sum(tier => tier.Chance ?? 0) : null;
            return new ModOdds(entry.Key.Name, entry.Key.Kind, total, tiers);
        }).OrderByDescending(mod => mod.Chance ?? -1).ThenBy(mod => mod.Name, StringComparer.Ordinal).ToList();
    }

    // Beim Aufdecken kommen Desecrated und normale Mods, wie oft welche, ist nicht bekannt
    private static IEnumerable<ModOdds> BoneMods(AffixItem item, List<string> kinds, int minLevel)
    {
        var taken = item.Affixes.SelectMany(affix => affix.Groups).ToHashSet();
        return item.Pool.Specials
            .Where(mod => mod.Source == SpecialMod.BoneSource && kinds.Contains(mod.Kind) && !mod.Groups.Any(taken.Contains))
            .Where(mod => mod.Level <= item.Level && mod.Level >= minLevel)
            .OrderBy(mod => mod.Name, StringComparer.Ordinal)
            .Select(mod => new ModOdds(mod.Name, mod.Kind, null, [new TierOdds(new PoolTier(1, mod.Level, null, mod.Text), true, null)], mod.Lord));
    }

    private static ModOdds WithoutChance(ModOdds mod) =>
        mod with { Chance = null, Tiers = mod.Tiers.Select(tier => tier with { Chance = null }).ToList() };
}
