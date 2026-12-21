using System.ComponentModel;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Server;
using Poe2Helper.Affixes;

namespace Poe2Helper.Assistant;

[McpServerToolType]
internal sealed class CraftingTools(CraftingData data)
{
    private const string NoItem = "Kein Item da. Im Spiel mit der Taste zum Prüfen ein Rare oder Magic kopieren.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [McpServerTool(Name = "current_item", ReadOnly = true)]
    [Description("""
        The Rare or Magic item the player last checked in the game, with its mods and tiers, free slots,
        the player's goal mods (starred in the app) and every orb, omen and essence that works on it.
        Call this first.
        """)]
    public string CurrentItem()
    {
        var (item, copiedAt) = data.LoadItem();
        if (item is null)
            return NoItem;

        var goal = GoalOf(item);
        return Write(new
        {
            copiedAt,
            item.Name,
            item.Base,
            itemClass = item.Pool.Class,
            rarity = item.IsMagic ? "Magic" : "Rare",
            itemLevel = item.Level,
            locked = item.Lock,
            prefixes = AffixesOf(item, AffixKind.Prefix, goal),
            suffixes = AffixesOf(item, AffixKind.Suffix, goal),
            freeSlots = AffixKind.All.ToDictionary(kind => kind, kind => FreeSlots(item, kind)),
            goalMods = goal,
            orbs = CraftingOrbs.For(item).Select(orb => new
            {
                orb = orb.Label,
                effect = orb.Effect.ToString(),
                strengths = orb.Strengths.Select(strength => new { strength.Label, strength.Item, strength.MinLevel }),
                omens = orb.Omens.Select(omen => new { omen.Label, omen.Item }),
                lords = orb.Lords?.Select(lord => new { lord.Label, lord.Item }),
                essences = orb.Effect == OrbEffect.Essence ? CraftingOrbs.EssencesFor(item).Select(essence => essence.Source) : null,
                markable = orb.Effect is OrbEffect.Reforge or OrbEffect.Bloodmark
                    ? item.Affixes.Where(affix => CraftingOrbs.CanMark(orb, affix)).Select(affix => affix.Name)
                    : null,
            }),
        });
    }

    [McpServerTool(Name = "orb_outcomes", ReadOnly = true)]
    [Description("""
        What one use of an orb can do to the current item: each mod that can come with its chance and possible tiers,
        which existing mods can be removed with which chance, and the price of orb plus omens (costExalted in Exalted Orbs).
        Chances are percent, null means unknown weight. Names come from current_item.
        """)]
    public string OrbOutcomes(
        [Description("Orb label from current_item, e.g. Exalted, Chaos, Essence, Forgemark")] string orb,
        [Description("Strength label, e.g. Greater or Perfect. Default: the first")] string? strength = null,
        [Description("Omen label, e.g. Prefix, Suffix or Whittling")] string? omen = null,
        [Description("Abyssal Lord for bones: Amanamu, Kurgal or Ulaman")] string? lord = null,
        [Description("Essence name for the Essence orb")] string? essence = null,
        [Description("Name of the existing mod to mark, for Forgemark and Bloodvial")] string? markedMod = null)
    {
        if (data.LoadItem().Item is not { } item)
            return NoItem;

        var orbs = CraftingOrbs.For(item);
        if (orbs.FirstOrDefault(option => Is(option.Label, orb)) is not { } chosen)
            return $"Orb {orb} geht hier nicht. Möglich: {string.Join(", ", orbs.Select(option => option.Label))}";

        var power = strength is null ? chosen.Strengths.FirstOrDefault() : chosen.Strengths.FirstOrDefault(option => Is(option.Label, strength));
        var omenChoice = omen is null ? null : chosen.Omens.FirstOrDefault(option => Is(option.Label, omen));
        var lordChoice = lord is null ? null : chosen.Lords?.FirstOrDefault(option => Is(option.Label, lord));
        var essenceChoice = essence is null ? null
            : CraftingOrbs.EssencesFor(item).FirstOrDefault(option => option.Source.Contains(essence, StringComparison.OrdinalIgnoreCase));
        var marked = markedMod is null ? null : item.Affixes.FirstOrDefault(affix => Is(affix.Name, markedMod)
            || affix.Text.Contains(markedMod, StringComparison.OrdinalIgnoreCase));
        if (strength is not null && power is null || omen is not null && omenChoice is null || lord is not null && lordChoice is null
            || essence is not null && essenceChoice is null || markedMod is not null && marked is null)
            return "Eine der Angaben passt nicht zu current_item.";

        var outcome = AffixOdds.Calculate(item, chosen, power?.MinLevel ?? 0, omenChoice, essenceChoice, lordChoice?.Label, marked);
        if (outcome.Problem is { } problem)
            return problem;

        var goal = GoalOf(item);
        var mods = outcome.Mods.OrderByDescending(mod => mod.Chance ?? -1).ToList();
        var goalMods = mods.Where(mod => goal.Contains(mod.Key)).ToList();
        string[] used = [.. new[] { power?.Item ?? essenceChoice?.Source, omenChoice?.Item, lordChoice?.Item }.OfType<string>()];
        return Write(new
        {
            cost = used.Length == 0 ? null : Price(data.Prices.FindTotals([used])[0]),
            costExalted = used.Length == 0 ? null : Exalted(used),
            costItems = used,
            goalChance = goalMods.Count == 0 || goalMods.Any(mod => mod.Chance is null) ? null : Percent(goalMods.Sum(mod => mod.Chance)),
            removes = outcome.Losses.Select(loss => new { loss.Key.Kind, loss.Key.Name, loss.Key.Text, chance = Percent(loss.Value) }),
            mods = mods.Select(mod => new
            {
                mod.Kind,
                mod.Name,
                mod.Lord,
                chance = Percent(mod.Chance),
                isGoal = goal.Contains(mod.Key) ? true : (bool?)null,
                bestText = mod.Tiers.Where(tier => tier.IsPossible).MinBy(tier => tier.Tier.Tier)?.Tier.Text,
                tiers = mod.Tiers.Where(tier => tier.IsPossible)
                    .Select(tier => new { tier = tier.Tier.Tier, level = tier.Tier.Level, chance = Percent(tier.Chance) }),
            }),
        });
    }

