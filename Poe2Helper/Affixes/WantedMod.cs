namespace Poe2Helper.Affixes;

// Ein Mod, der auf das fertige Item kommen kann, mit den Tiers, die das Item Level zulässt, der beste zuerst.
// Sources: Essenz, Knochen oder Bloodvial, die ihn bringen. IsRollable: normale Orbs bringen ihn auch.
internal sealed record WantedMod(
    string Kind, string Name, IReadOnlyList<string> Groups, IReadOnlyList<PoolTier> Tiers, IReadOnlyList<string> Sources,
    bool IsRollable, bool NeedsRare, bool IsChoice)
{
    // Für Mods ohne Auswahl beim Tier
    public const int AnyTier = int.MaxValue;
    private const int DefaultTiers = 3;

    public string Key => $"{Kind} {Name}";

    public int DefaultTier => IsRollable ? Tiers[Math.Min(DefaultTiers, Tiers.Count) - 1].Tier : AnyTier;

    // Zwei Mods einer Gruppe gehen nicht zusammen auf ein Item
    public bool Excludes(ItemAffix affix) => !IsChoice && affix.Groups.Any(group => Groups.Contains(group));

    public bool Excludes(WantedMod other) => other.Key != Key && !IsChoice && !other.IsChoice && other.Groups.Any(group => Groups.Contains(group));

    public bool IsMetBy(ItemAffix affix, int worstTier) => affix.Kind == Kind
        && (affix.Name == Name && (affix.Tier is not { } tier || tier <= worstTier)
            || IsChoice && affix.Groups.Any(group => Groups.Contains(group)));

    public static IReadOnlyList<WantedMod> AllFor(AffixItem item)
    {
        var bone = CraftingOrbs.BoneItemFor(item.Pool.Class);
        var vial = CraftingOrbs.VialItemFor(item.Pool.Class);
        var specials = CraftingOrbs.LaterEssencesFor(item).Select(mod => (Mod: mod, Item: mod.Source))
            .Concat(item.Pool.Specials
                .Where(mod => mod.Source is SpecialMod.BoneSource or SpecialMod.BloodSource && mod.Level <= item.Level)
                .Select(mod => (Mod: mod, Item: mod.Source == SpecialMod.BoneSource ? bone : vial)))
            .ToLookup(entry => $"{entry.Mod.Kind} {entry.Mod.Name}");

        var rollable = item.Pool.Mods
            .Select(mod => (Mod: mod, Tiers: mod.Tiers.Where(tier => tier.Level <= item.Level).OrderBy(tier => tier.Tier).ToList()))
            .Where(entry => entry.Tiers.Count > 0)
            .Select(entry => new WantedMod(entry.Mod.Kind, entry.Mod.Name, entry.Mod.Groups, entry.Tiers,
                specials[$"{entry.Mod.Kind} {entry.Mod.Name}"].Select(special => special.Item).Distinct().ToList(), true, false, false))
            .ToList();
        var known = rollable.Select(mod => mod.Key).ToHashSet();
        var others = specials.Where(group => !known.Contains(group.Key)).Select(group =>
        {
            var first = group.First().Mod;
            return new WantedMod(first.Kind, first.Name, first.Groups, [new PoolTier(1, first.Level, null, first.Text)],
                group.Select(special => special.Item).Distinct().ToList(), false,
                !group.Any(special => special.Mod.IsEssence && !special.Mod.OnRare), first.IsChoice);
        });
        return [.. rollable.OrderBy(mod => mod.Name, StringComparer.Ordinal), .. others.OrderBy(mod => mod.Name, StringComparer.Ordinal)];
    }
}
