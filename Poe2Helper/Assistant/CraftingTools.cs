using System.ComponentModel;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Server;
using Poe2Helper.Affixes;
using Poe2Helper.ItemCheck;

namespace Poe2Helper.Assistant;

[McpServerToolType]
internal sealed class CraftingTools(CraftingData data)
{
    private const int MostOptions = 12;
    private const int MostPerOrb = 4;
    private const int TopTier = 3;
    private const string RemovedHelp = "What-if: names of mods that are gone from the item, e.g. after an Annulment";
    private const string AddedHelp = "What-if: names of mods that are now on the item, e.g. Suffix Cold Resistance";
    private const string ReforgedHelp = "What-if: like added, for the mod that came from Forgemark. It is fractured, the item cannot be reforged again";
    private const string BaseHelp = "Instead of the checked item: an empty item of this base (Sapphire Ring) or class (Ring). Put its mods in added";
    private const string LevelHelp = "Item level for baseItem";
    private const string MagicHelp = "With baseItem: true for a Magic, false for a Rare";
    private const int HighestModLevel = 82;
    private const string NoItem = "Kein Item da. Im Spiel mit der Taste zum Prüfen ein normales Item, Magic oder Rare kopieren.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [McpServerTool(Name = "current_item", ReadOnly = true)]
    [Description("""
        The Normal, Magic or Rare item the player last checked in the game or last selected in the app, with its mods and tiers, free slots,
        the player's goal mods for this item, mods the player gives up (isUnwanted) and every orb, omen and essence that works on it.
        worstTier of a goal mod is the worst tier that is good enough, without it any tier is.
        Alloys work like Perfect Essences, they are listed as essences of the orb Essence.
        isMark: an open Forgemark or Bloodmark, not a mod yet. The orb Reforge is the missing step at the Reforging Bench, it needs no more currency
        and turns all open marks into fractured mods at once.
        isDesecrated: the item takes no second bone, and this mod cannot be marked. isCrafted: comes from an essence or Alloy, only one per item,
        whether a second essence replaces it or fails is not known. It is set only if the mod has no other source.
        Call this first.
        """)]
    public string CurrentItem()
    {
        var (item, copiedAt, unwanted) = data.LoadItem();
        if (item is null)
            return NoItem;

        var goal = GoalOf(item);
        return Write(new
        {
            copiedAt,
            item.Name,
            item.Base,
            itemClass = item.Pool.Class,
            rarity = item.Rarity.ToString(),
            itemLevel = item.Level,
            locked = item.Lock,
            prefixes = AffixesOf(item, AffixKind.Prefix, goal, unwanted),
            suffixes = AffixesOf(item, AffixKind.Suffix, goal, unwanted),
            freeSlots = AffixKind.All.ToDictionary(kind => kind, kind => FreeSlots(item, kind)),
            goalMods = DescribeGoals(goal),
            orbs = CraftingOrbs.For(item).Select(orb => new
            {
                orb = orb.Label,
                effect = orb.Effect.ToString(),
                strengths = orb.Strengths.Select(strength => new { strength.Label, strength.Item, strength.MinLevel }),
                omens = orb.Omens.Select(omen => new { omen.Label, omen.Item }),
                lords = orb.Lords?.Select(lord => new { lord.Label, lord.Item }),
                essences = orb.Effect == OrbEffect.Essence ? CraftingOrbs.EssencesFor(item).Select(essence => essence.Source) : null,
                markable = orb.NeedsMarked
                    ? item.Affixes.Where(affix => CraftingOrbs.CanMark(orb, affix)).Select(affix => affix.Name)
                    : null,
            }),
        });
    }

