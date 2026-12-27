namespace Poe2Helper.Affixes;

internal enum OrbEffect { Add, Upgrade, Swap, Remove, Desecrate, Essence, Reforge, Bloodmark }

internal sealed record OrbStrength(string Label, string Item, int MinLevel = 0);

// Kind ist die Seite, auf die das Omen wirkt. Ohne Seite trifft es den Mod mit dem niedrigsten Level.
internal sealed record OrbOmen(string Label, string Item, string? Kind);

// Lords: Omen, die einen Mod dieses Abyssal Lords garantieren, Label ist der Name des Lords
internal sealed record CraftingOrb(
    string Label, OrbEffect Effect, IReadOnlyList<OrbStrength> Strengths, IReadOnlyList<OrbOmen> Omens,
    IReadOnlyList<OrbOmen>? Lords = null);

internal static class CraftingOrbs
{
    // Das Mark wird erst bei der nächsten Desecration zu einem Mod
    private const string AbyssGroup = "EssenceAbyss";

    private static readonly CraftingOrb Annulment =
        new("Annulment", OrbEffect.Remove, [new("", "Orb of Annulment")], OmensOf("Annulment"));

    private static readonly CraftingOrb Transmutation = new("Transmutation", OrbEffect.Add,
    [
        new("Normal", "Orb of Transmutation"),
        new("Greater", "Greater Orb of Transmutation", 44),
        new("Perfect", "Perfect Orb of Transmutation", 70),
    ], []);

    private static readonly CraftingOrb Augmentation = new("Augmentation", OrbEffect.Add,
    [
        new("Normal", "Orb of Augmentation"),
        new("Greater", "Greater Orb of Augmentation", 44),
        new("Perfect", "Perfect Orb of Augmentation", 70),
    ], []);

    private static readonly CraftingOrb Regal = new("Regal", OrbEffect.Upgrade, StrengthsOf("Regal Orb"), []);

    private static readonly CraftingOrb Exalted = new("Exalted", OrbEffect.Add, StrengthsOf("Exalted Orb"), OmensOf("Exaltation"));

    private static readonly CraftingOrb Chaos = new("Chaos", OrbEffect.Swap, StrengthsOf("Chaos Orb"),
        [.. OmensOf("Erasure"), new("Whittling", "Omen of Whittling", null)]);

    public static IReadOnlyList<CraftingOrb> For(AffixItem item)
    {
        if (item.IsNormal)
            return [Transmutation];
        List<CraftingOrb> orbs = item.IsMagic ? [Augmentation, Regal, Annulment] : [Exalted, Chaos, Annulment, BoneFor(item.Pool.Class)];
        if (EssencesFor(item).Count > 0)
            orbs.Add(new CraftingOrb("Essence", OrbEffect.Essence, [], item.IsMagic ? [] : OmensOf("Crystallisation")));
        // Der Reforging Bench nimmt nur Rares ohne Fractured Mod
        if (item.IsMagic || item.Affixes.Count == 0 || item.Affixes.Any(affix => affix.IsFractured))
            return orbs;
        orbs.Add(new CraftingOrb("Forgemark", OrbEffect.Reforge, ForgemarksFor(item.Pool.Class), []));
        if (BloodvialFor(item) is { } vial)
            orbs.Add(vial);
        return orbs;
    }

    // Welche Mods eine Seite markieren darf
    public static bool CanMark(CraftingOrb orb, ItemAffix affix) => orb.Effect switch
    {
        OrbEffect.Reforge => !affix.IsFractured,
        OrbEffect.Bloodmark => affix.Kind == AffixKind.Suffix && !affix.IsFractured,
        _ => false,
    };

    private static bool IsArmour(string itemClass) => itemClass is
        "Body Armour" or "Helmet" or "Gloves" or "Boots" or "Focus" or "Buckler" or "CrestShield" or "Targe" or "TowerShield";

