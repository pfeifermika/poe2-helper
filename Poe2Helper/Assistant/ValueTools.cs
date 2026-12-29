using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Server;
using Poe2Helper.Affixes;

namespace Poe2Helper.Assistant;

internal sealed class ValueInput
{
    public string? Name { get; set; }

    [Description("Mods taken off")]
    public string[]? Removed { get; set; }

    [Description("Mods put on, names as in mod_pool, best tier or e.g. Prefix Increased Physical Damage T2")]
    public string[]? Added { get; set; }

    [Description("All runes in the sockets, replaces the present ones")]
    public string[]? Runes { get; set; }

    [Description("Percent, normally at most 20")]
    public int? Quality { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Others { get; set; }
}

[McpServerToolType]
internal sealed class ValueTools(CraftingData data)
{
    private const int MostVariants = 8;
    private const int MostQuality = 50;
    private const string AugmentEffect = "increased effect of Socketed Augment Items";

    private readonly CraftingTools _crafting = new(data);

    [McpServerTool(Name = "item_values", ReadOnly = true)]
    [Description("""
        DPS of a weapon or armour, evasion and energy shield of an armour piece, now and with other mods, runes or quality.
        Only the item itself, no character stats, no crits. Two numbers: lowest and highest roll of the added mods. change: percent against now.
        notCounted: lines that do not change these numbers.
        """)]
    public string Values(
        [Description("What-ifs, each on its own against the item now")] List<ValueInput>? variants = null,
        [Description("Instead of the checked item: an empty item of this base, e.g. Obliterator Bow")] string? baseItem = null,
        [Description("For baseItem")] int itemLevel = CraftingTools.HighestModLevel)
    {
        if (variants is { Count: > MostVariants })
            return $"Höchstens {MostVariants} variants auf einmal.";
        var hasBase = !string.IsNullOrWhiteSpace(baseItem);
        var (item, _, missingItem) = _crafting.Load(baseItem, itemLevel, false);
        if (item is null)
            return missingItem;

        var known = data.Game.Bases.GetValueOrDefault(item.Base);
        var details = hasBase ? null : ItemDetails.Read(data.ItemText!);
        var shown = ItemValues.Read(details?.Properties ?? []);
        if (hasBase ? known is null || !data.Catalog.Bases.Keys.Contains(baseItem!.Trim(), StringComparer.OrdinalIgnoreCase) : !ItemValues.Fits(data.ItemText))
        {
            // Manche Namen tragen mehrere Basen mit verschiedenen Werten, die fehlen in den Daten
            if (hasBase && known is null && data.Catalog.Bases.Any(entry => data.Catalog.Pools[entry.Value].Class == item.Pool.Class && data.Game.Bases.ContainsKey(entry.Key)))
                return $"{item.Base} gibt es im Spiel mit verschiedenen Grundwerten, ohne das kopierte Item lässt es sich nicht rechnen.";
            return hasBase && known is not null ? $"Die Werte hängen von der Basis ab, z. B. {item.Base}. Bitte die genaue Basis nennen." : "Das Item hat weder Schaden noch Defences.";
        }

        var quality = ItemValues.QualityOf(details?.Properties ?? []);
        List<string> others = [.. details?.Implicits ?? [], .. details?.Enhancements ?? []];
        var now = LinesOf(item).Concat(others).Concat(details?.Runes ?? []).ToList();
        var solved = hasBase ? (known!, []) : ItemValues.Solve(shown, known, now, quality);
        var current = hasBase ? ItemValues.Calculate(known!, new Dictionary<string, (double, double)>(), [], 0, false).ToTable() : shown.ToTable();
        if (solved is not var (start, extra))
        {
            return CraftingTools.Write(new
            {
                now = current,
                note = "Die Werte stimmen, aber die App kommt mit den Mods nicht genau darauf. Was sich mit anderen Mods ändert, kann sie hier nicht rechnen.",
            });
        }

        var results = (variants ?? []).Select((variant, index) => Describe(variant, $"{index + 1}")).ToList();
        return CraftingTools.Write(new
        {
            item.Base,
            quality,
            now = current,
            variants = results.Count > 0 ? results : null,
        });

        object Describe(ValueInput? variant, string number)
        {
            var name = string.IsNullOrWhiteSpace(variant?.Name) ? number : variant.Name.Trim();
            object Fail(string problem) => new { name, problem };
            if (variant is null)
                return Fail("Leer.");
            if (variant.Others is { Count: > 0 } unknown)
                return Fail($"{string.Join(", ", unknown.Keys)} gibt es nicht. Möglich: name, removed, added, runes, quality.");
            if (variant.Quality is < 0 or > MostQuality)
                return Fail($"quality muss zwischen 0 und {MostQuality} liegen.");
            var (changed, problem) = CraftingTools.Assume(item, variant.Removed, variant.Added);
            if (problem is not null)
                return Fail(problem);
            var (runes, runeProblem) = variant.Runes is null ? (details?.Runes.ToList() ?? [], null) : ReadRunes(variant.Runes, item.Pool.Class, details?.Sockets);
            if (runeProblem is not null)
                return Fail(runeProblem);

            var added = changed.Affixes.Where(affix => !item.Affixes.Any(old => ReferenceEquals(old, affix))).SelectMany(TextOf).ToList();
            var lines = LinesOf(changed).Concat(others).Concat(runes).ToList();
            var (low, high) = (Table(false), Table(true));
            var ignored = ItemValues.Ignored(variant.Runes is null ? added : added.Concat(runes), start.IsWeapon).Distinct().ToList();
            return new
            {
                name,
                values = low.ToDictionary(value => value.Key, value => Range(value.Value, high.GetValueOrDefault(value.Key), 2)),
                change = low.Where(value => value.Key is ItemValues.Dps or "armour" or "evasion" or "energyShield" or "ward" && current.GetValueOrDefault(value.Key) > 0)
                    .ToDictionary(value => value.Key, value => Range(ChangeOf(value.Key, value.Value), ChangeOf(value.Key, high.GetValueOrDefault(value.Key)), 1)),
                notCounted = CraftingTools.Filled(ignored),
                note = variant.Runes is { Length: > 0 } && now.Concat(added).Any(line => line.Contains(AugmentEffect, StringComparison.OrdinalIgnoreCase))
                    ? "Das Item verstärkt Runen. Das ist bei diesen Runen nicht eingerechnet." : null,
            };

            Dictionary<string, double> Table(bool isHigh) => ItemValues.Calculate(start, extra, lines, variant.Quality ?? quality, isHigh).ToTable();
        }

        double ChangeOf(string key, double value) => (value / current[key] - 1) * 100;
    }

