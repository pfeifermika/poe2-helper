namespace Poe2Helper.Affixes;

// Ohne Chance ist sie unbekannt.
// Low: die Chance, wenn jedes Tier ohne bekanntes Gewicht so oft käme wie ein durchschnittliches bekanntes.
internal sealed record TierOdds(PoolTier Tier, bool IsPossible, double? Chance)
{
    public double? Low { get; init; }
}

internal sealed record ModOdds(string Name, string Kind, double? Chance, IReadOnlyList<TierOdds> Tiers, string? Lord = null)
{
    public string Key => ModKey.Of(Kind, Name);

    public double? Low => Chance is null ? null : Tiers.Sum(tier => tier.Low ?? tier.Chance ?? 0);
}

// Losses: wie wahrscheinlich welcher Mod weggeht. null heißt, einer davon geht weg, welcher ist nicht bekannt.
internal sealed record Outcome(string? Problem, IReadOnlyList<ModOdds> Mods, IReadOnlyDictionary<ItemAffix, double?> Losses)
{
    public static Outcome Fail(string problem) => new(problem, [], new Dictionary<ItemAffix, double?>());

    // Chance, dass ein Mod weggeht, der bleiben soll
    public double? LossOf(Func<ItemAffix, bool> shouldStay)
    {
        var kept = Losses.Where(loss => shouldStay(loss.Key)).Select(loss => loss.Value).ToList();
        return kept.Contains(null) && kept.Count == Losses.Count ? 1 : kept.Contains(null) ? null : kept.Sum(loss => loss!.Value);
    }
}

// Rechnet aus, was ein Orb aus dem Item machen kann.
// Annahme: Die Seite wird nicht vorher gewählt, gezogen wird aus allen Mods der freien Plätze zusammen.
internal static class AffixOdds
{
    private const string NothingFits = "Dafür gibt es hier keinen passenden Mod.";
    private const int AlchemyMods = 4;

    private sealed record Draw(IReadOnlyList<(PoolMod Mod, IReadOnlyList<PoolTier> Tiers)> Mods)
    {
        public double Total { get; } = Mods.Sum(entry => entry.Tiers.Sum(tier => tier.Weight ?? 0));

        // Mit durchschnittlichem Gewicht für alle Tiers, deren Gewicht fehlt
        public double FullTotal => Total + Mods.Sum(entry => entry.Tiers.Count(tier => tier.Weight is null)) * Average;

        public double Average { get; } = Mods.SelectMany(entry => entry.Tiers).Average(tier => tier.Weight) ?? 0;
    }

    public static Outcome Calculate(AffixItem item, OrbChoice choice)
    {
        if (item.Lock is { } reason)
            return Outcome.Fail(reason);
        var (orb, strength, omen, lord, essence, marked) = choice;
        if (strength?.Fits(item.Level) == false)
            return Outcome.Fail("Dafür passt das Item Level nicht.");
        var minLevel = strength?.MinLevel ?? 0;
        return orb.Effect switch
        {
            OrbEffect.Add when omen is { IsDouble: true } => AddSeveral(item, item.Affixes, minLevel, DrawsOf(choice)),
            OrbEffect.Recreate => AddSeveral(item, [], minLevel, DrawsOf(choice)),
            OrbEffect.Fracture => CraftingOrbs.FracturableOf(item).Count > 0 ? Success([]) : Outcome.Fail("Dafür braucht es vier Mods, die fractured werden können."),
            OrbEffect.Add or OrbEffect.Upgrade => Add(item, orb.Effect, minLevel, omen?.Kind),
            OrbEffect.Desecrate => Desecrate(item, minLevel, omen?.Kind, lord?.Label),
            OrbEffect.Essence when essence is null => Outcome.Fail(NothingFits),
            OrbEffect.Essence when IsOn(item, essence) => Outcome.Fail("Der Mod ist schon drauf."),
            OrbEffect.Essence when essence.IsOpenLiquid => RemoveForOne(item, omen, item.Pool.Liquids!.Where(mod => mod.Source == essence.Source)),
            OrbEffect.Essence when item.IsMagic => FreeKinds(item, item.Affixes, false, essence.Kind).Count > 0
                ? Success([])
                : Outcome.Fail($"Alle {essence.Kind}-Plätze sind belegt."),
            OrbEffect.Reforge or OrbEffect.Bloodmark or OrbEffect.Finish when marked is null => Outcome.Fail("Wähle oben den Mod, der weg soll."),
            OrbEffect.Reforge => Reforge(item, minLevel, marked!),
            OrbEffect.Bloodmark => Bloodmark(item, marked!, strength!.Label),
            OrbEffect.Finish when marked!.IsBloodmark => Bloodmark(item, marked, null),
            OrbEffect.Finish => Reforge(item, CraftingOrbs.MaterialOf(marked!, item.Pool.Class).MinLevel, marked!),
            _ => Remove(item, orb.Effect, minLevel, omen, essence),
        };
    }

