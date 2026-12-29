using Poe2Helper.ItemCheck;

namespace Poe2Helper.Affixes;

// Finish: der Reforge für ein Mark, das schon auf dem Item ist
// Recreate: Alchemy, Fracture: Fracturing Orb, beide kennt nur der Server für Claude
internal enum OrbEffect { Add, Upgrade, Swap, Remove, Desecrate, Essence, Reforge, Bloodmark, Finish, Recreate, Fracture }

// MinLevel gilt auch für das Item
internal sealed record OrbStrength(string Label, string Item, int MinLevel = 0, int MaxItemLevel = int.MaxValue)
{
    public bool Fits(int itemLevel) => itemLevel >= MinLevel && itemLevel <= MaxItemLevel;
}

// Kind ist die Seite, auf die das Omen wirkt. Ohne Seite trifft es den Mod mit dem niedrigsten Level.
// IsDouble: zwei Mods auf einmal. OnlyDesecrated: nur Desecrated Mods gehen weg.
internal sealed record OrbOmen(string Label, string Item, string? Kind, bool IsDouble = false, bool OnlyDesecrated = false);

// Lords: Omen, die einen Mod dieses Abyssal Lords garantieren, Label ist der Name des Lords
internal sealed record CraftingOrb(
    string Label, OrbEffect Effect, IReadOnlyList<OrbStrength> Strengths, IReadOnlyList<OrbOmen> Omens,
    IReadOnlyList<OrbOmen>? Lords = null)
{
    public bool NeedsMarked => Effect is OrbEffect.Reforge or OrbEffect.Bloodmark or OrbEffect.Finish;
}

internal static class CraftingOrbs
{
    // Das Mark wird erst bei der nächsten Desecration zu einem Mod
    private const string AbyssGroup = "EssenceAbyss";

    private const int MaxForgemarkLevel = 64;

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

    private static readonly OrbOmen GreaterExaltation = new("Greater", "Omen of Greater Exaltation", null, IsDouble: true);
    private static readonly OrbOmen Light = new("Light", "Omen of Light", null, OnlyDesecrated: true);
    private static readonly CraftingOrb Alchemy = new("Alchemy", OrbEffect.Recreate, [new("", "Orb of Alchemy")], []);
    private static readonly CraftingOrb Fracturing = new("Fracturing", OrbEffect.Fracture, [new("", "Fracturing Orb")], []);
    // Crystallisation-Omen wirken laut Text nur auf Alloys, Perfect und Corrupted Essences
    private static readonly CraftingOrb EssenceOrb = new("Essence", OrbEffect.Essence, [], OmensOf("Crystallisation"));
    private static readonly CraftingOrb LiquidEmotion = new("Liquid Emotion", OrbEffect.Essence, [], []);

    public const int MinFracturable = 4;

    // Nur mit den Stärken, die das Item Level zulässt.
    // isExtended: auch, was nur der Server für Claude kennt, die Seite „Crafting“ zeigt es nicht.
    public static IReadOnlyList<CraftingOrb> For(AffixItem item, bool isExtended = false) =>
        (isExtended ? Extend(item, AllFor(item)) : AllFor(item)).Select(orb => orb with { Strengths = orb.Strengths.Where(strength => strength.Fits(item.Level)).ToList() }).ToList();

    private static List<CraftingOrb> Extend(AffixItem item, List<CraftingOrb> orbs)
    {
        if (item.IsMagic)
            return [.. orbs, Alchemy];
        var extended = orbs.Select(orb =>
            orb == Exalted ? orb with { Omens = [.. orb.Omens, GreaterExaltation] }
            : orb == Annulment && item.Affixes.Any(affix => affix.IsDesecrated) ? orb with { Omens = [.. orb.Omens, Light] }
            : orb).ToList();
        if (FracturableOf(item).Count > 0)
            extended.Add(Fracturing);
        if (item.Pool.Liquids is { Count: > 0 })
            extended.Add(LiquidEmotion);
        return extended;
    }

