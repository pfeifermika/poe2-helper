using System.Text.Json.Serialization;

namespace Poe2Helper.Filters;

[JsonConverter(typeof(JsonStringEnumConverter<GroupKind>))]
internal enum GroupKind { All, Any, None }

internal sealed class ModChoice
{
    public required string Id { get; init; }
    public int? Min { get; set; }
}

internal sealed class ModGroup
{
    public required GroupKind Kind { get; init; }
    public List<ModChoice> Mods { get; init; } = [];
}

// Eine Zeile oben auf der Waystone, etwa „Pack Size: +9%“
internal sealed record ItemProperty(string Name, string Pattern, int Start, int Step)
{
    public static readonly IReadOnlyList<ItemProperty> All =
    [
        new("Drop Chance", "p chance:", 90, 10),
        new("Item Rarity", "item rarity:", 40, 5),
        new("Pack Size", "pack size:", 20, 2),
        new("Monster Rarity", "monster rarity:", 20, 5),
        new("Effectiveness", "effectiveness:", 30, 5),
    ];
}

internal sealed class ItemFilter
{
    public const int MaxTier = 16;
    public const int MaxUses = 10;

    public static readonly IReadOnlyList<string> AllRarities = ["Normal", "Magic", "Rare"];
    public static readonly IReadOnlyList<string> AllTypes =
        ["Irradiated", "Ritual", "Delirium", "Breach", "Abyss", "Temple", "Overseer", "Expedition"];

    public required FilterKind Kind { get; init; }
    // Leer heißt, dass der Filter nach seinem Inhalt heißt
    public string Name { get; set; } = "";
    public int? Tier { get; set; }
    public int? Uses { get; set; }
    public List<string> Types { get; init; } = [];
    public List<string> Rarities { get; init; } = [];
    public Dictionary<string, int> Minimums { get; init; } = [];
    public List<ModGroup> Groups { get; init; } = [];
    // Kürzt den Ausdruck, wenn er zu lang ist
    public bool IsRounded { get; set; }

    [JsonIgnore]
    public bool IsUntouched => Name.Length == 0 && Tier is null && Uses == Create(Kind).Uses && Types.Count == 0 && Rarities.Count == 0
        && Minimums.Count == 0 && Groups.All(group => group.Mods.Count == 0);

    public static ItemFilter Create(FilterKind kind) => new()
    {
        Kind = kind,
        Uses = kind == FilterKind.Tablet ? MaxUses : null,
        Groups = [new() { Kind = GroupKind.All }, new() { Kind = GroupKind.Any }, new() { Kind = GroupKind.None }],
    };

    public ModGroup? FindGroup(string modId) => Groups.Find(group => group.Mods.Exists(choice => choice.Id == modId));

    // Von den leeren „Any of“-Gruppen bleibt höchstens eine
    public void RemoveEmptyGroups()
    {
        var hasAny = Groups.Exists(group => group.Kind == GroupKind.Any && group.Mods.Count > 0);
        foreach (var group in Groups.Where(group => group.Kind == GroupKind.Any && group.Mods.Count == 0).Skip(hasAny ? 0 : 1).ToList())
            Groups.Remove(group);
    }

    public string NameIn(FilterCatalog catalog)
    {
        if (Name.Length > 0)
            return Name;
        if (Types.Count > 0)
            return string.Join(", ", Types);
        var first = Groups.Where(group => group.Kind != GroupKind.None).SelectMany(group => group.Mods).FirstOrDefault();
        if (first is not null && catalog.Find(Kind, first.Id) is { } mod)
            return mod.Name;
        return Tier is { } tier ? $"Tier {tier}{(tier < MaxTier ? "+" : "")}" : "Neuer Filter";
    }

    // Beispiele, solange noch nie etwas gespeichert wurde
    public static List<ItemFilter> CreateExamples() =>
    [
        Example(FilterKind.Waystone, "T15 Farming", minimums: new() { ["Drop Chance"] = 90, ["Effectiveness"] = 15 },
            none: ["MapPlayerMaximumResists", "MapPlayerRecoveryRate"]),
        Example(FilterKind.Waystone, "Vaal Orb", minimums: new() { ["Drop Chance"] = 80 }, none: ["Corrupted"]),
        Example(FilterKind.Waystone, "Verkaufen",
            any: [new() { Id = "MapPlayerMaximumResists" }, new() { Id = "MapPlayerRecoveryRate" }, new() { Id = "MapPlayerCooldownRecovery" }]),
        Example(FilterKind.Tablet, "", "Ritual",
            any: [new() { Id = "RitualAdditionalReroll" }, new() { Id = "RitualOmenChance", Min = 50 }, new() { Id = "RitualDeferCostIncrease" }]),
        Example(FilterKind.Tablet, "", "Breach",
            any: [new() { Id = "BreachAdditionalRares", Min = 2 }, new() { Id = "BreachHivebloodQuantity", Min = 50 }, new() { Id = "BreachWombgiftQuantity", Min = 50 }]),
        Example(FilterKind.Tablet, "Waystone Sustain", "Irradiated", all: [new() { Id = "MapDroppedMapsIncrease", Min = 35 }],
            any: [new() { Id = "MapMonsterEffectiveness" }, new() { Id = "MapRarePackIncrease" }, new() { Id = "MapMonsterRarityIncrease" }]),
    ];

    private static ItemFilter Example(
        FilterKind kind, string name, string? type = null, Dictionary<string, int>? minimums = null,
        List<ModChoice>? all = null, List<ModChoice>? any = null, string[]? none = null) => new()
    {
        Kind = kind,
        Name = name,
        Tier = kind == FilterKind.Waystone ? 15 : null,
        Uses = kind == FilterKind.Tablet ? MaxUses : null,
        Types = type is null ? [] : [type],
        Rarities = kind == FilterKind.Waystone ? ["Rare"] : [],
        Minimums = minimums ?? [],
        Groups =
        [
            new() { Kind = GroupKind.All, Mods = all ?? [] },
            new() { Kind = GroupKind.Any, Mods = any ?? [] },
            new() { Kind = GroupKind.None, Mods = [.. (none ?? []).Select(id => new ModChoice { Id = id })] },
        ],
    };
}
