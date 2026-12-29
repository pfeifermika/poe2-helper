using Poe2Helper.Affixes;

namespace Poe2Helper.Assistant;

// Kind: Keyword (Regeltext), Currency oder Omen. Names: alle, für die derselbe Text gilt.
internal sealed record GameText(string Kind, string[] Names, string Text);

// Bonded wirkt nur mit dem Ascendancy Notable „Wisdom of the Maji“
internal sealed record AugmentEffect(string Slot, string Text, string? Bonded);

internal sealed record Augment(string Name, string Type, int? Level, string? Limit, List<AugmentEffect> Effects);

// Nur für den Server von Claude, game.json schreibt tools/game_data.py
internal sealed record GameData(string Version, List<GameText> Texts, List<Augment> Augments, Dictionary<string, AffixPool> Flasks,
    Dictionary<string, BaseValues> Bases) : ICatalog
{
    public const string Path = "Assistant/game.json";
    public const string FileName = "game-data.json";

    public bool IsComplete => Texts is { Count: > 0 } && Augments is { Count: > 0 } && Flasks is { Count: > 0 } && Bases is { Count: > 0 };
}