    [McpServerTool(Name = "compare_orbs", ReadOnly = true)]
    [Description("""
        Calculates every orb, strength, omen, essence and markable mod on the item at once and returns the best for the goal mods.
        Use this first instead of many orb_outcomes calls. Use removed and added to look at the item after earlier steps.
        options: the cheapest and the safest per orb, sorted by exaltedPerHit, the average cost per hit if it could be repeated. An Exalted fills a slot even on a miss.
        goalChance: chance in percent for any goal mod that is missing, in a good enough tier. topTierChance: the part of goalChance with tier 1 to 3.
        chanceAfterHit: goalChance of the same orb used once more, after the first one brought a goal mod.
        keepLoss: chance to lose a mod that should stay, these are all that are not isUnwanted.
        keepLossUnknown: such a mod can be lost, the chance is not known, e.g. for a bone on a full item.
        Reforge is for the marks already on the item, it costs nothing more. Then use removed for the mark and reforged for the new mod.
        With unwanted mods only those are marked for Forgemark and Bloodvial. Omens that change nothing here are left out.
        essenceGoals: essences and Alloys for goal mods that nothing else can bring. unknown: can bring a goal mod, chance not known, Prefix and Suffix omens can be missing there although they rule out the other side. removals: orbs that only remove, keepLoss as above.
        """)]
    public string CompareOrbs(
        [Description("Wanted mods, names as in mod_pool. Default: the player's goal mods")] string[]? goals = null,
        [Description(RemovedHelp)] string[]? removed = null,
        [Description(AddedHelp)] string[]? added = null,
        [Description(ReforgedHelp)] string[]? reforged = null,
        [Description(BaseHelp)] string? baseItem = null,
        [Description(LevelHelp)] int itemLevel = HighestModLevel,
        [Description(MagicHelp)] bool isMagic = false)
    {
        var (current, unwanted, missingItem) = Load(baseItem, itemLevel, isMagic);
        if (current is null)
            return missingItem;
        var (item, problem) = OrbComparison.Change(current, removed, added, reforged);
        if (problem is not null)
            return problem;
        if (item.Lock is { } reason)
            return reason;

        var goal = goals is { Length: > 0 } ? KeysOf(item).Where(key => goals.Any(name => OrbComparison.Matches(key.Kind, key.Name, name)))
            .ToDictionary(key => ModKey.Of(key.Kind, key.Name), _ => WantedMod.AnyTier) : GoalOf(item, baseItem);
        var present = item.Affixes.Select(affix => affix.Key).ToHashSet();
        if (goal.Count == 0)
            return $"Keine Ziel-Mods. Übergib goals: {string.Join(", ", item.Pool.Mods.Select(mod => mod.Key).Where(key => !present.Contains(key)).Distinct())}";
        var missing = goal.Where(entry => !item.Affixes.Any(affix => IsMet(affix, entry.Key, entry.Value))).ToDictionary();

        var costs = new Dictionary<string, double?>();
        double? Cost(string name) => costs.TryGetValue(name, out var known) ? known : costs[name] = data.Prices.FindExalted(name);

        bool ShouldStay(ItemAffix affix) => !unwanted.Contains(affix.Key);
        var rows = OrbComparison.All(item).Where(entry => unwanted.Count == 0 || entry.Choice.Marked is not { } marked || marked.IsMark || !ShouldStay(marked)).Select(entry =>
        {
            var (choice, outcome) = entry;
            var hits = OrbComparison.HitsOf(choice, outcome, missing);
            double? chance = hits.Count == 0 ? 0 : hits.Any(hit => hit.Chance is null) ? null : hits.Sum(hit => hit.Chance);
            var prices = choice.Items.Select(Cost).ToList();
            double? cost = prices.Any(price => price is null) ? null : prices.Sum();
            return (Choice: choice, Hits: hits, Chance: chance, Cost: cost, Loss: outcome.LossOf(ShouldStay), PerHit: chance > 0 ? cost / chance : null);
        }).ToList();
        // Ein Omen, das nichts ändert, kostet nur
        rows = rows.Where(row => !rows.Any(other => other.Choice.Orb == row.Choice.Orb && other.Choice.Strength == row.Choice.Strength
            && ReferenceEquals(other.Choice.Marked, row.Choice.Marked) && other.Choice.Essence == row.Choice.Essence
            && other.Choice.Items.Length < row.Choice.Items.Length && (other.Loss == row.Loss || other.Loss < row.Loss) && IsSame(other.Chance, row.Chance)
            && (row.Chance is not null || other.Choice.Lord == row.Choice.Lord)
            && other.Hits.Select(hit => hit.Key).ToHashSet().SetEquals(row.Hits.Select(hit => hit.Key)))).ToList();
        // Zwei gleiche Marks ergeben zwei gleiche Choices
        var totals = rows.Zip(data.Prices.FindTotals(rows.Select(row => row.Choice.Items)))
            .ToDictionary(entry => entry.First.Choice, entry => Price(entry.Second), (IEqualityComparer<OrbChoice>)ReferenceEqualityComparer.Instance);

        object Row((OrbChoice Choice, List<ModOdds> Hits, double? Chance, double? Cost, double? Loss, double? PerHit) row) => new
        {
            orb = row.Choice.Orb.Label,
            strength = row.Choice.Strength?.Label,
            omen = row.Choice.Omen?.Label,
            lord = row.Choice.Lord?.Label,
            essence = row.Choice.Essence?.Source,
            markedMod = row.Choice.Marked?.Name,
            goalChance = Percent(row.Chance > 0 ? row.Chance : null),
            topTierChance = row.Chance > 0 && row.Choice.Essence is null
                ? Percent(row.Hits.Sum(hit => hit.Tiers.Where(tier => tier.Tier.Tier <= TopTier).Sum(tier => tier.Chance ?? 0))) : null,
            chanceAfterHit = Percent(OrbComparison.ChanceAfterHit(item, row.Choice, row.Hits, missing)),
            keepLoss = row.Loss > 0 ? Percent(row.Loss) : null,
            keepLossUnknown = row.Loss is null ? true : (bool?)null,
            hits = row.Hits.Count == 0 ? null : row.Hits.GroupBy(hit => hit.Key)
                .ToDictionary(group => group.Key, group => Percent(group.Any(hit => hit.Chance is null) ? null : group.Sum(hit => hit.Chance))),
            cost = totals[row.Choice],
            costExalted = Round(row.Cost),
            exaltedPerHit = Round(row.PerHit),
            costItems = row.Choice.Items,
        };

        return Write(new
        {
            prefixes = AffixesOf(item, AffixKind.Prefix, goal, unwanted),
            suffixes = AffixesOf(item, AffixKind.Suffix, goal, unwanted),
            freeSlots = AffixKind.All.ToDictionary(kind => kind, kind => FreeSlots(item, kind)),
            missingGoals = DescribeGoals(missing),
            essenceGoals = CraftingOrbs.EssencesFor(item).Where(essence => missing.ContainsKey(essence.Key)
                && !item.Pool.Mods.Any(mod => mod.Key == essence.Key)).Select(essence => essence.Source),
            // Je Orb das günstigste und das sicherste zuerst, damit die Kürzung beide lässt
            options = rows.Where(row => row.Chance > 0).OrderBy(row => row.PerHit ?? double.MaxValue)
                .GroupBy(row => row.Choice.Orb.Label)
                .SelectMany(group => new[] { group.First(), group.MinBy(row => Percent(row.Loss)) }.Concat(group)
                    .DistinctBy(row => row.Choice).Take(MostPerOrb).Select((row, rank) => (Row: row, Rank: rank)))
                .OrderBy(entry => entry.Rank).ThenBy(entry => entry.Row.PerHit ?? double.MaxValue).Take(MostOptions).Select(entry => entry.Row)
                .OrderBy(row => row.PerHit ?? double.MaxValue).Select(Row),
            unknown = rows.Where(row => row.Chance is null).OrderBy(row => row.Cost ?? double.MaxValue).Take(MostPerOrb).Select(Row),
            removals = rows.Where(row => row.Choice.Orb.Effect == OrbEffect.Remove).OrderBy(row => row.Cost ?? double.MaxValue).Select(Row),
        });
    }