    // Alles, was auf dieser Basis irgendwann gehen kann, auch wenn das Item dafür erst Magic oder Rare werden muss
    public static IReadOnlyList<CraftingOrb> PossibleFor(AffixItem item)
    {
        var itemClass = item.Pool.Class;
        List<CraftingOrb> orbs =
        [
            Transmutation, Augmentation, Regal, Exalted with { Omens = [.. Exalted.Omens, GreaterExaltation] }, Chaos,
            Annulment with { Omens = [.. Annulment.Omens, Light] }, Alchemy, Fracturing, EssenceOrb, BoneFor(itemClass),
            new("Forgemark", OrbEffect.Reforge, ForgemarksFor(itemClass), []),
            new("Bloodvial", OrbEffect.Bloodmark, VialsFor(itemClass), []),
            new("Reforge", OrbEffect.Finish, [], []),
        ];
        if (item.Pool.Liquids is { Count: > 0 })
            orbs.Add(LiquidEmotion);
        return orbs.Select(orb => orb with { Strengths = orb.Strengths.Where(strength => strength.Fits(item.Level)).ToList() }).ToList();
    }

    // Für Essenzen entscheidet die Essenz selbst
    public static bool WorksOn(CraftingOrb orb, ItemRarity rarity) => orb.Label switch
    {
        "Transmutation" => rarity == ItemRarity.Normal,
        "Augmentation" or "Regal" => rarity == ItemRarity.Magic,
        "Alchemy" => rarity is ItemRarity.Normal or ItemRarity.Magic,
        "Annulment" => rarity is ItemRarity.Magic or ItemRarity.Rare,
        _ => rarity == ItemRarity.Rare,
    };

    public static bool IsExtra(CraftingOrb orb, OrbOmen? omen) =>
        orb.Label == Alchemy.Label || orb.Label == Fracturing.Label || orb.Label == LiquidEmotion.Label || IsExtraOmen(omen?.Label);

