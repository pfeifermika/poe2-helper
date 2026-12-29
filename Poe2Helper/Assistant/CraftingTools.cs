using System.ComponentModel;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ModelContextProtocol.Server;
using Poe2Helper.Affixes;
using Poe2Helper.ItemCheck;

namespace Poe2Helper.Assistant;

[McpServerToolType]
internal sealed partial class CraftingTools(CraftingData data)
{
    private const int MostOptions = 12;
    private const int MostPerOrb = 4;
    private const int MostPerExtra = 2;
    private const double NotableGap = 0.1;
    private const int TopTier = 3;
    private const string RemovedHelp = "What-if: names of mods that are gone from the item, e.g. after an Annulment";
    private const string AddedHelp = "What-if: names of mods that are now on the item, e.g. Suffix Cold Resistance";
    private const string ReforgedHelp = "What-if: like added, for the mod that came from Forgemark. It is fractured, the item cannot be reforged again";
    private const string BaseHelp = "Instead of the checked item: an empty item of this base (Sapphire Ring) or class (Ring). Put its mods in added";
    private const string LevelHelp = "Item level for baseItem";
    private const string MagicHelp = "With baseItem: true for a Magic, false for a Rare";
    public const int HighestModLevel = 82;
    private const string NoItem = "Noch kein Item kopiert. Im Spiel mit der Taste zum Prüfen ein normales Item, Magic oder Rare kopieren.";
    private const string UnknownItem = "Das zuletzt kopierte Item kennt die App nicht. Es gehen nur identifizierte normale Items, Magics und Rares, keine Flasks, Charms, Waystones oder Tablets.";
    private const string VaalSource = "Vaal";
    private const int MostSuggestions = 3;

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
        properties are the values the game shows, quality and runes included. boost: how much Catalyst quality enhances the mod.
        notInApp: orbs and omens the app cannot select, the calculators know them.
        Call this first.
        """)]
    public string CurrentItem()
    {
        var (item, copiedAt, unwanted) = data.LoadItem();
        if (item is null)
            return Missing;

        var goal = GoalOf(item);
        var details = ItemDetails.Read(data.ItemText!);
        var orbs = CraftingOrbs.For(item, isExtended: true);
        return Write(new
        {
            copiedAt,
            item.Name,
            item.Base,
            itemClass = item.Pool.Class,
            rarity = item.Rarity.ToString(),
            itemLevel = item.Level,
            locked = item.Lock,
            properties = Filled(details.Properties),
            details.Requires,
            sockets = details.Sockets > 0 ? details.Sockets : (int?)null,
            runes = Filled(details.Runes),
            enhancements = Filled(details.Enhancements),
            implicits = Filled(details.Implicits),
            skills = Filled(details.Skills),
            other = Filled(details.Other),
            prefixes = AffixesOf(item, AffixKind.Prefix, goal, unwanted, details),
            suffixes = AffixesOf(item, AffixKind.Suffix, goal, unwanted, details),
            freeSlots = AffixKind.All.ToDictionary(kind => kind, kind => FreeSlots(item, kind)),
            goalMods = DescribeGoals(goal),
            orbs = orbs.Select(orb => new
            {
                orb = orb.Label,
                notInApp = CraftingOrbs.IsExtra(orb, null) ? true : (bool?)null,
                strengths = orb.Strengths.Select(strength => new { strength.Label, strength.Item, minLevel = strength.MinLevel > 0 ? strength.MinLevel : (int?)null }),
                omens = orb.Omens.Count == 0 ? null
                    : orb.Omens.Select(omen => new { omen.Label, omen.Item, notInApp = CraftingOrbs.IsExtraOmen(omen.Label) ? true : (bool?)null }),
                lords = orb.Lords?.Select(lord => new { lord.Label, lord.Item }),
                // Wirkt erst beim Aufdecken, rechnen lässt es sich nicht
                rerollOptions = orb.Effect == OrbEffect.Desecrate ? "Omen of Abyssal Echoes" : null,
                essences = orb.Effect == OrbEffect.Essence ? CraftingOrbs.MaterialsFor(item, orb).Select(essence => essence.Source).Distinct() : null,
                markable = orb.NeedsMarked
                    ? item.Affixes.Where(affix => CraftingOrbs.CanMark(orb, affix)).Select(affix => affix.Name)
                    : null,
            }),
        });
    }

    [McpServerTool(Name = "compare_orbs", ReadOnly = true)]
    [Description("""
        Calculates every orb, strength, omen, essence and markable mod on the item at once and returns the best for the goal mods.
        Use removed and added to look at the item after earlier steps, then the answer also lists its mods.
        options: the cheapest and the safest per orb, sorted by relativeCost = costExalted / goalChance. That is only for ranking, not the expected price:
        an Exalted fills a slot even on a miss.
        goalChance: chance in percent for any goal mod that is missing, in a good enough tier. topTierChance: the part of goalChance with tier 1 to 3.
        goalChance is too high if unweighted is there, "7 of 30" means 7 of the 30 possible mods have no known weight.
        goalChanceLow counts each of their tiers like an average known one. An estimate, not a lower bound, left out if it is close to goalChance.
        chanceUntilFull: chance for at least one goal mod if the same choice is repeated until a hit or no free slot, exaltedUntilFull what that costs on average.
        chanceUntilFullLow: like goalChanceLow. hits: chance per goal mod, left out with a single goal.
        chanceAfterHit: goalChance of the same orb used once more, after the first one brought a goal mod.
        keepLoss: chance to lose a mod that should stay, these are all that are not isUnwanted.
        keepLossUnknown: such a mod can be lost, the chance is not known, e.g. for a bone on a full item.
        Omen Greater adds two mods with one Exalted. Alchemy makes a Rare with 4 new mods, the old ones are gone;
        assumed: drawn one after the other from all free slots. notInApp as in current_item.
        Reforge is for the marks already on the item, it costs nothing more. Then use removed for the mark and reforged for the new mod.
        With unwanted mods only those are marked for Forgemark and Bloodvial. Omens that change nothing here are left out.
        essenceGoals: essences and Alloys for goal mods that nothing else can bring. unknown: can bring a goal mod, chance not known, Prefix and Suffix omens can be missing there although they rule out the other side. removals: orbs that only remove, keepLoss as above.
        whyNot: why a goal mod cannot come now. unknownGoals: names that do not exist on this base. fewSales: units sold in the last hour, that price is unreliable.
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

