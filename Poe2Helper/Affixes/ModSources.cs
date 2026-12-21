namespace Poe2Helper.Affixes;

// Item ist die Currency, die den Mod bringt
internal sealed record ModSource(ModOdds Mod, string Item);

// Alle Mods, die auf das Item kommen können, ohne sicher einen Mod zu verlieren, der bleiben soll
internal static class ModSources
{
    public static IReadOnlyList<ModSource> For(AffixItem item, Func<ItemAffix, bool> isUnwanted)
    {
        var orbs = CraftingOrbs.For(item);
        var unwanted = item.Affixes.Where(isUnwanted).ToList();
        var rows = new List<ModSource>();
        // Was drauf ist und bleiben soll, muss nicht nochmal kommen
        var seen = item.Affixes.Where(affix => !isUnwanted(affix)).Select(affix => affix.Key).ToHashSet();

        void Take(CraftingOrb orb, IEnumerable<ModOdds> mods) =>
            rows.AddRange(mods.Where(mod => seen.Add(mod.Key)).Select(mod => new ModSource(mod, orb.Strengths[0].Item)));
        IEnumerable<CraftingOrb> With(params OrbEffect[] effects) => orbs.Where(orb => effects.Contains(orb.Effect));
        Outcome Try(CraftingOrb orb, SpecialMod? essence = null, ItemAffix? marked = null) =>
            AffixOdds.Calculate(item, orb, 0, null, essence, null, marked);

        foreach (var orb in With(OrbEffect.Add, OrbEffect.Upgrade))
            Take(orb, Try(orb).Mods);
        foreach (var orb in With(OrbEffect.Reforge, OrbEffect.Bloodmark))
        foreach (var affix in unwanted.Where(affix => CraftingOrbs.CanMark(orb, affix)))
            Take(orb, Try(orb, null, affix).Mods);
        foreach (var orb in With(OrbEffect.Swap))
            Take(orb, Try(orb).Mods.Where(mod => unwanted.Any(affix => affix.Kind == mod.Kind)));
        foreach (var orb in With(OrbEffect.Desecrate))
            Take(orb, Try(orb).Mods);

        foreach (var orb in With(OrbEffect.Essence))
        foreach (var essence in CraftingOrbs.EssencesFor(item))
        {
            var outcome = Try(orb, essence);
            if (outcome.Problem is not null || !item.IsMagic && !outcome.Losses.Keys.Any(isUnwanted))
                continue;
            var tier = new PoolTier(essence.Tier ?? 1, essence.Level, null, essence.Text);
            rows.Add(new ModSource(new ModOdds(essence.Name, essence.Kind, 1, [new TierOdds(tier, true, 1)]), essence.Source));
        }
        return rows;
    }
}
