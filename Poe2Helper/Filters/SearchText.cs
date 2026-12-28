namespace Poe2Helper.Filters;

// Baut den Text für die Suche im Spiel. Sie prüft jede Zeile des Items, so wie Strg+C es kopiert.
// Jeder Block in Anführungszeichen muss passen, | heißt oder, ! am Anfang heißt nicht.
internal static class SearchText
{
    // Seit Patch 0.5.0
    public const int Limit = 250;

    private const int RoundTo = 10;
    // Kleinere Werte sind nach dem Runden nicht mehr brauchbar
    private const int SmallestRounded = 20;

    public static string Build(ItemFilter filter, FilterCatalog catalog)
    {
        var blocks = new List<string>();
        if (filter.Tier is { } tier)
            blocks.Add($@"er {NumberPattern.Between(tier, ItemFilter.MaxTier)}\)");
        if (filter.Types.Count > 0)
            blocks.Add($"{OneOf(filter.Types.Select(type => type.ToLowerInvariant()))} tab");
        if (filter.Rarities.Count > 0 && filter.Rarities.Count < ItemFilter.AllRarities.Count)
            blocks.Add($"rarity: {OneOf(filter.Rarities.Select(rarity => rarity[..1].ToLowerInvariant()))}");
        if (filter.Uses is { } uses)
            blocks.Add($"{NumberPattern.Between(uses, ItemFilter.MaxUses)} uses");
        foreach (var property in ItemProperty.All)
        {
            if (filter.Minimums.TryGetValue(property.Name, out var minimum) && Round(minimum, filter) is > 0 and var rounded)
                blocks.Add($"{property.Pattern}.*{NumberPattern.AtLeast(rounded)}%");
        }

        foreach (var group in filter.Groups)
        {
            var patterns = group.Mods
                .Select(choice => (Mod: catalog.Find(filter.Kind, choice.Id), choice.Min))
                .Where(choice => choice.Mod is not null)
                .Select(choice => group.Kind == GroupKind.None ? choice.Mod!.Pattern : PatternOf(choice.Mod!, choice.Min, filter))
                .ToList();
            if (patterns.Count == 0)
                continue;
            if (group.Kind == GroupKind.All)
                blocks.AddRange(patterns);
            else
                blocks.Add((group.Kind == GroupKind.None ? "!" : "") + string.Join('|', patterns));
        }
        return string.Join(' ', blocks.Select(block => $"\"{block}\""));
    }

    // Im Item steht der Wert vor seinem Bereich: 47(35-70)%
    private static string PatternOf(FilterMod mod, int? minimum, ItemFilter filter)
    {
        if (mod is not { Min: { } low, Max: { } high } || minimum is not { } wanted)
            return mod.Pattern;
        wanted = Math.Min(wanted, high);
        if (high >= SmallestRounded)
            wanted = Round(wanted, filter);
        if (wanted <= low)
            return mod.Pattern;
        var value = NumberPattern.Between(wanted, high) + @"\(";
        return mod.IsValueFirst ? $"{value}.*{mod.Pattern}" : $"{mod.Pattern}.*{value}";
    }

    private static int Round(int value, ItemFilter filter) => filter.IsRounded ? value / RoundTo * RoundTo : value;

    private static string OneOf(IEnumerable<string> values) => values.ToList() is [var only] ? only : $"({string.Join('|', values)})";
}