        var known = KeysOf(item).ToList();
        var goal = goals is { Length: > 0 } ? known.Where(key => goals.Any(name => OrbComparison.Matches(key.Kind, key.Name, name)))
            .ToDictionary(key => ModKey.Of(key.Kind, key.Name), _ => WantedMod.AnyTier) : GoalOf(item, baseItem);
        var unknownGoals = (goals ?? []).Where(name => !known.Any(key => OrbComparison.Matches(key.Kind, key.Name, name)))
            .ToDictionary(name => name, name => Suggest(known, name));
        var present = item.Affixes.Select(affix => affix.Key).ToHashSet();
        if (goal.Count == 0 && unknownGoals.Count > 0)
            return Write(new { problem = "Keinen der goals gibt es auf dieser Basis. Vorschläge stehen dabei, alle Namen liefert mod_pool.", unknownGoals });
        if (goal.Count == 0)
            return $"Keine Ziel-Mods. Übergib goals: {string.Join(", ", item.Pool.Mods.Select(mod => mod.Key).Where(key => !present.Contains(key)).Distinct())}";
        var missing = goal.Where(entry => !item.Affixes.Any(affix => IsMet(affix, entry.Key, entry.Value))).ToDictionary();

        var costs = new Dictionary<string, double?>();
        double? Cost(string name) => costs.TryGetValue(name, out var price) ? price : costs[name] = data.Prices.FindExalted(name);

        bool ShouldStay(ItemAffix affix) => !unwanted.Contains(affix.Key);
        var rows = OrbComparison.All(item, isExtended: true).Where(entry => unwanted.Count == 0 || entry.Choice.Marked is not { } marked || marked.IsMark || !ShouldStay(marked)).Select(entry =>
        {
            var (choice, outcome) = entry;
            var hits = OrbComparison.HitsOf(choice, outcome, missing);
            var (chance, low) = OrbComparison.ChanceOf(item, choice, hits, missing);
            var prices = choice.Items.Select(Cost).ToList();
            double? cost = prices.Any(price => price is null) ? null : prices.Sum();
            return new Option(choice, outcome, hits, chance, low, cost, outcome.LossOf(ShouldStay));
        }).ToList();
        // Ein Omen, das nichts ändert, kostet nur
        rows = rows.Where(row => !rows.Any(other => other.Choice.Orb == row.Choice.Orb && other.Choice.Strength == row.Choice.Strength
            && ReferenceEquals(other.Choice.Marked, row.Choice.Marked) && other.Choice.Essence == row.Choice.Essence
            && other.Choice.Items.Length < row.Choice.Items.Length && (other.Loss == row.Loss || other.Loss < row.Loss) && IsSame(other.Chance, row.Chance)
            && (row.Chance is not null || other.Choice.Lord == row.Choice.Lord)
            && other.Hits.Select(hit => hit.Key).ToHashSet().SetEquals(row.Hits.Select(hit => hit.Key)))).ToList();