    private static Outcome Success(IReadOnlyList<ModOdds> mods) => new(null, mods, new Dictionary<ItemAffix, double?>());

    private static Outcome Add(AffixItem item, OrbEffect effect, int minLevel, string? side)
    {
        var isMagic = item.IsMagic && effect != OrbEffect.Upgrade;
        var free = FreeKinds(item, item.Affixes, isMagic, side);
        if (free.Count == 0)
            return Outcome.Fail(side is null ? "Alle Plätze sind belegt." : $"Alle {side}-Plätze sind belegt.");

        var mods = Combine([(1, DrawFrom(item, item.Affixes, free, minLevel))]);
        return mods.Count == 0 ? Outcome.Fail(NothingFits) : Success(mods);
    }

    // Wie viele Mods der Orb auf einmal bringt
    public static int DrawsOf(OrbChoice choice) =>
        choice.Orb.Effect == OrbEffect.Recreate ? AlchemyMods : choice.Omen is { IsDouble: true } ? 2 : 1;

    // affixes: was auf dem Item bleibt
    private static Outcome AddSeveral(AffixItem item, IReadOnlyList<ItemAffix> affixes, int minLevel, int count)
    {
        if (AffixKind.All.Sum(kind => FreeSlots(item, affixes, kind, false)) < count)
            return Outcome.Fail($"Dafür braucht es {count} freie Plätze.");
        var draw = DrawFrom(item, affixes, FreeKinds(item, affixes, false, null), minLevel);
        var known = SeriesOf(item, affixes, false, draw, null, false).ChanceOfEach(count);
        var full = SeriesOf(item, affixes, false, draw, null, true).ChanceOfEach(count);
        var mods = draw.Mods.Select((entry, index) =>
        {
            var weight = entry.Tiers.Sum(tier => tier.Weight ?? 0);
            var fullWeight = entry.Tiers.Sum(tier => tier.Weight ?? draw.Average);
            var tiers = entry.Mod.Tiers.Select(tier => entry.Tiers.Contains(tier) && tier.Weight is { } part
                ? new TierOdds(tier, true, known[index] * part / weight) { Low = full[index] * part / fullWeight }
                : new TierOdds(tier, entry.Tiers.Contains(tier), null)).ToList();
            return new ModOdds(entry.Mod.Name, entry.Mod.Kind, weight > 0 ? known[index] : null, tiers);
        }).OrderByDescending(mod => mod.Chance ?? -1).ThenBy(mod => mod.Name, StringComparer.Ordinal).ToList();
        return mods.Count == 0 ? Outcome.Fail(NothingFits) : new Outcome(null, mods, Lost(item.Affixes.Except(affixes), 1));
    }