    [McpServerTool(Name = "mod_pool", ReadOnly = true)]
    [Description("""
        All mods the current item's base can roll, with every tier, its required item level, weight and value range,
        plus essence, desecrated and Bloodmark mods. Weight null means unknown.
        """)]
    public string ModPool([Description("Only mods whose name or text contains this")] string? search = null)
    {
        if (data.LoadItem().Item is not { } item)
            return NoItem;

        bool Matches(string name, IEnumerable<string> texts) => search is null
            || name.Contains(search, StringComparison.OrdinalIgnoreCase) || texts.Any(text => text.Contains(search, StringComparison.OrdinalIgnoreCase));

        return Write(new
        {
            itemLevel = item.Level,
            mods = item.Pool.Mods.Where(mod => Matches(mod.Name, mod.Tiers.Select(tier => tier.Text))).Select(mod => new
            {
                mod.Kind,
                mod.Name,
                tiers = mod.Tiers.Select(tier => new { tier.Tier, tier.Level, tier.Weight, tier.Text }),
            }),
            special = item.Pool.Specials.Where(mod => Matches(mod.Name, [mod.Text])).Select(mod => new
            {
                mod.Kind,
                mod.Name,
                mod.Source,
                mod.Lord,
                mod.Level,
                mod.Text,
                onRare = mod.OnRare,
            }),
        });
    }

    [McpServerTool(Name = "prices", ReadOnly = true)]
    [Description("""
        Current Currency Exchange prices in the player's league, e.g. Perfect Exalted Orb or Omen of Dextral Erasure.
        exalted is the value in Exalted Orbs, use it to compare and add up prices in different units.
        """)]
    public string Prices([Description("Exact item names")] string[] items) =>
        Write(items.Zip(data.Prices.FindTotals(items.Select(name => new[] { name })))
            .ToDictionary(entry => entry.First, entry => new { price = Price(entry.Second) ?? "unbekannt", exalted = Round(data.Prices.FindExalted(entry.First)) }));

    [McpServerTool(Name = "crafting_rules", ReadOnly = true)]
    [Description("Crafting rules of Path of Exile 2: orbs, omens, essences, desecration, the league's Reforging Bench and proven crafting paths.")]
    public string CraftingRules()
    {
        using var stream = typeof(CraftingTools).Assembly.GetManifestResourceStream("crafting-regeln.md")!;
        return new StreamReader(stream).ReadToEnd();
    }

    private static List<string> GoalOf(AffixItem item)
    {
        var keys = item.Pool.Mods.Select(mod => $"{mod.Kind} {mod.Name}")
            .Concat(item.Pool.Specials.Select(mod => $"{mod.Kind} {mod.Name}"))
            .ToHashSet();
        return CraftingData.Goal.Where(keys.Contains).ToList();
    }

    private static IEnumerable<object> AffixesOf(AffixItem item, string kind, List<string> goal) => item.Affixes
        .Where(affix => affix.Kind == kind)
        .Select(affix => new
        {
            affix.Name,
            affix.Text,
            affix.Tier,
            affix.Level,
            source = affix.Source,
            isFractured = affix.IsFractured ? true : (bool?)null,
            isGoal = goal.Contains($"{affix.Kind} {affix.Name}") ? true : (bool?)null,
        });

    private static int FreeSlots(AffixItem item, string kind) =>
        item.SlotsFor(kind, item.IsMagic) - item.Affixes.Count(affix => affix.Kind == kind);

    private static string? Price(Kurse.UnitAmount? amount) => amount is null ? null : $"{amount.Number} {amount.UnitName}";

    private double? Exalted(IEnumerable<string> items)
    {
        var values = items.Select(data.Prices.FindExalted).ToList();
        return values.Any(value => value is null) ? null : Round(values.Sum());
    }

    private static double? Round(double? value) => value is null ? null : Math.Round(value.Value, 2);

    private static double? Percent(double? chance) => chance is null ? null : Math.Round(chance.Value * 100, 2);

    private static bool Is(string name, string wanted) => name.Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Write(object value) => JsonSerializer.Serialize(value, Json);
}
