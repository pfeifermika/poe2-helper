using System.Text.RegularExpressions;

namespace Poe2Helper.ItemCheck;

internal enum ItemRarity { Other, Normal, Magic, Rare, Unique, Currency, Gem }

// Unidentifiziert und bei Stapeln gibt es nur einen Namen, dann ist BaseType derselbe ohne "Superior"
internal sealed partial record Item(ItemRarity Rarity, string Name, string BaseType, int Stack, bool Identified)
{
    private const string ClassPrefix = "Item Class: ";
    private const string RarityPrefix = "Rarity: ";
    private const string StackPrefix = "Stack Size: ";
    private const string CannotUsePrefix = "You cannot use this item";

    public static Item? Parse(string text)
    {
        if (!text.StartsWith(ClassPrefix, StringComparison.Ordinal))
            return null;

        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var identified = !lines.Any(line => line.StartsWith("Unidentified", StringComparison.Ordinal));
        var stackLine = lines.FirstOrDefault(line => line.StartsWith(StackPrefix, StringComparison.Ordinal));
        var rarity = lines.FirstOrDefault(line => line.StartsWith(RarityPrefix, StringComparison.Ordinal));
        var names = lines.Skip(1)
            .SkipWhile(line => IsSeparator(line)
                || line.StartsWith(RarityPrefix, StringComparison.Ordinal)
                || line.StartsWith(CannotUsePrefix, StringComparison.Ordinal))
            .TakeWhile(line => !IsSeparator(line))
            .ToList();
        var name = names.FirstOrDefault() ?? "";

        return new Item(
            Enum.TryParse<ItemRarity>(rarity?[RarityPrefix.Length..], out var known) ? known : ItemRarity.Other,
            name,
            names.ElementAtOrDefault(1) ?? QualityPrefix().Replace(name, ""),
            stackLine is null ? 1 : ParseStack(stackLine),
            identified);
    }

    private static bool IsSeparator(string line) => line.StartsWith("---", StringComparison.Ordinal);

    // "Stack Size: 2,448/40", das Tausenderzeichen hängt vom System ab
    private static int ParseStack(string line)
    {
        var digits = string.Concat(line.TakeWhile(c => c != '/').Where(char.IsAsciiDigit));
        return int.TryParse(digits, out var stack) && stack > 0 ? stack : 1;
    }

    [GeneratedRegex("^(Superior|Exceptional) ")]
    private static partial Regex QualityPrefix();
}
