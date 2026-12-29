using System.Text.Json.Serialization;

namespace Poe2Helper.Affixes;

// Weight fehlt, wenn es niemand kennt
internal sealed record PoolTier(int Tier, int Level, double? Weight, string Text);

// Tags: welche Catalysts den Mod verstärken, nur auf Ringen, Amuletten und Juwelen
internal sealed record PoolMod(string Kind, string[] Groups, string Name, List<PoolTier> Tiers, string[]? Tags = null)
{
    [JsonIgnore]
    public string Key => ModKey.Of(Kind, Name);
}

// Mods, die kein Orb bringt. Source ist der Name der Essenz oder des Alloys, "Bone", "Blood" (Bloodvial) oder "Other".
// Lord: Amanamu, Kurgal oder Ulaman, wenn der Mod von einem Abyssal Lord kommt.
// IsChoice: Es kommt nur einer der genannten Mods, jeder hat seine eigene Gruppe.
// Vials: welche Bloodvials den Mod bringen, etwa "Rithva". Ältere Dateien nennen sie nicht.
internal sealed record SpecialMod(
    string Kind, string[] Groups, string Name, int Level, string Text, string Source, int? Tier, bool OnRare, bool IsChoice,
    string? Lord = null, string[]? Vials = null)
{
    public const string BoneSource = "Bone";
    public const string BloodSource = "Blood";
    public const string BreachSource = "Essence of the Breach";

    [JsonIgnore]
    public string Key => ModKey.Of(Kind, Name);

    // Alloys und Liquid Emotions wirken wie Perfect Essences
    public bool IsEssence => IsEssenceSource(Source);

    // Bringt einen von zwei Mods, wie oft welchen, ist nicht bekannt
    [JsonIgnore]
    public bool IsOpenLiquid => IsChoice && IsLiquid(Source);

    public static bool IsEssenceSource(string source) =>
        source.Contains("Essence", StringComparison.Ordinal) || source.EndsWith(" Alloy", StringComparison.Ordinal) || IsLiquid(source);

    private static bool IsLiquid(string source) => source.Contains("Liquid ", StringComparison.Ordinal);

    // Kommt gleich als Fractured Mod aufs Item
    [JsonIgnore]
    public bool IsFractured => Source is BloodSource or BreachSource || Source.EndsWith("Potent Liquid Contempt", StringComparison.Ordinal);

    public bool ComesFrom(string vial) => Vials is null || Vials.Contains(vial);
}

// Vaal: Texte der Implicits, die ein Vaal Orb bringen kann. Liquids: Mods aus Liquid Emotions, nur bei Juwelen.
internal sealed record AffixPool(
    string Class, List<PoolMod> Mods, List<SpecialMod> Specials, List<string>? Vaal = null, List<SpecialMod>? Liquids = null);

// pools.json schreibt tools/affix_pools.py
internal sealed record AffixCatalog(string Version, Dictionary<string, string> Bases, Dictionary<string, AffixPool> Pools) : ICatalog
{
    // Ohne Vaal ist es ein älterer Stand, dann ist die eingebaute Datei besser
    public bool IsComplete =>
        Bases is { Count: > 0 } && Pools is not null
        && Bases.Values.All(name => Pools.GetValueOrDefault(name) is { Mods.Count: > 0, Specials: not null, Vaal: not null });
}
