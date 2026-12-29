using Poe2Helper.ItemCheck;

namespace Poe2Helper.Affixes;

// Ein Orb mit allem, was dazu gewählt ist
internal sealed record OrbChoice(
    CraftingOrb Orb, OrbStrength? Strength = null, OrbOmen? Omen = null, OrbOmen? Lord = null, SpecialMod? Essence = null, ItemAffix? Marked = null)
{
    public string[] Items { get; } = [.. new[] { Strength?.Item ?? Essence?.Source, Omen?.Item, Lord?.Item }.OfType<string>()];
}

internal static class OrbComparison
{
    // Alles, was auf dem Item geht, mit dem Ergebnis
    public static IEnumerable<(OrbChoice Choice, Outcome Outcome)> All(AffixItem item, bool isExtended = false)
    {
        foreach (var orb in CraftingOrbs.For(item, isExtended))
        foreach (var strength in orb.Strengths.Cast<OrbStrength?>().DefaultIfEmpty())
        foreach (var omen in orb.Omens.Cast<OrbOmen?>().Prepend(null))
        foreach (var lord in (orb.Lords ?? []).Cast<OrbOmen?>().Prepend(null))
        foreach (var essence in orb.Effect == OrbEffect.Essence ? CraftingOrbs.MaterialsFor(item, orb) : [null!])
        foreach (var marked in orb.NeedsMarked
            ? item.Affixes.Where(affix => CraftingOrbs.CanMark(orb, affix)) : [null!])
        {
            var choice = new OrbChoice(orb, strength, omen, lord, essence, marked);
            var outcome = AffixOdds.Calculate(item, choice);
            if (outcome.Problem is null)
                yield return (choice, outcome);
        }
    }

    // Gewünschte Mods, die kommen können, nur mit den Tiers, die gut genug sind. goals: Mod und schlechtestes Tier.
    public static List<ModOdds> HitsOf(OrbChoice choice, Outcome outcome, IReadOnlyDictionary<string, int> goals) =>
        (choice.Essence is { } essence ? [Certain(essence)] : outcome.Mods)
            .Select(mod => WantedPart(mod, goals)).OfType<ModOdds>()
            .GroupBy(mod => mod.Key)
            .Select(group => group.First() with
            {
                Chance = group.Any(mod => mod.Chance is null) ? null : group.Sum(mod => mod.Chance),
                Tiers = group.SelectMany(mod => mod.Tiers).ToList(),
            })
            .ToList();

    // Chance auf mindestens einen der Treffer. Low: siehe TierOdds. null heißt, sie ist nicht bekannt.
    public static (double? Chance, double? Low) ChanceOf(
        AffixItem item, OrbChoice choice, IReadOnlyList<ModOdds> hits, IReadOnlyDictionary<string, int> goals)
    {
        if (hits.Count == 0)
            return (0, 0);
        if (hits.Any(hit => hit.Chance is null))
            return (null, null);
        // Bei mehreren Mods auf einmal können zwei Treffer zusammen kommen
        return AffixOdds.DrawsOf(choice) is > 1 and var draws
            ? AffixOdds.ChanceOfAny(item, choice, IsHit(goals), draws)
            : (hits.Sum(hit => hit.Chance), hits.Sum(hit => hit.Low));
    }

    // Denselben Orb so oft, bis ein Treffer kommt oder kein Platz mehr frei ist. Uses: wie viele das im Schnitt sind.
    public static (double? Chance, double? Low, double? Uses) ChanceUntilFull(
        AffixItem item, OrbChoice choice, IReadOnlyList<ModOdds> hits, IReadOnlyDictionary<string, int> goals)
    {
        var kinds = AffixKind.All.Where(kind => choice.Omen?.Kind is not { } side || side == kind);
        var free = kinds.Sum(kind => item.SlotsFor(kind, item.IsMagic) - item.Affixes.Count(affix => affix.Kind == kind));
        if (item.IsNormal || choice.Orb.Effect != OrbEffect.Add || AffixOdds.DrawsOf(choice) > 1 || free is < 2 or > DrawSeries.MaxDraws
            || hits.Count == 0 || hits.Any(hit => hit.Chance is null))
            return (null, null, null);
        var results = Enumerable.Range(1, free).Select(draws => AffixOdds.ChanceOfAny(item, choice, IsHit(goals), draws)).ToList();
        return (results[^1].Chance, results[^1].Low, 1 + results.SkipLast(1).Sum(result => 1 - result.Chance));
    }

    private static Func<PoolMod, PoolTier, bool> IsHit(IReadOnlyDictionary<string, int> goals) =>
        (mod, tier) => goals.TryGetValue(mod.Key, out var worst) && tier.Tier <= worst;

    public static ModOdds? WantedPart(ModOdds mod, IReadOnlyDictionary<string, int> goals)
    {
        if (!goals.TryGetValue(mod.Key, out var worst))
            return null;
        var tiers = mod.Tiers.Where(tier => tier.IsPossible && tier.Tier.Tier <= worst).ToList();
        if (tiers.Count == 0)
            return null;
        return mod with { Tiers = tiers, Chance = tiers.Any(tier => tier.Chance is not null) ? tiers.Sum(tier => tier.Chance ?? 0) : null };
    }