    // Ob ein Schritt von Claude auf der Seite „Crafting“ fehlt. Claude lässt Orb oder Omen manchmal weg oder schreibt den vollen Namen.
    public static bool IsExtraStep(string? orb, string? omen, string? essence, IEnumerable<string>? items)
    {
        string[] extras = [Alchemy.Label, Alchemy.Strengths[0].Item, Fracturing.Label, Fracturing.Strengths[0].Item, LiquidEmotion.Label, GreaterExaltation.Item, Light.Item];
        return IsExtraOmen(omen) || new[] { orb, omen, essence }.Concat(items ?? []).OfType<string>().Any(name =>
            extras.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase) || name.Contains("Liquid ", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsExtraOmen(string? label) => label?.Trim() is { } name
        && (name.Equals(GreaterExaltation.Label, StringComparison.OrdinalIgnoreCase) || name.Equals(Light.Label, StringComparison.OrdinalIgnoreCase));

    // Leer, wenn ein Fracturing Orb nicht geht. Ob ein offenes Mark mitzählt, ist nicht bekannt.
    public static IReadOnlyList<ItemAffix> FracturableOf(AffixItem item)
    {
        if (item.IsMagic || item.Affixes.Any(affix => affix.IsFractured || affix.IsMark))
            return [];
        var fracturable = item.Affixes.Where(affix => !affix.IsDesecrated).ToList();
        return fracturable.Count >= MinFracturable ? fracturable : [];
    }

    // Womit ein Orb aus der Gruppe der Essenzen wirkt
    public static IReadOnlyList<SpecialMod> MaterialsFor(AffixItem item, CraftingOrb orb) =>
        orb.Label == LiquidEmotion.Label ? item.Pool.Liquids ?? [] : EssencesFor(item);

    private static List<CraftingOrb> AllFor(AffixItem item)
    {
        if (item.IsNormal)
            return [Transmutation];
        List<CraftingOrb> orbs = item.IsMagic ? [Augmentation, Regal, Annulment] : [Exalted, Chaos, Annulment];
        // Nur ein Desecrated Mod pro Item
        if (!item.IsMagic && !item.Affixes.Any(affix => affix.IsDesecrated))
            orbs.Add(BoneFor(item.Pool.Class));
        if (EssencesFor(item).Count > 0)
            orbs.Add(new CraftingOrb("Essence", OrbEffect.Essence, [], item.IsMagic ? [] : OmensOf("Crystallisation")));
        // Der Bench macht aus allen Marks zugleich Fractured Mods, gerechnet wird eines nach dem anderen
        if (item.Affixes.Any(affix => affix.IsMark))
            orbs.Add(new CraftingOrb("Reforge", OrbEffect.Finish, [], []));
        // Der Reforging Bench nimmt nur Rares ohne Fractured Mod
        if (item.IsMagic || item.Affixes.Any(affix => affix.IsFractured))
            return orbs;
        if (item.Affixes.Any(CanReplace))
            orbs.Add(new CraftingOrb("Forgemark", OrbEffect.Reforge, ForgemarksFor(item.Pool.Class), []));
        if (BloodvialFor(item) is { } vial)
            orbs.Add(vial);
        return orbs;
    }

    // Welche Mods eine Seite markieren darf
    public static bool CanMark(CraftingOrb orb, ItemAffix affix) => orb.Effect switch
    {
        OrbEffect.Reforge => CanReplace(affix),
        OrbEffect.Bloodmark => affix.Kind == AffixKind.Suffix && CanReplace(affix),
        OrbEffect.Finish => affix.IsMark,
        _ => false,
    };

    // Desecrated Mods lassen sich nicht fracturen, laut Guides also auch nicht reforgen
    private static bool CanReplace(ItemAffix affix) => affix is { IsFractured: false, IsDesecrated: false, IsMark: false };

    // Womit ein Mark auf das Item kam
    public static OrbStrength MaterialOf(ItemAffix mark, string itemClass)
    {
        var options = mark.IsBloodmark ? VialsFor(itemClass) : ForgemarksFor(itemClass);
        return options.FirstOrDefault(option => mark.Name.StartsWith($"{option.Label} ", StringComparison.Ordinal)) ?? options[0];
    }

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
        return [new("Normal", normal, MaxItemLevel: MaxForgemarkLevel), new("Greater", greater, 35), new("Perfect", perfect, 50)];
    }

    // Nur ein Bloodmark pro Item, er ersetzt ein Suffix
    private static CraftingOrb? BloodvialFor(AffixItem item)
    {
        var blood = item.Pool.Specials.Where(mod => mod.Source == SpecialMod.BloodSource).ToList();
        if (blood.Count == 0 || item.Level < blood.Min(mod => mod.Level) || item.Affixes.Any(affix => affix.IsBlood || affix.IsBloodmark)
            || !item.Affixes.Any(affix => affix.Kind == AffixKind.Suffix && CanReplace(affix)))
            return null;
        return new CraftingOrb("Bloodvial", OrbEffect.Bloodmark, VialsFor(item.Pool.Class), []);
    }

    public static IReadOnlyList<OrbStrength> VialsFor(string itemClass)
    {
        string[] names = itemClass switch
        {
            "Amulet" => ["Rithva", "Sevira"],
            "Ring" => ["Rithva"],
            "Belt" => ["Sevira"],
            _ when IsArmour(itemClass) => ["Eldra"],
            _ => ["Komaki"],
        };
        return names.Select(name => new OrbStrength(name, $"Bloodvial of {name}")).ToList();
    }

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
        // Laut Text nur „Weapon or Jewellery“. Ob Gürtel und Köcher zählen, ist ungeklärt.
        if (bone is "Rib" or "Cranium")
            return new CraftingOrb(bone, OrbEffect.Desecrate, strengths, OmensOf("Necromancy"));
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
