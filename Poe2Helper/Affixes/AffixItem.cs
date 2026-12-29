using System.Text.RegularExpressions;
using Poe2Helper.ItemCheck;

namespace Poe2Helper.Affixes;

internal static class AffixKind
{
    public const string Prefix = "Prefix";
    public const string Suffix = "Suffix";

    public static readonly IReadOnlyList<string> All = [Prefix, Suffix];
}

// Seite und Name eines Mods. So stehen gewünschte Mods, Kreuze und Favoriten in den gespeicherten Dateien.
internal static class ModKey
{
    public static string Of(string kind, string name) => $"{kind} {name}";

    public static string NameOf(string key) => key[(key.IndexOf(' ') + 1)..];
}

// Woran die App einen Mod auf dem Item wiedererkennt
internal sealed record AffixIdentity(string Kind, string Name, int? Tier);

// Level und Groups fehlen, wenn der Mod noch verborgen oder unbekannt ist
// IsMark: ein Forgemark oder Bloodmark, aus dem erst der Reforging Bench einen Mod macht
internal sealed record ItemAffix(
    string Kind, string Name, string Text, int? Tier, int? Level, IReadOnlyList<string> Groups, bool IsFractured,
    string? Source = null, bool IsDesecrated = false, bool IsMark = false)
{
    public const string Bloodmark = "Bloodmark";

    public AffixIdentity Identity => new(Kind, Name, Tier);

    public string Key => ModKey.Of(Kind, Name);

    public bool IsBlood => Source == SpecialMod.BloodSource;

    // Ein Fractured Mod kann nicht mehr weg, ein Mark wird beim Reforge ohnehin zu einem Mod
    public bool CanBeUnwanted => !IsFractured && !IsMark;

    public bool IsBloodmark => IsMark && Name == Bloodmark;

    // Im Spiel heißt die Zeile „Bears the Mark of the Abyssal Lord“
    public bool IsLordMark => Text.Contains("Mark of the Abyssal Lord", StringComparison.Ordinal);

    // Nur bei Mods, die allein aus einer Essenz oder einem Alloy kommen
    public bool IsCrafted => Source is not null && SpecialMod.IsEssenceSource(Source);
}

