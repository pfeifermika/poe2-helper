using System.Globalization;
using System.Text.RegularExpressions;
using Poe2Helper.ItemCheck;

namespace Poe2Helper.WellOfSouls;

// Range ist der mögliche Bereich des Werts, leer bei festen Werten
internal sealed record ModTier(string Label, string Range, bool IsBest);

// Ordnet einem gelesenen Mod-Text sein Tier zu
internal sealed partial class ModTiers(OnlineCatalog<ModCatalog> source)
{
    // So viele Buchstaben dürfen falsch gelesen sein, gemessen an der Länge des Textes
    private const int LettersPerError = 6;

    private sealed record ModText(string Letters, IReadOnlyList<(double Min, double Max)> Numbers);

    // null heißt, dass es diesen Mod mit diesem Wert auf dem Item nicht gibt
    public ModTier? Find(Item item, IReadOnlySet<string> kinds, string text)
    {
        if (FindPool(item) is not { } pool)
            return null;

        // Aus "19%" wird manchmal "190/0"
        var read = Parse(text.Replace("0/0", "%"));
        var closest = pool
            .Where(mod => kinds.Contains(mod.Kind))
            .Select(mod => (mod.Tier, Text: Parse(mod.Text)))
            .GroupBy(mod => TextDistance.Between(read.Letters, mod.Text.Letters))
            .MinBy(group => group.Key);
        if (closest is null || closest.Key > read.Letters.Length / LettersPerError)
            return null;

        var fitting = closest.Where(mod => Fits(read, mod.Text)).ToList();
        if (fitting.Count == 0)
            return null;

        var tiers = fitting.Select(mod => mod.Tier).OfType<int>().Distinct().Order().ToList();
        var range = DescribeRange(fitting.Where(mod => tiers.Count == 0 || mod.Tier is not null).Select(mod => mod.Text).ToList());
        var label = tiers.Count > 0 ? string.Join('/', tiers.Select(tier => $"T{tier}")) : range.Length > 0 ? "" : "Kein Tier";
        return new ModTier(label, range, tiers is [1]);
    }

    private List<CatalogMod>? FindPool(Item item)
    {
        var catalog = source.Catalog;
        if (catalog.Uniques.Contains(item.Name))
            return catalog.Pools[item.Name];

        // Vor der Basis kann noch etwas wie "Superior" stehen
        var name = catalog.Bases.Keys
            .Where(known => item.BaseType.EndsWith(known, StringComparison.Ordinal))
            .MaxBy(known => known.Length);
        return name is null ? null : catalog.Pools[catalog.Bases[name]];
    }

    private static bool Fits(ModText read, ModText mod) =>
        read.Numbers.Count == mod.Numbers.Count
        && read.Numbers.Zip(mod.Numbers).All(pair => pair.First.Min >= pair.Second.Min && pair.First.Max <= pair.Second.Max);

    // Bei mehreren möglichen Tiers vom kleinsten bis zum größten Wert
    private static string DescribeRange(IReadOnlyList<ModText> mods) => string.Join(" / ", Enumerable.Range(0, mods[0].Numbers.Count)
        .Select(i => (Min: mods.Min(mod => mod.Numbers[i].Min), Max: mods.Max(mod => mod.Numbers[i].Max)))
        .Where(number => number.Min < number.Max)
        .Select(number => $"{number.Min}–{number.Max}"));

    private static ModText Parse(string text)
    {
        // Aus "(1-2) additional" wird im Spiel bei 1 "an additional"
        text = OneMorePattern().Replace(text.Replace(" / ", " "), "1 additional");
        var numbers = NumberPattern().Matches(text).Select(match =>
        {
            var first = ParseNumber(match.Groups["first"].Value);
            var last = match.Groups["last"].Success ? ParseNumber(match.Groups["last"].Value) : first;
            return (Math.Min(first, last), Math.Max(first, last));
        }).ToList();
        var letters = NumberPattern().Replace(text, "").ToLowerInvariant().Where(char.IsAsciiLetter);
        return new ModText(string.Concat(letters), numbers);
    }

    // Das Spiel schreibt das Dezimalzeichen des Systems
    private static double ParseNumber(string text) => double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\ban additional\b", RegexOptions.IgnoreCase)]
    private static partial Regex OneMorePattern();

    // "27" im Spiel, "(25-27)" oder "(-25 - -15)" in den Daten. Das Vorzeichen fällt weg, es steht im Text nicht immer.
    [GeneratedRegex(@"\(-?(?<first>[0-9]+([.,][0-9]+)?) ?- ?-?(?<last>[0-9]+([.,][0-9]+)?)\)|(?<first>[0-9]+([.,][0-9]+)?)")]
    private static partial Regex NumberPattern();
}