    [McpServerTool(Name = "orb_outcomes", ReadOnly = true)]
    [Description("""
        What one use of an orb can do to the current item: each mod that can come with its chance and possible tiers,
        which existing mods can be removed with which chance (without chance: one of them goes, which one is not known), and the price of orb plus omens (costExalted in Exalted Orbs).
        Chances are percent, null means unknown weight. Names come from current_item.
        For all mods of one single choice. To find the best choice use compare_orbs.
        """)]
    public string OrbOutcomes(
        [Description("Orb label from current_item, e.g. Exalted, Chaos, Essence, Forgemark")] string orb,
        [Description("Strength label, e.g. Greater or Perfect. Default: the first")] string? strength = null,
        [Description("Omen label, e.g. Prefix, Suffix or Whittling")] string? omen = null,
        [Description("Abyssal Lord for bones: Amanamu, Kurgal or Ulaman")] string? lord = null,
        [Description("Essence or Alloy name for the Essence orb")] string? essence = null,
        [Description("Name of the existing mod to mark, for Forgemark and Bloodvial, or of the open mark for Reforge")] string? markedMod = null,
        [Description(RemovedHelp)] string[]? removed = null,
        [Description(AddedHelp)] string[]? added = null,
        [Description(ReforgedHelp)] string[]? reforged = null,
        [Description(BaseHelp)] string? baseItem = null,
        [Description(LevelHelp)] int itemLevel = HighestModLevel,
        [Description(MagicHelp)] bool isMagic = false)
    {
        var (current, _, missingItem) = Load(baseItem, itemLevel, isMagic);
        if (current is null)
            return missingItem;
        var (item, changeProblem) = OrbComparison.Change(current, removed, added, reforged);
        if (changeProblem is not null)
            return changeProblem;

        var orbs = CraftingOrbs.For(item);
        if (orbs.FirstOrDefault(option => Is(option.Label, orb)) is not { } chosen)
            return $"Orb {orb} geht hier nicht. Möglich: {string.Join(", ", orbs.Select(option => option.Label))}";

        var power = strength is null ? chosen.Strengths.FirstOrDefault() : chosen.Strengths.FirstOrDefault(option => Is(option.Label, strength));
        var omenChoice = omen is null ? null : chosen.Omens.FirstOrDefault(option => Is(option.Label, omen));
        var lordChoice = lord is null ? null : chosen.Lords?.FirstOrDefault(option => Is(option.Label, lord));
        var essenceChoice = essence is null ? null
            : CraftingOrbs.EssencesFor(item).FirstOrDefault(option => option.Source.Contains(essence, StringComparison.OrdinalIgnoreCase));
        var marked = markedMod is null ? null : item.Affixes.Where(affix => !chosen.NeedsMarked || CraftingOrbs.CanMark(chosen, affix))
            .FirstOrDefault(affix => Is(affix.Name, markedMod) || affix.Text.Contains(markedMod, StringComparison.OrdinalIgnoreCase));
        if (strength is not null && power is null || omen is not null && omenChoice is null || lord is not null && lordChoice is null
            || essence is not null && essenceChoice is null || markedMod is not null && marked is null)
            return "Eine der Angaben passt nicht zu current_item.";

        var choice = new OrbChoice(chosen, power, omenChoice, lordChoice, essenceChoice, marked);
        var outcome = AffixOdds.Calculate(item, choice);
        if (outcome.Problem is { } problem)
            return problem;

        var goal = GoalOf(item, baseItem);
        var mods = chosen.Effect == OrbEffect.Essence ? [OrbComparison.Certain(essenceChoice!)] : outcome.Mods.OrderByDescending(mod => mod.Chance ?? -1).ToList();
        var goalMods = mods.Select(mod => OrbComparison.WantedPart(mod, goal)).OfType<ModOdds>().ToList();
        return Write(new
        {
            cost = Price(data.Prices.FindTotals([choice.Items])[0]),
            costExalted = Exalted(choice.Items),
            costItems = choice.Items,
            goalChance = goalMods.Count == 0 || goalMods.Any(mod => mod.Chance is null) ? null : Percent(goalMods.Sum(mod => mod.Chance)),
            removes = outcome.Losses.Select(loss => new { loss.Key.Kind, loss.Key.Name, loss.Key.Text, chance = Percent(loss.Value) }),
            mods = mods.Select(mod => new
            {
                mod.Kind,
                mod.Name,
                mod.Lord,
                chance = Percent(mod.Chance),
                isGoal = goal.ContainsKey(mod.Key) ? true : (bool?)null,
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
    public string ModPool(
        [Description("Only mods whose name or text contains this")] string? search = null,
        [Description("Another base (Sapphire Ring) or class (Ring) instead of the checked item")] string? baseItem = null)
    {
        var (item, _, missingItem) = Load(baseItem, HighestModLevel, false);
        if (item is null)
            return missingItem;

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
        Write(items.Zip(data.Prices.FindTotals(items.Select(name => new[] { name }))).DistinctBy(entry => entry.First)
            .ToDictionary(entry => entry.First, entry => new { price = Price(entry.Second) ?? "unbekannt", exalted = Round(data.Prices.FindExalted(entry.First)) }));

    [McpServerTool(Name = "crafting_rules", ReadOnly = true)]
    [Description("Crafting rules of Path of Exile 2: orbs, omens, essences, desecration, the league's Reforging Bench and proven crafting paths.")]
    public string CraftingRules() => ReadRules();

    public static string ReadRules()
    {
        using var stream = typeof(CraftingTools).Assembly.GetManifestResourceStream("crafting-regeln.md")!;
        return new StreamReader(stream).ReadToEnd();
    }

    // Ohne baseItem das geprüfte Item. Problem ist nur gefüllt, wenn es kein Item gibt.
    private (AffixItem? Item, IReadOnlyList<string> Unwanted, string Problem) Load(string? baseItem, int itemLevel, bool isMagic)
    {
        if (string.IsNullOrWhiteSpace(baseItem))
        {
            var (checkedItem, _, unwanted) = data.LoadItem();
            return (checkedItem, unwanted, NoItem);
        }

        var catalog = data.Catalog;
        var name = catalog.Bases.Keys.FirstOrDefault(known => Is(known, baseItem));
        if (name is null)
        {
            // Ein Pool heißt wie eine seiner Basen
            var pools = catalog.Pools.Where(entry => Is(entry.Value.Class, baseItem)).Select(entry => entry.Key).ToList();
            if (pools.Count == 0)
                return (null, [], $"{baseItem} ist keine bekannte Basis. Klassen: {string.Join(", ", catalog.Pools.Values.Select(pool => pool.Class).Distinct())}");
            if (pools.Count > 1)
                return (null, [], $"Bei {baseItem} hängen die Mods von der Basis ab. Je Pool eine Basis: {string.Join(", ", pools)}");
            name = pools[0];
        }
        return (new AffixItem(name, name, isMagic ? ItemRarity.Magic : ItemRarity.Rare, itemLevel, null, catalog.Pools[catalog.Bases[name]], [], new Dictionary<string, int>()), [], "");
    }

    // Gewünschte Mods gehören zum geprüften Item, nicht zu einem gedachten
    private Dictionary<string, int> GoalOf(AffixItem item, string? baseItem = null)
    {
        if (!string.IsNullOrWhiteSpace(baseItem))
            return [];
        var keys = KeysOf(item).Select(key => ModKey.Of(key.Kind, key.Name)).ToHashSet();
        return data.Goals.Where(entry => keys.Contains(entry.Key)).ToDictionary();
    }

    private static bool IsMet(ItemAffix affix, string goal, int worstTier) => affix.Key == goal && (affix.Tier is not { } tier || tier <= worstTier);

    private static IEnumerable<object> DescribeGoals(Dictionary<string, int> goals) =>
        goals.Select(goal => new { mod = goal.Key, worstTier = goal.Value == WantedMod.AnyTier ? (int?)null : goal.Value });

    private static IEnumerable<(string Kind, string Name)> KeysOf(AffixItem item) => item.Pool.Mods.Select(mod => (mod.Kind, mod.Name))
        .Concat(item.Pool.Specials.Select(mod => (mod.Kind, mod.Name))).Distinct();

    private static IEnumerable<object> AffixesOf(AffixItem item, string kind, Dictionary<string, int> goal, IReadOnlyList<string> unwanted) => item.Affixes
        .Where(affix => affix.Kind == kind)
        .Select(affix => new
        {
            affix.Name,
            affix.Text,
            affix.Tier,
            affix.Level,
            source = affix.Source,
            isMark = affix.IsMark ? true : (bool?)null,
            isDesecrated = affix.IsDesecrated ? true : (bool?)null,
            isCrafted = affix.IsCrafted ? true : (bool?)null,
            isFractured = affix.IsFractured ? true : (bool?)null,
            isGoal = goal.TryGetValue(affix.Key, out var worstTier) && IsMet(affix, affix.Key, worstTier) ? true : (bool?)null,
            isUnwanted = unwanted.Contains(affix.Key) ? true : (bool?)null,
        });

    private static int FreeSlots(AffixItem item, string kind) =>
        item.SlotsFor(kind, item.IsMagic) - item.Affixes.Count(affix => affix.Kind == kind);

    private static string? Price(Kurse.UnitAmount? amount) => amount is null ? null : $"{amount.Number} {amount.UnitName}";

    private double? Exalted(IEnumerable<string> items)
    {
        var values = items.Select(data.Prices.FindExalted).ToList();
        return values.Any(value => value is null) ? null : Round(values.Sum());
    }

    private static bool IsSame(double? left, double? right) =>
        left is null ? right is null : right is not null && Math.Abs(left.Value - right.Value) < 1e-9;

    public static double? Round(double? value) => value is null ? null : Math.Round(value.Value, 2);

    private static double? Percent(double? chance) => chance is null ? null : Math.Round(chance.Value * 100, 2);

    private static bool Is(string name, string wanted) => name.Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase);

    public static string Write(object value) => JsonSerializer.Serialize(value, Json);
}