// Ein kopiertes Item mit seinen Affixen
internal sealed partial record AffixItem(
    string Name, string Base, ItemRarity Rarity, int Level, string? Lock, AffixPool Pool,
    IReadOnlyList<ItemAffix> Affixes, IReadOnlyDictionary<string, int> ExtraSlots)
{
    private const int JewelSlots = 2;
    private const int RareSlots = 3;

    // Einzelne Wörter wie "an additional" weichen vom Text in den Daten ab
    private const int MaxTextErrors = 3;
    private const int MinTolerantLength = 20;

    public bool IsNormal => Rarity == ItemRarity.Normal;

    // Ein normales zählt als Magic ohne Mods, denn dazu macht es der erste Orb
    public bool IsMagic => IsNormal || Rarity == ItemRarity.Magic;

    // Zu welchem Item ein Gespräch gehört
    public string TalkKey => $"{Name}|{Base}|{Level}";

    // Ob dieses Item nach einem Orb so aussehen kann. Ein Magic ändert dabei seinen Namen, was drauf bleibt behält aber seinen Wert.
    // Aus einem normalen Item wird ein Magic mit einem Mod.
    public bool CanBecome(AffixItem other) => Base == other.Base && Level == other.Level
        && (Name == other.Name || IsNormal && other is { IsMagic: true, Affixes.Count: 1 } || IsMagic && Affixes.Any(affix =>
            other.Affixes.Any(kept => kept.Identity == affix.Identity && kept.Text == affix.Text)));

    public int SlotsFor(string kind, bool isMagic)
    {
        var slots = isMagic ? 1 : Pool.Class == "Jewel" ? JewelSlots : RareSlots;
        return Math.Max(0, slots + ExtraSlots.GetValueOrDefault(kind));
    }

    public static AffixItem? Parse(string text, AffixCatalog catalog)
    {
        // Ein "Ruby Charm" sähe sonst aus wie ein magisches Juwel "Ruby"
        if (text.StartsWith("Item Class: Charms", StringComparison.Ordinal))
            return null;
        if (Item.Parse(text) is not { Rarity: ItemRarity.Rare or ItemRarity.Magic or ItemRarity.Normal, Identified: true } item
            || LevelPattern().Match(text) is not { Success: true } level)
            return null;

        var name = catalog.Bases.Keys.Where(known => ContainsName(item.BaseType, known)).MaxBy(known => known.Length);
        if (name is null)
            return null;

        var pool = catalog.Pools[catalog.Bases[name]];
        var lines = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var blocked = lines.Contains("Corrupted") ? "Korrumpiert. Normale Orbs gehen nicht mehr."
            : lines.Contains("Mirrored") ? "Gespiegelt. Orbs gehen nicht mehr."
            : null;
        return new AffixItem(
            item.Name, name, item.Rarity, int.Parse(level.Groups["level"].Value), blocked, pool, ReadAffixes(lines, pool), SlotsIn(lines));
    }

    // "+1 Prefix Modifier allowed", je Art zusammengezählt
    public static Dictionary<string, int> SlotsIn(IEnumerable<string> lines) => lines.SelectMany(line => SlotPattern().Matches(line))
        .GroupBy(match => match.Groups["kind"].Value)
        .ToDictionary(group => group.Key, group => group.Sum(match => int.Parse(match.Groups["count"].Value)));

    // Bei Magics steht die Basis mitten im Namen: "Serene Sapphire Ring of Bliss"
    private static bool ContainsName(string text, string name)
    {
        var start = text.IndexOf(name, StringComparison.Ordinal);
        var end = start + name.Length;
        return start >= 0 && (start == 0 || text[start - 1] == ' ') && (end == text.Length || text[end] == ' ');
    }

    private static List<ItemAffix> ReadAffixes(string[] lines, AffixPool pool)
    {
        var affixes = new List<ItemAffix>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (HeaderPattern().Match(lines[i]) is not { Success: true } header)
                continue;
            // Erklärungen des Spiels stehen in eigenen Zeilen in Klammern
            var text = lines.Skip(i + 1)
                .TakeWhile(line => !line.StartsWith('{') && !line.StartsWith("---", StringComparison.Ordinal))
                .Where(line => !line.StartsWith('('))
                .Select(line => line.Split(" — ")[0])
                .ToList();
            var kind = header.Groups["kind"].Value;
            int? tier = header.Groups["tier"].Success ? int.Parse(header.Groups["tier"].Value) : null;
            var isFractured = header.Groups["origin"].Value.Contains("Fractured", StringComparison.Ordinal);
            var isDesecrated = header.Groups["origin"].Value.Contains("Desecrated", StringComparison.Ordinal);
            affixes.Add(text switch
            {
                ["Desecrated Prefix" or "Desecrated Suffix"] => new ItemAffix(kind, "Verborgen", text[0], null, null, [], isFractured, IsDesecrated: true),
                [var mark] when MarkPattern().IsMatch(mark) => new ItemAffix(kind, mark, mark, null, null, [], false, IsMark: true),
                _ => Identify(pool, kind, tier, text, isFractured) with { IsDesecrated = isDesecrated },
            });
        }
        return affixes;
    }

    private sealed record KnownText(string Name, int? Tier, int Level, string[] Groups, string Letters, string? Source = null);

    private static ItemAffix Identify(AffixPool pool, string kind, int? tier, List<string> lines, bool isFractured)
    {
        var letters = LettersOf(lines);
        var known = pool.Mods.Where(mod => mod.Kind == kind)
            .SelectMany(mod => mod.Tiers.Select(t => new KnownText(mod.Name, t.Tier, t.Level, mod.Groups, LettersOf(t.Text.Split(" / ")))))
            .Concat(pool.Specials.Concat(pool.Liquids ?? []).Where(mod => mod.Kind == kind)
                .Select(mod => new KnownText(mod.Name, mod.Tier, mod.Level, mod.Groups, LettersOf(mod.Text.Split(" / ")), mod.Source)))
            .ToList();

        var matches = known.Where(entry => entry.Letters == letters).ToList();
        if (matches.Count == 0 && letters.Length >= MinTolerantLength)
        {
            matches = known.GroupBy(entry => TextDistance.Between(letters, entry.Letters))
                .Where(group => group.Key <= MaxTextErrors)
                .MinBy(group => group.Key)?.ToList() ?? [];
        }
        var match = matches.FirstOrDefault(entry => entry.Tier == tier) ?? matches.FirstOrDefault();
        var text = string.Join('\n', lines);
        return new ItemAffix(
            kind, match?.Name ?? RangePattern().Replace(string.Join(", ", lines), ""), text, tier, match?.Level, match?.Groups ?? [], isFractured,
            match?.Source);
    }

    // Die Reihenfolge der Zeilen weicht in den Daten teils vom Spiel ab
    private static string LettersOf(IEnumerable<string> lines) => string.Join('|', lines
        .Select(line => string.Concat(RangePattern().Replace(line, "").ToLowerInvariant().Where(char.IsAsciiLetter)))
        .Order(StringComparer.Ordinal));

    [GeneratedRegex(@"^Item Level: (?<level>\d+)", RegexOptions.Multiline)]
    private static partial Regex LevelPattern();

    [GeneratedRegex(@"(?<count>[+-]\d+) (?<kind>Prefix|Suffix) Modifiers? allowed")]
    private static partial Regex SlotPattern();

    [GeneratedRegex(@"^\{ (?<origin>.*?)(?<kind>Prefix|Suffix) Modifier(?: ""[^""]*"")?(?: \(Tier: (?<tier>\d+)\))?")]
    private static partial Regex HeaderPattern();

    // Wie ein Bloodmark im Text steht, ist angenommen
    [GeneratedRegex(@"^((Greater |Perfect )?Forgemark|Bloodmark)$")]
    private static partial Regex MarkPattern();

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex RangePattern();
}