        // Je Orb das günstigste und das sicherste zuerst, damit die Kürzung beide lässt
        List<Option> Best(ILookup<bool, Option> all, bool isExtra, int perOrb, int most) => all[isExtra].Where(row => row.Chance > 0).OrderBy(row => row.PerHit ?? double.MaxValue)
            .GroupBy(row => (row.Choice.Orb.Label, isExtra ? row.Choice.Essence?.Source : null))
            .SelectMany(group => new[] { group.First(), group.MinBy(row => Percent(row.Loss))! }.Concat(group)
                .DistinctBy(row => row.Choice).Take(perOrb).Select((row, rank) => (Row: row, Rank: rank)))
            .OrderBy(entry => entry.Rank).ThenBy(entry => entry.Row.PerHit ?? double.MaxValue).Take(most).Select(entry => entry.Row).ToList();

        // Was die App nicht auswählen kann, kommt dazu und nimmt den anderen keinen Platz weg
        var byExtra = rows.ToLookup(row => CraftingOrbs.IsExtra(row.Choice.Orb, row.Choice.Omen));
        var options = Best(byExtra, false, MostPerOrb, MostOptions).Concat(Best(byExtra, true, MostPerExtra, MostPerOrb))
            .OrderBy(row => row.PerHit ?? double.MaxValue).ToList();
        var unknown = new[] { (IsExtra: false, Most: MostPerOrb), (IsExtra: true, Most: MostPerExtra) }.SelectMany(part =>
            byExtra[part.IsExtra].Where(row => row.Chance is null).OrderBy(row => row.Cost ?? double.MaxValue).Take(part.Most)).ToList();
        var removals = rows.Where(row => row.Choice.Orb.Effect == OrbEffect.Remove).OrderBy(row => row.Cost ?? double.MaxValue).ToList();
        var essenceGoals = CraftingOrbs.EssencesFor(item).Where(essence => missing.ContainsKey(essence.Key)
            && !item.Pool.Mods.Any(mod => mod.Key == essence.Key)).Select(essence => essence.Source).ToList();
        var reachable = rows.SelectMany(row => row.Hits).Select(hit => hit.Key).ToHashSet();

        var noWeight = missing.Keys.Where(key => item.Pool.Mods.Any(mod => mod.Key == key && mod.Tiers.All(tier => tier.Weight is null))).ToList();

        // Zwei gleiche Marks ergeben zwei gleiche Choices
        List<Option> shown = [.. options, .. unknown, .. removals];
        var totals = shown.Zip(data.Prices.FindTotals(shown.Select(row => row.Choice.Items))).DistinctBy(entry => entry.First.Choice, ReferenceEqualityComparer.Instance)
            .ToDictionary(entry => entry.First.Choice, entry => Price(entry.Second), (IEqualityComparer<OrbChoice>)ReferenceEqualityComparer.Instance);