    private static List<OrbStrength> ForgemarksFor(string itemClass)
    {
        if (itemClass == "Jewel")
            return [new("", "Raw Bloodstone")];
        var (normal, greater, perfect) = itemClass switch
        {
            "Amulet" or "Ring" => ("Vermilion Gold", "Auric Gold", "Eternal Gold"),
            "Belt" => ("Scarlet Hide", "Incurable Hide", "Undying Hide"),
            _ when IsArmour(itemClass) => ("Scarlet Hide", "Incurable Hide", "Undying Hide"),
            _ => ("Crimson Iron", "Sanguine Iron", "Sovereign Iron"),
        };
        return [new("Normal", normal), new("Greater", greater, 35), new("Perfect", perfect, 50)];
    }

    // Nur ein Bloodmark pro Item, er ersetzt ein Suffix
    private static CraftingOrb? BloodvialFor(AffixItem item)
    {
        var blood = item.Pool.Specials.Where(mod => mod.Source == SpecialMod.BloodSource).ToList();
        if (blood.Count == 0 || item.Level < blood.Min(mod => mod.Level) || item.Affixes.Any(affix => affix.IsBlood)
            || !item.Affixes.Any(affix => affix.Kind == AffixKind.Suffix))
            return null;
        return new CraftingOrb("Bloodvial", OrbEffect.Bloodmark, [new("", VialItemFor(item.Pool.Class))], []);
    }

    public static string VialItemFor(string itemClass) => itemClass switch
    {
        "Amulet" or "Ring" => "Bloodvial of Rithva",
        "Belt" => "Bloodvial of Sevira",
        _ when IsArmour(itemClass) => "Bloodvial of Eldra",
        _ => "Bloodvial of Komaki",
    };

    // Auf Magics nur die Greater, die kleineren bringen denselben Mod schlechter
    public static IReadOnlyList<SpecialMod> EssencesFor(AffixItem item) => item.IsNormal ? []
        : LaterEssencesFor(item).Where(mod => mod.OnRare != item.IsMagic).ToList();

    // Auch die, die erst gehen, wenn das Item Magic oder Rare ist
    public static IEnumerable<SpecialMod> LaterEssencesFor(AffixItem item) => item.Pool.Specials
        .Where(mod => mod.IsEssence && (mod.OnRare
            ? !mod.Groups.Contains(AbyssGroup)
            : item.IsMagic && mod.Source.StartsWith("Greater ", StringComparison.Ordinal)));

    public static string BoneItemFor(string itemClass) => BoneFor(itemClass).Strengths[0].Item;

    private static CraftingOrb BoneFor(string itemClass)
    {
        var bone = itemClass switch
        {
            "Amulet" or "Ring" or "Belt" => "Collarbone",
            "Jewel" => "Cranium",
            "Body Armour" or "Helmet" or "Gloves" or "Boots" or "Focus" or "Buckler" or "CrestShield" or "Targe" or "TowerShield" => "Rib",
            _ => "Jawbone",
        };
        List<OrbStrength> strengths = [new("Preserved", $"Preserved {bone}")];
        if (bone != "Cranium")
            strengths.Add(new OrbStrength("Ancient", $"Ancient {bone}", 40));
        return new CraftingOrb(bone, OrbEffect.Desecrate, strengths, OmensOf("Necromancy"),
        [
            new("Amanamu", "Omen of the Liege", null),
            new("Kurgal", "Omen of the Blackblooded", null),
            new("Ulaman", "Omen of the Sovereign", null),
        ]);
    }

    private static OrbStrength[] StrengthsOf(string orb) =>
        [new("Normal", orb), new("Greater", $"Greater {orb}", 35), new("Perfect", $"Perfect {orb}", 50)];

    private static OrbOmen[] OmensOf(string name) =>
    [
        new(AffixKind.Prefix, $"Omen of Sinistral {name}", AffixKind.Prefix),
        new(AffixKind.Suffix, $"Omen of Dextral {name}", AffixKind.Suffix),
    ];
}