    // Chance auf mindestens einen Treffer, wenn der Orb so oft hintereinander einen Mod hinzufügt.
    // Low zählt auch die Mods ohne bekanntes Gewicht mit, siehe TierOdds.
    public static (double Chance, double Low) ChanceOfAny(AffixItem item, OrbChoice choice, Func<PoolMod, PoolTier, bool> isHit, int draws)
    {
        IReadOnlyList<ItemAffix> affixes = choice.Orb.Effect == OrbEffect.Recreate ? [] : item.Affixes;
        var isMagic = item.IsMagic && choice.Orb.Effect == OrbEffect.Add;
        var side = choice.Omen?.Kind;
        var draw = DrawFrom(item, affixes, FreeKinds(item, affixes, isMagic, side), choice.Strength?.MinLevel ?? 0);
        return (SeriesOf(item, affixes, isMagic, draw, isHit, false).ChanceOfHit(draws), SeriesOf(item, affixes, isMagic, draw, isHit, true).ChanceOfHit(draws));
    }

    private static DrawSeries SeriesOf(
        AffixItem item, IReadOnlyList<ItemAffix> affixes, bool isMagic, Draw draw, Func<PoolMod, PoolTier, bool>? isHit, bool countsUnknown) =>
        new(draw.Mods, AffixKind.All.Select(kind => FreeSlots(item, affixes, kind, isMagic)).ToArray(), isHit, countsUnknown ? draw.Average : 0);

    private static int FreeSlots(AffixItem item, IReadOnlyList<ItemAffix> affixes, string kind, bool isMagic) =>
        item.SlotsFor(kind, isMagic) - affixes.Count(affix => affix.Kind == kind);

    // Auf einem vollen Item fällt ein zufälliger Mod weg. Von welcher Seite, sagt das Spiel nicht.
    private static Outcome Desecrate(AffixItem item, int minLevel, string? side, string? lord)
    {
        // Ein Mark of the Abyssal Lord wird immer ersetzt. Dass der neue Mod auf derselben Seite liegt, ist angenommen.
        var lordMark = item.Affixes.FirstOrDefault(affix => affix.IsLordMark);
        if (lordMark is not null && side is not null && side != lordMark.Kind)
            return Outcome.Fail(NothingFits);
        var free = lordMark is null ? FreeKinds(item, item.Affixes, false, side) : [lordMark.Kind];
        var removable = new List<ItemAffix>();
        if (free.Count == 0)
        {
            if (FreeKinds(item, item.Affixes, false, null).Count == 0)
                removable = item.Affixes.Where(affix => !affix.IsFractured && (side is null || affix.Kind == side)).ToList();
            if (removable.Count == 0)
                return Outcome.Fail(side is null ? "Alle Plätze sind belegt." : $"Alle {side}-Plätze sind belegt.");
        }

        List<(List<ItemAffix> Others, List<string> Kinds)> cases = removable.Count == 0
            ? [(lordMark is null ? [.. item.Affixes] : Without(item, lordMark), free)]
            : removable.Select(lost => (Without(item, lost), new List<string> { lost.Kind })).ToList();
        var mods = cases.SelectMany(entry => BoneMods(item, entry.Others, entry.Kinds)).Distinct()
            .Where(mod => lord is null || mod.Lord == lord).OrderBy(mod => mod.Name, StringComparer.Ordinal).Select(Unweighted).ToList();
        if (lord is null)
            mods.AddRange(Combine(cases.Select(entry => (1.0, DrawFrom(item, entry.Others, entry.Kinds, minLevel))).ToList()).Select(WithoutChance));
        return mods.Count == 0 ? Outcome.Fail(NothingFits) : new Outcome(null, mods, Lost(removable, null));
    }