    private (List<string> Lines, string? Problem) ReadRunes(string[] names, string itemClass, int? sockets)
    {
        if (sockets is { } count && names.Length > count)
            return ([], count == 0 ? "Das Item hat keine Sockel." : $"Das Item hat nur {count} Sockel.");
        var lines = new List<string>();
        foreach (var name in names)
        {
            if (data.Game.Augments.FirstOrDefault(augment => augment.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } rune)
            {
                var similar = data.Game.Augments.Where(augment => augment.Name.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase)).Take(3).Select(augment => augment.Name).ToList();
                return ([], $"Rune {name} gibt es nicht.{(similar.Count > 0 ? $" Ähnlich: {string.Join(", ", similar)}" : "")}");
            }
            if (rune.Effects.Where(effect => effect.Text.Length > 0 && AugmentSlots.Fits(effect.Slot, itemClass)).ToList() is not { Count: > 0 } effects)
                return ([], $"{rune.Name} hat auf diesem Item keine Wirkung.");
            lines.AddRange(effects.SelectMany(effect => effect.Text.Split(" / ")));
        }
        return (lines, null);
    }

    private static IEnumerable<string> LinesOf(AffixItem item) => item.Affixes.SelectMany(TextOf);

    private static IEnumerable<string> TextOf(ItemAffix affix) => affix.Text.Split(["\n", " / "], StringSplitOptions.TrimEntries);

    private static object Range(double low, double high, int digits) =>
        Math.Round(low, digits) == Math.Round(high, digits) ? Math.Round(low, digits) : new[] { Math.Round(low, digits), Math.Round(high, digits) };
}
