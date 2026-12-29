using System.Text.RegularExpressions;

namespace Poe2Helper.Assistant;

// Tags: wie im Spiel, etwa "Caster, Speed". Boost: wie viel Quality den Mod verstärkt, etwa "20% Increased".
internal sealed record AffixDetails(string? Tags, string? Boost);

// Alles aus dem kopierten Text, was für den Rechner egal ist, für Claude aber nicht.
// Affixes stehen in der Reihenfolge des Textes. Other: Zeilen und Überschriften, die die App nicht kennt.
internal sealed partial record ItemDetails(
    IReadOnlyList<string> Properties, string? Requires, int Sockets, IReadOnlyList<string> Runes, IReadOnlyList<string> Enhancements,
    IReadOnlyList<string> Implicits, IReadOnlyList<string> Skills, IReadOnlyList<AffixDetails> Affixes, IReadOnlyList<string> Other)
{
    private const string Separator = "---";
    private const string RequiresPrefix = "Requires: ";
    private const string SocketsPrefix = "Sockets: ";
    private const string SkillPrefix = "Grants Skill: ";
    private const string RuneEnding = " (rune)";
    private const string EnchantEnding = " (enchant)";

    public static ItemDetails Read(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        List<string> properties = [], runes = [], enhancements = [], implicits = [], skills = [], other = [];
        List<AffixDetails> affixes = [];
        string? requires = null;
        var sockets = 0;
        List<string>? target = null;

        // Der erste Abschnitt ist der Name
        foreach (var line in lines.SkipWhile(line => !line.StartsWith(Separator, StringComparison.Ordinal)))
        {
            if (line.StartsWith(Separator, StringComparison.Ordinal))
            {
                target = null;
            }
            else if (HeaderPattern().Match(line) is { Success: true } header)
            {
                var kind = header.Groups["kind"].Value;
                var parts = header.Groups["rest"].Value.Split(" — ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                target = kind switch
                {
                    "Implicit Modifier" => implicits,
                    "Enhancement" => enhancements,
                    _ when AffixPattern().IsMatch(kind) => null,
                    _ => other,
                };
                if (target == other)
                    other.Add($"{{ {kind} }}");
                if (AffixPattern().Match(kind) is { Success: true } affix)
                {
                    affixes.Add(new AffixDetails(
                        parts.FirstOrDefault(part => !char.IsAsciiDigit(part[0])), parts.FirstOrDefault(part => char.IsAsciiDigit(part[0]))));
                    if (affix.Groups["origin"].Value.Trim() is { Length: > 0 } origin and not ("Fractured" or "Desecrated"))
                        other.Add($"{origin}: {header.Groups["name"].Value}");
                    // Den Text liest AffixItem
                    target = [];
                }
            }
            else if (target is not null)
            {
                if (!line.StartsWith('('))
                    target.Add(line);
            }
            else if (line.StartsWith(RequiresPrefix, StringComparison.Ordinal))
            {
                requires = line[RequiresPrefix.Length..];
            }
            else if (line.StartsWith(SocketsPrefix, StringComparison.Ordinal))
            {
                sockets = line[SocketsPrefix.Length..].Count(char.IsAsciiLetterUpper);
            }
            else if (line.StartsWith(SkillPrefix, StringComparison.Ordinal))
            {
                skills.Add(line[SkillPrefix.Length..]);
            }
            else if (line.EndsWith(RuneEnding, StringComparison.Ordinal))
            {
                runes.Add(line[..^RuneEnding.Length]);
            }
            else if (line.EndsWith(EnchantEnding, StringComparison.Ordinal))
            {
                enhancements.Add(line[..^EnchantEnding.Length]);
            }
            else if (!line.StartsWith("Item Level: ", StringComparison.Ordinal) && !line.StartsWith('(')
                && !line.StartsWith("Place into ", StringComparison.Ordinal))
            {
                (PropertyPattern().IsMatch(line) ? properties : other).Add(line);
            }
        }
        return new ItemDetails(properties, requires, sockets, runes, enhancements, implicits, skills, affixes, other);
    }

    [GeneratedRegex(@"^\{ (?<kind>[^""(—}]+?)(?: ""(?<name>[^""]*)"")?(?: \(Tier: \d+\))?(?<rest> — .*)? \}$")]
    private static partial Regex HeaderPattern();

    [GeneratedRegex("^(?<origin>.*?)(Prefix|Suffix) Modifier$")]
    private static partial Regex AffixPattern();

    [GeneratedRegex(@"^[A-Z][^:]*: ")]
    private static partial Regex PropertyPattern();
}