    private static Outcome Remove(AffixItem item, OrbEffect effect, int minLevel, OrbOmen? omen, SpecialMod? essence)
    {
        var removable = item.Affixes.Where(affix => !affix.IsFractured).ToList();
        if (omen is { OnlyDesecrated: true })
        {
            removable = removable.Where(affix => affix.IsDesecrated).ToList();
        }
        else if (omen is { Kind: null })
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
                var rest = Without(item, affix);
                var draw = DrawFrom(item, rest, FreeKinds(item, rest, item.IsMagic, null), minLevel);
                if (draw.Mods.Count > 0)
                    draws.Add((affix, draw));
            }
            if (draws.Count == 0)
                return Outcome.Fail(NothingFits);
            removable = draws.Select(entry => entry.Lost).ToList();
        }

        var chance = 1.0 / removable.Count;
        // Nur ein Crafted Mod pro Item. Ob eine zweite Essenz den ersten ersetzt, ist nicht bekannt.
        var isOpen = effect == OrbEffect.Essence && item.Affixes.Any(affix => affix.IsCrafted);
        return new Outcome(null, Combine(draws.Select(entry => (chance, entry.Draw)).ToList()), Lost(removable, isOpen ? null : chance));
    }

    // Welcher Mod der Essenz kommt, ist offen. Was weggeht, ist nur bekannt, wenn es bei allen gleich ist.
    private static Outcome RemoveForOne(AffixItem item, OrbOmen? omen, IEnumerable<SpecialMod> mods)
    {
        var outcomes = mods.Select(mod => Remove(item, OrbEffect.Essence, 0, omen, mod)).ToList();
        var possible = outcomes.Where(outcome => outcome.Problem is null).ToList();
        if (possible.Count == 0)
            return outcomes[0];
        var losses = possible.SelectMany(outcome => outcome.Losses.Keys).Distinct<ItemAffix>(ReferenceEqualityComparer.Instance).ToList();
        return possible.All(outcome => losses.All(affix => outcome.Losses.TryGetValue(affix, out var chance) && chance == possible[0].Losses.GetValueOrDefault(affix)))
            ? possible[0] : new Outcome(null, [], Lost(losses, null));
    }

    // Zwei verborgene Mods sehen gleich aus
    private static Dictionary<ItemAffix, double?> Lost(IEnumerable<ItemAffix> affixes, double? chance)
    {
        var losses = new Dictionary<ItemAffix, double?>(ReferenceEqualityComparer.Instance);
        foreach (var affix in affixes)
            losses[affix] = chance;
        return losses;
    }

    private static List<ItemAffix> Without(AffixItem item, ItemAffix gone) => item.Affixes.Where(affix => !ReferenceEquals(affix, gone)).ToList();

    // Am Reforging Bench wird aus dem markierten Mod ein neuer auf derselben Seite
    private static Outcome Reforge(AffixItem item, int minLevel, ItemAffix marked)
    {
        var mods = Combine([(1, DrawFrom(item, Without(item, marked), [marked.Kind], minLevel))]);
        return mods.Count == 0 ? Outcome.Fail(NothingFits) : Replacing(marked, mods);
    }

    // Laut Guides sind alle Mods des Bloodvial gleich wahrscheinlich, Gewichte sind nicht bekannt.
    // Ohne vial steht das Bloodmark schon auf dem Item, bei Amuletten ist dann offen, welches es war.
    private static Outcome Bloodmark(AffixItem item, ItemAffix marked, string? vial)
    {
        var taken = Without(item, marked).SelectMany(affix => affix.Groups).ToHashSet();
        var blood = item.Pool.Specials
            .Where(mod => mod.Source == SpecialMod.BloodSource && mod.Level <= item.Level && !mod.Groups.Any(taken.Contains))
            .Where(mod => vial is null || mod.ComesFrom(vial))
            .ToList();
        if (blood.Count == 0)
            return Outcome.Fail(NothingFits);
        double? chance = vial is null && CraftingOrbs.VialsFor(item.Pool.Class).Count > 1 ? null : 1.0 / blood.Count;
        return Replacing(marked, blood.OrderBy(mod => mod.Name, StringComparer.Ordinal)
            .Select(mod => new ModOdds(mod.Name, mod.Kind, chance, [new TierOdds(new PoolTier(1, mod.Level, null, mod.Text), true, chance)]))
            .ToList());
    }

    private static Outcome Replacing(ItemAffix marked, IReadOnlyList<ModOdds> mods) =>
        new(null, mods, Lost(marked.IsMark ? [] : [marked], 1));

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
            .Select(mod => (mod, TiersOf(mod, item.Level, minLevel)))
            .Where(entry => entry.Item2.Count > 0)
            .ToList());
    }

    // Alle Mods der Basis mit den Tiers, die ein Orb mit diesem Mindestlevel bringen kann
    public static IReadOnlyList<(PoolMod Mod, IReadOnlyList<PoolTier> Tiers)> DrawableFor(AffixItem item, int minLevel) =>
        DrawFrom(item, [], [.. AffixKind.All], minLevel).Mods;

    // Ein Mindestlevel schließt keine Mod-Art ganz aus. Dass dann ihr höchstes Tier kommt, sagen nur Spieler.
    private static IReadOnlyList<PoolTier> TiersOf(PoolMod mod, int itemLevel, int minLevel)
    {
        var tiers = mod.Tiers.Where(tier => tier.Level <= itemLevel).ToList();
        var allowed = tiers.Where(tier => tier.Level >= minLevel).ToList();
        return allowed.Count > 0 || tiers.Count == 0 ? allowed : [tiers.MaxBy(tier => tier.Level)!];
    }

    private static List<ModOdds> Combine(IReadOnlyList<(double Chance, Draw Draw)> draws)
    {
        var possible = new Dictionary<PoolMod, HashSet<PoolTier>>(ReferenceEqualityComparer.Instance);
        var chances = new Dictionary<PoolTier, double>(ReferenceEqualityComparer.Instance);
        var lows = new Dictionary<PoolTier, double>(ReferenceEqualityComparer.Instance);
        foreach (var (chance, draw) in draws)
        {
            var fullTotal = draw.FullTotal;
            foreach (var (mod, tiers) in draw.Mods)
            {
                if (!possible.TryGetValue(mod, out var all))
                    possible[mod] = all = new HashSet<PoolTier>(ReferenceEqualityComparer.Instance);
                all.UnionWith(tiers);
                foreach (var tier in tiers)
                {
                    if (tier.Weight is not { } weight)
                        continue;
                    chances[tier] = chances.GetValueOrDefault(tier) + chance * weight / draw.Total;
                    lows[tier] = lows.GetValueOrDefault(tier) + chance * weight / fullTotal;
                }
            }
        }

        return possible.Select(entry =>
        {
            var tiers = entry.Key.Tiers
                .Select(tier => new TierOdds(tier, entry.Value.Contains(tier), chances.TryGetValue(tier, out var chance) ? chance : null)
                {
                    Low = lows.TryGetValue(tier, out var low) ? low : null,
                })
                .ToList();
            double? total = tiers.Any(tier => tier.Chance is not null) ? tiers.Sum(tier => tier.Chance ?? 0) : null;
            return new ModOdds(entry.Key.Name, entry.Key.Kind, total, tiers);
        }).OrderByDescending(mod => mod.Chance ?? -1).ThenBy(mod => mod.Name, StringComparer.Ordinal).ToList();
    }

    // Beim Aufdecken kommen Desecrated und normale Mods, wie oft welche, ist nicht bekannt
    private static IEnumerable<SpecialMod> BoneMods(AffixItem item, IReadOnlyList<ItemAffix> affixes, List<string> kinds)
    {
        var taken = affixes.SelectMany(affix => affix.Groups).ToHashSet();
        return item.Pool.Specials
            .Where(mod => mod.Source == SpecialMod.BoneSource && kinds.Contains(mod.Kind) && !mod.Groups.Any(taken.Contains))
            .Where(mod => mod.Level <= item.Level);
    }

    private static ModOdds Unweighted(SpecialMod mod) =>
        new(mod.Name, mod.Kind, null, [new TierOdds(new PoolTier(1, mod.Level, null, mod.Text), true, null)], mod.Lord);

    private static ModOdds WithoutChance(ModOdds mod) =>
        mod with { Chance = null, Tiers = mod.Tiers.Select(tier => tier with { Chance = null, Low = null }).ToList() };
}