        object Row(Option row)
        {
            var (untilFull, untilFullLow, spent) = OrbComparison.ChanceUntilFull(item, row.Choice, row.Hits, missing);
            return new
            {
                orb = row.Choice.Orb.Label,
                strength = row.Choice.Strength?.Label,
                omen = row.Choice.Omen?.Label,
                lord = row.Choice.Lord?.Label,
                essence = row.Choice.Essence?.Source,
                markedMod = row.Choice.Marked?.Name,
                notInApp = CraftingOrbs.IsExtra(row.Choice.Orb, row.Choice.Omen) ? true : (bool?)null,
                goalChance = Percent(row.Chance > 0 ? row.Chance : null),
                goalChanceLow = LowOf(row.Chance, row.Low),
                unweighted = row.Chance > 0 ? Unweighted(row.Outcome) : null,
                topTierChance = row.Chance > 0 && row.Choice.Essence is null && AffixOdds.DrawsOf(row.Choice) == 1
                    ? Percent(row.Hits.Sum(hit => hit.Tiers.Where(tier => tier.Tier.Tier <= TopTier).Sum(tier => tier.Chance ?? 0))) : null,
                chanceUntilFull = Percent(untilFull),
                chanceUntilFullLow = LowOf(untilFull, untilFullLow),
                exaltedUntilFull = Round(row.Cost * spent),
                chanceAfterHit = Percent(OrbComparison.ChanceAfterHit(item, row.Choice, row.Hits, missing)),
                keepLoss = row.Loss > 0 ? Percent(row.Loss) : null,
                keepLossUnknown = row.Loss is null ? true : (bool?)null,
                hits = row.Hits.Count == 0 || missing.Count == 1 ? null : row.Hits.GroupBy(hit => hit.Key)
                    .ToDictionary(group => group.Key, group => Percent(group.Any(hit => hit.Chance is null) ? null : group.Sum(hit => hit.Chance))),
                cost = totals[row.Choice],
                costExalted = Round(row.Cost),
                relativeCost = Round(row.PerHit),
                costItems = row.Choice.Items,
            };
        }