    // Manche Liquid Emotions bringen einen von zwei Mods, wie oft welchen, ist nicht bekannt
    public static ModOdds Certain(SpecialMod essence)
    {
        double? chance = essence.IsOpenLiquid ? null : 1;
        return new(essence.Name, essence.Kind, chance, [new TierOdds(new PoolTier(essence.Tier ?? 1, essence.Level, null, essence.Text), true, chance)]);
    }

    // Chance auf ein weiteres Ziel mit demselben Orb, gemittelt über die Ziele, die zuerst gekommen sein können
    public static double? ChanceAfterHit(AffixItem item, OrbChoice choice, IReadOnlyList<ModOdds> hits, IReadOnlyDictionary<string, int> goals)
    {
        // Transmutation geht nur einmal
        if (item.IsNormal || AffixOdds.DrawsOf(choice) > 1 || choice.Orb.Effect != OrbEffect.Add || hits.Count == 0 || hits.Any(hit => hit.Chance is null))
            return null;
        double sum = 0;
        foreach (var hit in hits)
        {
            var (next, problem) = Change(item, null, [hit.Key]);
            if (problem is not null)
                return null;
            var outcome = AffixOdds.Calculate(next, choice);
            if (outcome.Problem is not null)
                continue;
            var again = HitsOf(choice, outcome, goals).Where(mod => mod.Key != hit.Key).ToList();
            if (again.Any(mod => mod.Chance is null))
                return null;
            sum += hit.Chance!.Value * again.Sum(mod => mod.Chance!.Value);
        }
        return sum > 0 ? sum / hits.Sum(hit => hit.Chance!.Value) : null;
    }

    // Das Item, wie es nach gedachten Schritten aussähe
    public static (AffixItem Item, string? Problem) Change(AffixItem item, string[]? removed, string[]? added, string[]? reforged = null)
    {
        var affixes = item.Affixes.ToList();
        var slots = item.ExtraSlots.ToDictionary();
        foreach (var name in removed ?? [])
        {
            if (affixes.FirstOrDefault(affix => Matches(affix.Kind, affix.Name, name)) is not { } gone)
                return (item, $"{name} ist nicht auf dem Item.");
            if (gone.IsFractured)
                return (item, $"{name} ist fractured und kann nicht weg.");
            affixes.Remove(gone);
            AddSlots(gone, -1);
        }

        foreach (var name in (added ?? []).Union(reforged ?? [], StringComparer.OrdinalIgnoreCase))
        {
            if (Find(item, name) is not { } affix)
                return (item, $"{name} gibt es auf dieser Basis mit diesem Item Level nicht. Namen aus mod_pool nehmen.");
            if (affixes.Any(other => other.Groups.Intersect(affix.Groups).Any()))
                return (item, $"{name} geht nicht zusammen mit einem vorhandenen Mod.");
            affixes.Add(reforged?.Contains(name, StringComparer.OrdinalIgnoreCase) == true ? affix with { IsFractured = true } : affix);
            AddSlots(affix, 1);
        }
        item = item with { ExtraSlots = slots };

        // Manche Mods bringen selbst einen Platz mit
        void AddSlots(ItemAffix affix, int sign)
        {
            foreach (var (kind, count) in AffixItem.SlotsIn(affix.Text.Split('\n')))
                slots[kind] = slots.GetValueOrDefault(kind) + sign * count;
        }

        bool Fits(bool isMagic) => AffixKind.All.All(kind => affixes.Count(affix => affix.Kind == kind) <= item.SlotsFor(kind, isMagic));
        var isMagic = item.IsMagic && Fits(true);
        var rarity = !isMagic ? ItemRarity.Rare : item.IsNormal && affixes.Count == 0 ? ItemRarity.Normal : ItemRarity.Magic;
        return Fits(isMagic) ? (item with { Affixes = affixes, Rarity = rarity }, null) : (item, "So viele Mods passen nicht auf das Item.");
    }

    public static bool Matches(string kind, string name, string wanted) =>
        name.Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase) || ModKey.Of(kind, name).Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase);

    private static ItemAffix? Find(AffixItem item, string name)
    {
        foreach (var mod in item.Pool.Mods.Where(mod => Matches(mod.Kind, mod.Name, name)))
        {
            if (mod.Tiers.Where(tier => tier.Level <= item.Level).MinBy(tier => tier.Tier) is { } tier)
                return new ItemAffix(mod.Kind, mod.Name, tier.Text, tier.Tier, tier.Level, mod.Groups, false);
        }
        return item.Pool.Specials.Concat(item.Pool.Liquids ?? []).FirstOrDefault(mod => mod.Level <= item.Level && Matches(mod.Kind, mod.Name, name)) is { } special
            ? new ItemAffix(special.Kind, special.Name, special.Text, special.Tier, special.Level, special.Groups,
                special.IsFractured, special.Source, special.Source == SpecialMod.BoneSource)
            : null;
    }
}