        var isWhatIf = baseItem is not null || removed is { Length: > 0 } || added is { Length: > 0 } || reforged is { Length: > 0 };
        return Write(new
        {
            prefixes = isWhatIf ? AffixesOf(item, AffixKind.Prefix, goal, unwanted) : null,
            suffixes = isWhatIf ? AffixesOf(item, AffixKind.Suffix, goal, unwanted) : null,
            freeSlots = AffixKind.All.ToDictionary(kind => kind, kind => FreeSlots(item, kind)),
            missingGoals = DescribeGoals(missing),
            unknownGoals = unknownGoals.Count > 0 ? unknownGoals : null,
            note = missing.Count == 0 ? "Alle goals sind schon auf dem Item."
                : options.Count == 0 && noWeight.Count > 0 ? $"Kein Gewicht bekannt: {string.Join(", ", noWeight)}. Ohne diese goals gibt es Chancen, wenn die übrigen ein Gewicht haben." : null,
            whyNot = missing.Keys.Any(key => !reachable.Contains(key))
                ? missing.Where(entry => !reachable.Contains(entry.Key)).ToDictionary(entry => entry.Key, entry => WhyNot(item, entry.Key, entry.Value)) : null,
            essenceGoals = Filled(essenceGoals),
            options = options.Select(Row),
            unknown = Filled(unknown.Select(Row).ToList()),
            removals = Filled(removals.Select(Row).ToList()),
            fewSales = FewSales(shown.SelectMany(row => row.Choice.Items)),
        });
    }

    [McpServerTool(Name = "orb_outcomes", ReadOnly = true)]
    [Description("""
        What one use of an orb can do to the current item: each mod that can come with its chance and possible tiers,
        which existing mods can be removed with which chance (without chance: one of them goes, which one is not known), and the price of orb plus omens (costExalted in Exalted Orbs).
        Chances are percent, null means unknown weight. chanceLow, goalChanceLow and unweighted as in compare_orbs. Names come from current_item.
        With omen Greater or Alchemy a chance means the mod is one of the new ones. fractures: chance of each mod to be locked by a Fracturing Orb.
        For all mods of one single choice. To find the best choice use compare_orbs.
        """)]
    public string OrbOutcomes(
        [Description("Orb label from current_item, e.g. Exalted, Chaos, Essence, Forgemark")] string orb,
        [Description("Strength label, e.g. Greater or Perfect. Default: the first")] string? strength = null,
        [Description("Omen label, e.g. Prefix, Suffix, Whittling, Greater or Light")] string? omen = null,
        [Description("Abyssal Lord for bones: Amanamu, Kurgal or Ulaman")] string? lord = null,
        [Description("Essence, Alloy or Liquid Emotion name")] string? essence = null,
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

        var orbs = CraftingOrbs.For(item, isExtended: true);
        if (orbs.FirstOrDefault(option => Is(option.Label, orb)) is not { } chosen)
            return $"Orb {orb} geht hier nicht. Möglich: {string.Join(", ", orbs.Select(option => option.Label))}";

        var power = strength is null ? chosen.Strengths.FirstOrDefault() : chosen.Strengths.FirstOrDefault(option => Is(option.Label, strength));
        var omenChoice = omen is null ? null : chosen.Omens.FirstOrDefault(option => Is(option.Label, omen));
        var lordChoice = lord is null ? null : chosen.Lords?.FirstOrDefault(option => Is(option.Label, lord));
        var essenceChoice = essence is null ? null
            : CraftingOrbs.MaterialsFor(item, chosen).OrderBy(option => !Is(option.Source, essence))
                .FirstOrDefault(option => option.Source.Contains(essence, StringComparison.OrdinalIgnoreCase));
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
        var mods = chosen.Effect == OrbEffect.Essence
            ? CraftingOrbs.MaterialsFor(item, chosen).Where(option => option == essenceChoice || option.IsChoice && option.Source == essenceChoice!.Source)
                .Select(OrbComparison.Certain).ToList()
            : outcome.Mods.OrderByDescending(mod => mod.Chance ?? -1).ToList();
        var goalMods = mods.Select(mod => OrbComparison.WantedPart(mod, goal)).OfType<ModOdds>().ToList();
        var (goalChance, goalLow) = OrbComparison.ChanceOf(item, choice, goalMods, goal);
        return Write(new
        {
            cost = Price(data.Prices.FindTotals([choice.Items])[0]),
            costExalted = Exalted(choice.Items),
            costItems = choice.Items,
            fewSales = FewSales(choice.Items),
            goalChance = goalMods.Count == 0 ? null : Percent(goalChance),
            goalChanceLow = LowOf(goalChance, goalLow),
            unweighted = Unweighted(outcome),
            fractures = chosen.Effect == OrbEffect.Fracture
                ? CraftingOrbs.FracturableOf(item).Select(affix => new { affix.Kind, affix.Name, chance = Percent(1.0 / CraftingOrbs.FracturableOf(item).Count) }) : null,
            removes = outcome.Losses.Select(loss => new { loss.Key.Kind, loss.Key.Name, loss.Key.Text, chance = Percent(loss.Value) }),
            mods = mods.Select(mod => new
            {
                mod.Kind,
                mod.Name,
                mod.Lord,
                chance = Percent(mod.Chance),
                chanceLow = LowOf(mod.Chance, mod.Low),
                isGoal = goal.ContainsKey(mod.Key) ? true : (bool?)null,
                bestText = mod.Tiers.Where(tier => tier.IsPossible).MinBy(tier => tier.Tier.Tier)?.Tier.Text,
                tiers = mod.Tiers.Where(tier => tier.IsPossible)
                    .Select(tier => new { tier = tier.Tier.Tier, level = tier.Tier.Level, chance = Percent(tier.Chance) }),
            }),
        });
    }

    [McpServerTool(Name = "mod_pool", ReadOnly = true)]
    [Description("""
        The mods the current item's base can have. Without search only the names: normal mods with their best tier and the summed weight at this item level,
        special mods by source (essences, Alloys, Liquid Emotions, Bone, Blood for Bloodvials) and the number of Vaal implicits.
        With search every tier with its required item level, weight and value range. Weight null means unknown.
        catalysts: Catalyst types that enhance the mod.
        """)]
    public string ModPool(
        [Description("Only mods whose name, text or source contains this, e.g. resistance, Bone or Vaal")] string? search = null,
        [Description("Another base (Sapphire Ring) or class (Ring) instead of the checked item, also Life Flask, Mana Flask or Charm")] string? baseItem = null)
    {
        AffixPool pool;
        var level = HighestModLevel;
        if (data.Game.Flasks.FirstOrDefault(entry => Is(entry.Key, baseItem ?? "")).Value is { } flask)
        {
            pool = flask;
        }
        else
        {
            var (item, _, missingItem) = Load(baseItem, HighestModLevel, false);
            if (item is null)
                return missingItem;
            (pool, level) = (item.Pool, item.Level);
        }

        var specials = pool.Specials.Concat(pool.Liquids ?? []).ToList();
        if (string.IsNullOrWhiteSpace(search))
        {
            return Write(new
            {
                itemLevel = level,
                mods = pool.Mods.Select(mod => (Mod: mod, Tiers: mod.Tiers.Where(tier => tier.Level <= level).ToList())).Where(entry => entry.Tiers.Count > 0)
                    .GroupBy(entry => entry.Mod.Kind).ToDictionary(group => group.Key, group => group.Select(entry => new
                    {
                        entry.Mod.Name,
                        best = entry.Tiers.MinBy(tier => tier.Tier)!.Text,
                        weight = entry.Tiers.Any(tier => tier.Weight is null) ? null : entry.Tiers.Sum(tier => tier.Weight),
                        catalysts = entry.Mod.Tags is { Length: > 0 } tags ? string.Join(", ", tags) : null,
                    })),
                special = specials.GroupBy(mod => mod.Source).ToDictionary(group => group.Key, group => group.Select(mod => mod.Key).Distinct()),
                vaalImplicits = pool.Vaal?.Count,
            });
        }

        bool Matches(params IEnumerable<string> texts) => texts.Any(text => text.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));

        return Write(new
        {
            itemLevel = level,
            mods = pool.Mods.Where(mod => Matches([mod.Name, .. mod.Tiers.Select(tier => tier.Text)])).Select(mod => new
            {
                mod.Kind,
                mod.Name,
                catalysts = mod.Tags is { Length: > 0 } tags ? string.Join(", ", tags) : null,
                tiers = mod.Tiers.Select(tier => new { tier.Tier, tier.Level, tier.Weight, tier.Text }),
            }),
            special = specials.Where(mod => Matches(mod.Name, mod.Text, mod.Source)).Select(mod => new
            {
                mod.Kind,
                mod.Name,
                mod.Source,
                mod.Lord,
                mod.Level,
                mod.Text,
                onRare = mod.OnRare,
            }),
            vaalImplicits = Filled(pool.Vaal?.Where(text => Matches(text, VaalSource)).ToList()),
        });
    }

    [McpServerTool(Name = "prices", ReadOnly = true)]
    [Description("""
        Current Currency Exchange prices in the player's league, e.g. Perfect Exalted Orb or Omen of Dextral Erasure.
        exalted is the value in Exalted Orbs, use it to compare and add up prices in different units.
        sold: units sold in that hour, below 10 the price is unreliable. hoursOld: this price is that much older than asOf.
        """)]
    public string Prices([Description("Exact item names")] string[] items) =>
        Write(new
        {
            asOf = data.Prices.AsOf,
            items = items.Zip(data.Prices.FindTotals(items.Select(name => new[] { name }))).DistinctBy(entry => entry.First)
                .ToDictionary(entry => entry.First, entry =>
                {
                    var price = data.Prices.FindPrice(entry.First);
                    return new
                    {
                        price = Price(entry.Second) ?? "unbekannt",
                        exalted = Round(price?.Exalted),
                        sold = Sales(price?.Sold),
                        hoursOld = HoursOld(price?.Hour, data.Prices.AsOf),
                    };
                }),
        });

    [McpServerTool(Name = "crafting_rules", ReadOnly = true)]
    [Description("Crafting rules of Path of Exile 2: orbs, omens, essences, desecration, the league's Reforging Bench and proven crafting paths.")]
    public string CraftingRules() => ReadRules();

    public static string ReadRules()
    {
        using var stream = typeof(CraftingTools).Assembly.GetManifestResourceStream("crafting-regeln.md")!;
        return new StreamReader(stream).ReadToEnd();
    }

    private sealed record Option(OrbChoice Choice, Outcome Outcome, List<ModOdds> Hits, double? Chance, double? Low, double? Cost, double? Loss)
    {
        public double? PerHit => Chance > 0 ? Cost / Chance : null;
    }

    private string Missing => data.ItemText is null ? NoItem : UnknownItem;

    // Die Namen, die mit dem gesuchten die meisten Wörter teilen
    public static IEnumerable<string> Suggest(IEnumerable<(string Kind, string Name)> known, string wanted)
    {
        var words = wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(word => !word.Equals("to", StringComparison.OrdinalIgnoreCase) && !word.Equals("increased", StringComparison.OrdinalIgnoreCase)).ToList();
        return known.Select(key => (Key: ModKey.Of(key.Kind, key.Name), Shared: words.Count(word => ModKey.Of(key.Kind, key.Name).Contains(word, StringComparison.OrdinalIgnoreCase))))
            .Where(entry => entry.Shared > 0).OrderByDescending(entry => entry.Shared).ThenBy(entry => entry.Key.Length).Take(MostSuggestions).Select(entry => entry.Key);
    }

    // Warum gerade kein Orb diesen Mod bringt
    private static string WhyNot(AffixItem item, string key, int worstTier)
    {
        var mods = item.Pool.Mods.Where(mod => mod.Key == key).ToList();
        var specials = SpecialsOf(item).Where(mod => mod.Key == key).ToList();
        var groups = mods.SelectMany(mod => mod.Groups).Concat(specials.SelectMany(mod => mod.Groups)).ToHashSet();
        if (item.Affixes.FirstOrDefault(affix => affix.Key == key) is { } present)
            return $"Ist schon drauf, aber nur mit Tier {present.Tier}. Dafür muss er zuerst weg.";
        if (item.Affixes.FirstOrDefault(affix => affix.Groups.Any(groups.Contains)) is { } blocking)
            return $"Geht nicht zusammen mit {blocking.Key}.";
        var levels = mods.SelectMany(mod => mod.Tiers.Where(tier => tier.Tier <= worstTier)).Select(tier => tier.Level).Concat(specials.Select(mod => mod.Level)).ToList();
        if (levels.Count > 0 && levels.Min() > item.Level)
            return $"Braucht mindestens Item Level {levels.Min()}.";
        if (mods.Count == 0)
            return $"Kommt nur aus {string.Join(", ", specials.Select(mod => mod.Source).Distinct())}{(item.IsMagic && !specials.Any(mod => mod is { IsEssence: true, OnRare: false }) ? ", und dafür muss das Item Rare sein" : ", das geht auf dem Item so gerade nicht")}.";
        var kind = mods[0].Kind;
        return FreeSlots(item, kind) <= 0 ? $"Kein freier {kind}-Platz, zuerst muss ein {kind} weg." : "Kein Orb bringt ihn auf diesem Item.";
    }

    // Mods, die hier kommen können, deren Gewicht aber niemand kennt
    private static string? Unweighted(Outcome outcome)
    {
        var count = outcome.Mods.Count(mod => mod.Tiers.Any(tier => tier is { IsPossible: true, Chance: null }));
        return count == 0 ? null : $"{count} of {outcome.Mods.Count}";
    }

    public Dictionary<string, double?>? FewSales(IEnumerable<string> items)
    {
        var few = items.Distinct().Select(name => (Name: name, data.Prices.FindPrice(name)?.Sold)).Where(entry => entry.Sold < Kurse.PriceCheck.FewSales)
            .ToDictionary(entry => entry.Name, entry => Sales(entry.Sold));
        return few.Count > 0 ? few : null;
    }

    public static double? Sales(double? sold) => sold is null ? null : Math.Round(sold.Value, sold < 10 ? 1 : 0);

    // AsOf ist das Ende der letzten Stunde, Hour der Anfang
    public static int? HoursOld(DateTimeOffset? hour, DateTimeOffset? asOf) =>
        hour is { } start && asOf is { } end && (int)Math.Round((end - start).TotalHours) - 1 is > 0 and var old ? old : null;

    public static IReadOnlyList<T>? Filled<T>(IReadOnlyList<T>? list) => list is { Count: > 0 } ? list : null;

    // Ohne baseItem das geprüfte Item. Problem ist nur gefüllt, wenn es kein Item gibt.
    public (AffixItem? Item, IReadOnlyList<string> Unwanted, string Problem) Load(string? baseItem, int itemLevel, bool isMagic)
    {
        if (string.IsNullOrWhiteSpace(baseItem))
        {
            var (checkedItem, _, unwanted) = data.LoadItem();
            return (checkedItem, unwanted, Missing);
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
    public Dictionary<string, int> GoalOf(AffixItem item, string? baseItem = null)
    {
        if (!string.IsNullOrWhiteSpace(baseItem))
            return [];
        var keys = KeysOf(item).Select(key => ModKey.Of(key.Kind, key.Name)).ToHashSet();
        return data.Goals.Where(entry => keys.Contains(entry.Key)).ToDictionary();
    }

    public static bool IsMet(ItemAffix affix, string goal, int worstTier) => affix.Key == goal && (affix.Tier is not { } tier || tier <= worstTier);

    public static IEnumerable<object> DescribeGoals(Dictionary<string, int> goals) =>
        goals.Select(goal => new { mod = goal.Key, worstTier = goal.Value == WantedMod.AnyTier ? (int?)null : goal.Value });

    public static IEnumerable<(string Kind, string Name)> KeysOf(AffixItem item) => item.Pool.Mods.Select(mod => (mod.Kind, mod.Name))
        .Concat(SpecialsOf(item).Select(mod => (mod.Kind, mod.Name))).Distinct();

    private static IEnumerable<SpecialMod> SpecialsOf(AffixItem item) => item.Pool.Specials.Concat(item.Pool.Liquids ?? []);

    // details nur für das Item, wie es kopiert wurde
    private static IEnumerable<object> AffixesOf(
        AffixItem item, string kind, Dictionary<string, int> goal, IReadOnlyList<string> unwanted, ItemDetails? details = null) => item.Affixes
        .Select((affix, index) => (Affix: affix, Details: details?.Affixes.ElementAtOrDefault(index)))
        .Where(entry => entry.Affix.Kind == kind)
        .Select(entry => Describe(entry.Affix, entry.Details, goal, unwanted));

    private static object Describe(ItemAffix affix, AffixDetails? details, Dictionary<string, int> goal, IReadOnlyList<string> unwanted) => new
        {
            affix.Name,
            affix.Text,
            affix.Tier,
            affix.Level,
            details?.Tags,
            details?.Boost,
            source = affix.Source,
            isMark = affix.IsMark ? true : (bool?)null,
            isDesecrated = affix.IsDesecrated ? true : (bool?)null,
            isCrafted = affix.IsCrafted ? true : (bool?)null,
            isFractured = affix.IsFractured ? true : (bool?)null,
            isGoal = goal.TryGetValue(affix.Key, out var worstTier) && IsMet(affix, affix.Key, worstTier) ? true : (bool?)null,
            isUnwanted = unwanted.Contains(affix.Key) ? true : (bool?)null,
        };

    private static int FreeSlots(AffixItem item, string kind) =>
        item.SlotsFor(kind, item.IsMagic) - item.Affixes.Count(affix => affix.Kind == kind);

    public static string? Price(Kurse.UnitAmount? amount) => amount is null ? null : $"{amount.Number} {amount.UnitName}";

    private double? Exalted(IEnumerable<string> items)
    {
        var values = items.Select(data.Prices.FindExalted).ToList();
        return values.Any(value => value is null) ? null : Round(values.Sum());
    }

    // "Suffix Cold Resistance T3"
    public static (string Name, int? Tier) SplitTier(string text) => TierPattern().Match(text) is { Success: true } match
        ? (match.Groups["name"].Value, int.Parse(match.Groups["tier"].Value)) : (text.Trim(), null);

    [GeneratedRegex(@"^\s*(?<name>.+?)\s+T(?<tier>\d{1,2})\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex TierPattern();

    // Wie OrbComparison.Change, bei den neuen Mods geht auch ein Tier
    public static (AffixItem Item, string? Problem) Assume(AffixItem item, string[]? removed, string[]? added)
    {
        var wanted = (added ?? []).Select(SplitTier).ToList();
        var (changed, problem) = OrbComparison.Change(item, removed, wanted.Select(entry => entry.Name).ToArray());
        if (problem is not null)
            return (item, problem);
        var affixes = changed.Affixes.ToList();
        foreach (var (name, tier) in wanted.Where(entry => entry.Tier is not null))
        {
            var index = affixes.FindLastIndex(affix => OrbComparison.Matches(affix.Kind, affix.Name, name));
            if (item.Pool.Mods.Where(mod => mod.Key == affixes[index].Key).SelectMany(mod => mod.Tiers).FirstOrDefault(entry => entry.Tier == tier) is not { } exact)
                return (item, $"{name} hat kein T{tier}.");
            if (exact.Level > item.Level)
                return (item, $"{name} T{tier} braucht Item Level {exact.Level}.");
            affixes[index] = affixes[index] with { Tier = exact.Tier, Level = exact.Level, Text = exact.Text };
        }
        return (changed with { Affixes = affixes }, null);
    }

    private static bool IsSame(double? left, double? right) =>
        left is null ? right is null : right is not null && Math.Abs(left.Value - right.Value) < 1e-9;

    public static double? Round(double? value) => value is null ? null : Math.Round(value.Value, 2);

    // Nur wenn sie spürbar unter der Chance liegt, sonst ist der Unterschied kleiner als die Unsicherheit der Gewichte
    private static double? LowOf(double? chance, double? low) => chance > 0 && low < chance * (1 - NotableGap) ? Percent(low) : null;

    private static double? Percent(double? chance) => chance is null ? null : Math.Round(chance.Value * 100, 2);

    private static bool Is(string name, string wanted) => name.Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase);

    public static string Write(object value) => JsonSerializer.Serialize(value, Json);
}
