using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Server;
using Poe2Helper.Affixes;
using Poe2Helper.ItemCheck;

namespace Poe2Helper.Assistant;

internal sealed class PathInput
{
    public string? Name { get; set; }

    public List<PathStepInput>? Steps { get; set; }

    [Description("Goals missing after the last step: stop (default), first (again from step 1, same item) or restart (new start item)")]
    public string? AtEnd { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Others { get; set; }
}

internal sealed class PathStepInput
{
    [Description("As in current_item, for later rarities too: Transmutation, Augmentation, Regal, Alchemy, Fracturing ... No bones. Forgemark and Bloodvial include the one Reforge, for several marks put them in a row")]
    public string? Orb { get; set; }

    public string? Strength { get; set; }

    public string? Omen { get; set; }

    public string? Essence { get; set; }

    [Description("Mod on the start item that Forgemark or Bloodvial replaces (default: any that may go and is no goal) or Fracturing has to lock (default: any goal or mod that must stay)")]
    public string? MarkedMod { get; set; }

    [Description("Default: once. anyGoal: until it brings a missing goal. allGoals: until all goals are there. Both end when the orb no longer works, e.g. no free slot")]
    public string? Repeat { get; set; }

    [Description("The step brought no missing goal: next (default), restart or stop")]
    public string? IfMiss { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Others { get; set; }
}

// Rechner für ganze Wege aus mehreren Schritten
[McpServerToolType]
internal sealed class PathTools(CraftingData data)
{
    private const int MostPaths = 4;
    private const int MostSteps = 10;
    private const int MostGoals = 12;
    private const int AllUses = 3_000_000;
    private const double NotableGap = 0.1;
    private const double NotableLoss = 0.0005;
    private const double RareHit = 0.3;
    private const double AlmostAll = 0.995;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    private readonly CraftingTools _crafting = new(data);

    [McpServerTool(Name = "craft_path", ReadOnly = true)]
    [Description("""
        Plays whole crafting paths to the end and compares them: chance, orbs and cost, also with bad luck.
        A path ends when the goals are on the item or out of reach, or a mod that must stay is lost (lost: how often). Steps that do not work are skipped.
        Costs are Exalted Orbs for the whole path, failures and new start items included. cost50, cost90: it costs at most this in 50 and 90 % of cases.
        perSuccess: averageCost / chance. tries: start items used on average. orbs: average uses, cost of one use.
        Without exact the numbers are samples, plusMinus is their error. estimate: the same if mods without known weight were average, the truth is roughly between both.
        """)]
    public string CraftPaths(
        [Description("1 to 4 paths")] List<PathInput>? paths = null,
        [Description("Names as in mod_pool, with the worst tier that is good enough: Suffix Cold Resistance T3. Default: the player's goal mods")] string[]? goals = null,
        [Description("How many goals are enough. Default: all, or as many as the slots allow")] int? needed = null,
        [Description("Exalted Orbs, adds chanceForBudget")] double? budget = null,
        [Description("Mods on the start item that may get lost, besides isUnwanted")] string[]? mayGo = null,
        [Description("As in compare_orbs")] string[]? removed = null,
        [Description("As in compare_orbs, also with a tier: Prefix Maximum Life T1")] string[]? added = null,
        [Description("As in compare_orbs")] string? baseItem = null,
        [Description("For baseItem")] int itemLevel = CraftingTools.HighestModLevel,
        [Description("For baseItem: Normal, Magic or Rare. Default: Normal, with added Rare")] string? rarity = null,
        [Description("Exalted Orbs for one start item, counts for every try")] double? baseCost = null)
    {
        if (paths is not { Count: > 0 })
            return "paths fehlt: mindestens ein Weg mit steps.";
        if (paths.Count > MostPaths)
            return $"Höchstens {MostPaths} Wege auf einmal.";
        if (budget is <= 0 || baseCost is < 0 || !double.IsFinite(budget ?? 0) || !double.IsFinite(baseCost ?? 0))
            return "budget muss über 0 liegen, baseCost darf nicht negativ sein.";

        var hasBase = !string.IsNullOrWhiteSpace(baseItem);
        var standard = added is { Length: > 0 } ? ItemRarity.Rare : ItemRarity.Normal;
        if (ReadRarity(rarity, standard) is not { } startRarity)
            return $"rarity {rarity} gibt es nicht. Möglich: Normal, Magic, Rare";
        if (!hasBase && rarity is not null)
            return "rarity geht nur zusammen mit baseItem.";
        if (hasBase && itemLevel is < 1 or > 100)
            return "itemLevel muss zwischen 1 und 100 liegen.";
        var (current, unwanted, missingItem) = _crafting.Load(baseItem, itemLevel, startRarity == ItemRarity.Magic);
        if (current is null)
            return missingItem;
        if (hasBase)
            current = current with { Rarity = startRarity };
        var (item, problem) = CraftingTools.Assume(current, removed, added);
        if (problem is not null)
            return problem;
        if (item.Lock is { } reason)
            return reason;
        if (AffixKind.All.Sum(kind => item.SlotsFor(kind, false)) > CraftPath.MostAffixes)
            return "So viele Plätze kann der Rechner nicht.";

        var (goal, goalProblem) = ReadGoals(item, goals, baseItem);
        if (goalProblem is not null)
            return goalProblem;
        foreach (var name in mayGo ?? [])
        {
            if (!item.Affixes.Any(affix => OrbComparison.Matches(affix.Kind, affix.Name, name)))
                return $"{name} aus mayGo ist nicht auf dem Item.";
        }
        bool MayGo(ItemAffix affix) => unwanted.Contains(affix.Key) || (mayGo ?? []).Any(name => OrbComparison.Matches(affix.Kind, affix.Name, name));

        var markedMods = paths.SelectMany(path => path?.Steps ?? []).Select(step => step?.MarkedMod).OfType<string>().ToList();
        var enough = needed ?? MostPossible(item, goal, affix => MayGo(affix) || markedMods.Any(name => OrbComparison.Matches(affix.Kind, affix.Name, name)));
        if (enough < 1 || enough > goal.Count)
            return $"needed muss zwischen 1 und {goal.Count} liegen.";

        var noPrice = new SortedSet<string>(StringComparer.Ordinal);
        var results = paths.Select((path, index) => Prepare(path, $"Weg {index + 1}", item, goal, enough, MayGo, baseCost, hasBase, noPrice)).ToList();
        var start = DateTime.UtcNow;
        var uses = AllUses / (2 * paths.Count);
        Parallel.ForEach(results.Where(entry => entry.Plan is not null), new ParallelOptions { MaxDegreeOfParallelism = 4 }, entry =>
        {
            entry.Result = new CraftPath(entry.Plan!, false).Calculate(uses, start, Limit);
            // Ohne Lücken bei den Gewichten kommt zweimal dasselbe heraus
            if (entry.HasUnknown)
                entry.Estimate = new CraftPath(entry.Plan!, true).Calculate(uses, start, Limit);
        });

        var known = results.SelectMany(entry => entry.Plan?.Steps ?? []).SelectMany(step => step.Choice.Items);
        return CraftingTools.Write(new
        {
            start = new
            {
                item.Base,
                rarity = item.Rarity.ToString(),
                itemLevel = item.Level,
                mods = hasBase || removed is { Length: > 0 } || added is { Length: > 0 } ? CraftingTools.Filled(item.Affixes.Select(affix => affix.Key).ToList()) : null,
            },
            goals = CraftingTools.DescribeGoals(goal),
            needed = enough < goal.Count ? enough : (int?)null,
            paths = results.Select(entry => Describe(entry, budget)),
            noPrice = noPrice.Count > 0 ? noPrice : null,
            fewSales = _crafting.FewSales(known),
            assumed = CraftingTools.Filled(results.Where(entry => entry.Plan is not null).SelectMany(entry => AssumptionsOf(item, entry)).Distinct().ToList()),
        });
    }

    private sealed class Entry
    {
        public string Name { get; init; } = "";
        public string? Problem { get; init; }
        public PathPlan? Plan { get; init; }
        public bool HasUnknown { get; init; }
        public bool HasPrices { get; init; }
        public string? Note { get; init; }
        public PathResult? Result { get; set; }
        public PathResult? Estimate { get; set; }
    }

    private Entry Prepare(
        PathInput? path, string number, AffixItem item, Dictionary<string, int> goals, int needed, Func<ItemAffix, bool> mayGo, double? baseCost, bool hasBase,
        SortedSet<string> noPrice)
    {
        var orbNames = string.Join(", ", path?.Steps?.Select(step => step?.Orb).OfType<string>() ?? []);
        var name = !string.IsNullOrWhiteSpace(path?.Name) ? path.Name.Trim() : orbNames.Length > 0 ? orbNames : number;
        Entry Fail(string problem) => new() { Name = name, Problem = problem };

        if (path?.Steps is not { Count: > 0 and <= MostSteps } inputs)
            return Fail($"Ein Weg braucht 1 bis {MostSteps} steps.");
        if (path.Others is { Count: > 0 } others)
            return Fail($"Unbekannt: {string.Join(", ", others.Keys)}. Ein Weg hat name, steps und atEnd.");
        if (!TryRead(path.AtEnd, PathEnd.Stop, out var atEnd))
            return Fail($"atEnd {path.AtEnd} gibt es nicht. Möglich: stop, first, restart");

        var orbs = CraftingOrbs.PossibleFor(item);
        var steps = new List<PathStep>();
        var hasPrices = true;
        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            var label = $"Schritt {i + 1}: ";
            if (input is null)
                return Fail($"Schritt {i + 1} ist leer.");
            if (input.Others is { Count: > 0 } extra)
                return Fail($"{label}{string.Join(", ", extra.Keys)} gibt es nicht. Ein Schritt hat orb, strength, omen, essence, markedMod, repeat und ifMiss.");
            if (!TryRead(input.Repeat, StepRepeat.Once, out var repeat))
                return Fail($"{label}repeat {input.Repeat} gibt es nicht. Möglich: anyGoal, allGoals");
            if (!TryRead(input.IfMiss, AfterMiss.Next, out var ifMiss))
                return Fail($"{label}ifMiss {input.IfMiss} gibt es nicht. Möglich: next, restart, stop");
            if (StepNames.Read(orbs, input.Orb, input.Strength, input.Omen, null, input.Essence, out var problem) is not { } names)
                return Fail(label + problem);
            var (choices, choiceProblem) = Choose(item, names, input.MarkedMod);
            if (choices.Count == 0)
                return Fail(label + choiceProblem);
            foreach (var choice in choices)
            {
                var prices = choice.Items.Select(part => (Item: part, Price: data.Prices.FindExalted(part))).ToList();
                noPrice.UnionWith(prices.Where(part => part.Price is null).Select(part => part.Item));
                hasPrices &= prices.All(part => part.Price is not null);
                steps.Add(new PathStep(choice, repeat, ifMiss, prices.Sum(part => part.Price ?? 0)));
            }
        }

        var restarts = atEnd == PathEnd.Restart || steps.Any(step => step.IfMiss == AfterMiss.Restart);
        if (restarts && !hasBase && item.Affixes.Count > 0)
            return Fail("restart geht nicht mit einem fertigen Item, das gibt es nur einmal. Dafür baseItem angeben, ein Startwert mit Mods geht über added.");
        if (WhyNever(item, steps, goals, needed) is { } never)
            return Fail(never);

        return new Entry
        {
            Name = name,
            Plan = new PathPlan(item, steps, atEnd, goals, needed, mayGo, baseCost ?? 0),
            HasPrices = hasPrices,
            HasUnknown = steps.Any(step => DrawsFromPool(step.Choice)
                && AffixOdds.DrawableFor(item, 0).Any(entry => entry.Tiers.Any(tier => tier.Weight is null))),
            Note = restarts && baseCost is null ? "Ohne Preis der Start-Items, baseCost fehlt." : null,
        };
    }

    private static bool DrawsFromPool(OrbChoice choice) =>
        choice.Orb.Effect is not (OrbEffect.Remove or OrbEffect.Essence or OrbEffect.Fracture or OrbEffect.Bloodmark)
        && choice is not { Orb.Effect: OrbEffect.Finish, Marked.IsBloodmark: true };

    // Reforge macht aus jedem offenen Mark einen eigenen Schritt
    private static (IReadOnlyList<OrbChoice> Choices, string Problem) Choose(AffixItem item, StepNames names, string? markedMod)
    {
        var (orb, strength, omen, _, essenceName) = names;
        var marked = string.IsNullOrWhiteSpace(markedMod) ? null : item.Affixes.FirstOrDefault(affix => OrbComparison.Matches(affix.Kind, affix.Name, markedMod));
        switch (orb.Effect)
        {
            case OrbEffect.Desecrate:
                return ([], "Welchen Mod ein Knochen bringt, lässt sich nicht rechnen. Den Weg davor und danach getrennt rechnen, den Mod dann mit added.");
            case OrbEffect.Essence:
                if (essenceName is null)
                    return ([], "essence fehlt.");
                var all = CraftingOrbs.MaterialsFor(item with { Rarity = ItemRarity.Magic }, orb)
                    .Concat(CraftingOrbs.MaterialsFor(item with { Rarity = ItemRarity.Rare }, orb)).ToList();
                var found = all.OrderBy(option => !option.Source.Equals(essenceName, StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault(option => option.Source.Contains(essenceName, StringComparison.OrdinalIgnoreCase));
                if (found is null)
                    return ([], $"Essenz {essenceName} geht auf dieser Basis nicht. Möglich: {string.Join(", ", all.Select(option => option.Source).Distinct())}");
                if (found.IsOpenLiquid)
                    return ([], $"{found.Source} bringt einen von zwei Mods, wie oft welchen, ist nicht bekannt.");
                if (found.Level > item.Level)
                    return ([], $"{found.Source} braucht Item Level {found.Level}.");
                if (omen is not null && !found.OnRare)
                    return ([], "Crystallisation-Omen wirken nur auf Rares.");
                return ([new OrbChoice(orb, strength, omen, null, found)], "");
            case OrbEffect.Finish:
                var marks = item.Affixes.Where(affix => affix.IsMark).ToList();
                if (marks.Any(mark => mark.IsBloodmark) && CraftingOrbs.VialsFor(item.Pool.Class).Count > 1)
                    return ([], "Von welchem Bloodvial das offene Mark ist, steht nicht im Item. Ohne das lässt es sich nicht rechnen.");
                return (marks.Select(mark => new OrbChoice(orb, null, null, null, null, mark)).ToList(), "Auf dem Item ist kein offenes Mark.");
            case OrbEffect.Reforge or OrbEffect.Bloodmark or OrbEffect.Fracture when !string.IsNullOrWhiteSpace(markedMod):
                if (marked is null)
                    return ([], $"{markedMod} ist nicht auf dem Start-Item.");
                if (orb.Effect == OrbEffect.Fracture ? marked.IsFractured || marked.IsDesecrated || marked.IsMark : !CraftingOrbs.CanMark(orb, marked))
                    return ([], $"{markedMod} geht dafür nicht.");
                break;
        }
        if (strength is null && orb.Effect is not (OrbEffect.Essence or OrbEffect.Finish))
            return ([], $"{orb.Label} geht mit diesem Item Level nicht.");
        return ([new OrbChoice(orb, strength, omen, null, null, orb.NeedsMarked || orb.Effect == OrbEffect.Fracture ? marked : null)], "");
    }

    // Wie viele Ziele neben den Mods, die bleiben, Platz haben
    private static int MostPossible(AffixItem item, Dictionary<string, int> goals, Func<ItemAffix, bool> canGo) =>
        Math.Max(1, AffixKind.All.Sum(kind => Math.Clamp(
            item.SlotsFor(kind, false) - item.Affixes.Count(affix => affix.Kind == kind && !affix.IsMark && !goals.ContainsKey(affix.Key) && !canGo(affix)),
            0, goals.Keys.Count(key => key.StartsWith(kind, StringComparison.Ordinal)))));

    // Was schon vor dem Rechnen feststeht
    private static string? WhyNever(AffixItem item, List<PathStep> steps, Dictionary<string, int> goals, int needed)
    {
        var brought = steps.Select(step => step.Choice.Essence?.Key).OfType<string>().ToHashSet();
        if (steps.Any(step => step.Choice.Orb.Effect == OrbEffect.Bloodmark || step.Choice.Marked is { IsBloodmark: true }))
            brought.UnionWith(item.Pool.Specials.Where(mod => mod.Source == SpecialMod.BloodSource).Select(mod => mod.Key));
        brought.UnionWith(item.Affixes.Where(affix => goals.TryGetValue(affix.Key, out var worst) && CraftingTools.IsMet(affix, affix.Key, worst)).Select(affix => affix.Key));

        var pools = steps.Where(step => DrawsFromPool(step.Choice)).Select(step => AffixOdds.DrawableFor(item, step.Choice.Strength?.MinLevel ?? 0)).ToList();
        if (pools.Count > 0 && pools[0].All(entry => entry.Tiers.All(tier => tier.Weight is null)))
            return $"Für {item.Base} ({item.Pool.Class}) sind keine Gewichte bekannt. Wege mit zufälligen Mods lassen sich hier nicht rechnen.";

        List<string> unweighted = [], missing = [];
        foreach (var (key, worst) in goals.Where(goal => !brought.Contains(goal.Key)))
        {
            var tiers = pools.SelectMany(pool => pool.Where(entry => entry.Mod.Key == key).SelectMany(entry => entry.Tiers)).Where(tier => tier.Tier <= worst).ToList();
            if (tiers.Count == 0)
                missing.Add(key);
            else if (tiers.All(tier => tier.Weight is null))
                unweighted.Add(key);
        }
        if (goals.Count - missing.Count < needed)
            return $"Kein Schritt kann das bringen: {string.Join(", ", missing)}. Mod, Tier oder Item Level passt nicht, oder er kommt nur aus einer Essenz.";
        if (unweighted.Count > 0)
            return $"Kein Gewicht bekannt: {string.Join(", ", unweighted)}. Damit lässt sich der Weg nicht rechnen.";
        return null;
    }

    private object Describe(Entry entry, double? budget)
    {
        if (entry.Result is not { } result)
            return new { entry.Name, problem = entry.Problem };
        if (result.Chance == 0)
        {
            return new
            {
                entry.Name, chance = 0, lost = result.Lost > NotableLoss ? Percent(result.Lost) : null,
                note = result.Lost > AlmostAll ? "Jedes Mal geht vorher ein Mod verloren, der bleiben soll. Darf er weg, gehört er in mayGo."
                    : result.Runs is { } runs ? $"In {runs} Versuchen kein Erfolg."
                    : "Mit diesen Schritten nicht erreichbar, z. B. weil kein Platz frei wird oder Mods sich ausschließen.",
            };
        }
        var isReached = result.Uses.All(uses => uses == 0);
        var hasCosts = entry.HasPrices && double.IsFinite(result.AverageCost);
        var isRare = IsRough(result, hasCosts);
        var isEstimated = entry.Estimate is { } estimate && !IsRough(estimate, hasCosts)
            && (IsFar(estimate.Chance, result.Chance) || IsFar(estimate.AverageCost, result.AverageCost));
        return new
        {
            entry.Name,
            exact = result.Runs is null ? true : (bool?)null,
            samples = result.Runs,
            chance = Percent(result.Chance),
            plusMinus = result.Runs is null || !double.IsFinite(result.ChanceError) || result.ChanceError < NotableLoss ? null : Percent(result.ChanceError),
            chanceForBudget = budget is { } limit && hasCosts ? Percent(result.Costs.ChanceFor(limit)) : null,
            lost = result.Lost > NotableLoss ? Percent(result.Lost) : null,
            tries = result.Tries > 1 && double.IsFinite(result.Tries) ? Significant(result.Tries) : null,
            averageCost = hasCosts ? Significant(result.AverageCost) : null,
            averageCostPlusMinus = hasCosts && result.CostError > NotableLoss * result.AverageCost && double.IsFinite(result.CostError) ? Significant(result.CostError) : null,
            cost50 = hasCosts ? Significant(result.Costs.Within(0.5)) : null,
            cost90 = hasCosts ? Significant(result.Costs.Within(0.9)) : null,
            perSuccess = hasCosts && result.Chance is > 0 and < AlmostAll ? Significant(result.AverageCost / result.Chance) : null,
            orbs = entry.Plan!.Steps.Zip(result.Uses).Where(step => double.IsFinite(step.Second)).Select(step => new
            {
                step = NameOf(step.First.Choice), uses = Significant(step.Second), cost = CraftingTools.Price(data.Prices.FindTotals([step.First.Choice.Items])[0]),
            }),
            estimate = isEstimated ? new
            {
                chance = Percent(entry.Estimate!.Chance),
                chanceForBudget = budget is { } most && hasCosts ? Percent(entry.Estimate.Costs.ChanceFor(most)) : null,
                averageCost = hasCosts ? Significant(entry.Estimate.AverageCost) : null,
                cost50 = hasCosts ? Significant(entry.Estimate.Costs.Within(0.5)) : null,
                cost90 = hasCosts ? Significant(entry.Estimate.Costs.Within(0.9)) : null,
            } : null,
            note = isReached ? "Die Ziele sind schon auf dem Item."
                : result.CutOff > NotableLoss ? $"{Percent(result.CutOff)} % der Versuche kamen auch nach {CraftPath.MostUses} Orbs zu keinem Ende, die Kosten sind deshalb zu niedrig."
                : isRare ? "Klappt so selten, dass die Zahlen nur grob stimmen."
                : entry.Note,
        };
    }

    private static string NameOf(OrbChoice choice) => string.Join(" + ", new[]
    {
        choice.Strength?.Item ?? choice.Essence?.Source ?? choice.Orb.Label, choice.Omen?.Item, choice.Marked is { IsMark: false } marked ? marked.Name : null,
    }.OfType<string>());

    // Nur, was für diese Schritte gilt und nicht belegt ist
    private static IEnumerable<string> AssumptionsOf(AffixItem item, Entry entry)
    {
        var steps = entry.Plan!.Steps;
        bool Has(OrbEffect effect) => steps.Any(step => step.Choice.Orb.Effect == effect);
        if (item.Pool.Class == "Jewel")
            yield return "Juwelen haben 2 Prefixe und 2 Suffixe.";
        if (Has(OrbEffect.Swap))
            yield return "Chaos Orb: Der neue Mod kann auf jede freie Seite.";
        if (steps.Any(step => step.Choice is { Orb.Effect: OrbEffect.Essence, Essence.OnRare: true }))
            yield return steps.Any(step => step.Choice.Orb.Effect == OrbEffect.Essence && step.Choice.Omen is null)
                ? "Essenz oder Alloy auf Rare: Ohne Omen kann jeder Mod weggehen, bei voller Seite nur einer davon. Mit einem Crafted Mod auf dem Item wird der Schritt übersprungen."
                : "Essenz oder Alloy: Mit einem Crafted Mod auf dem Item wird der Schritt übersprungen.";
        if (Has(OrbEffect.Recreate))
            yield return "Alchemy: vier Züge nacheinander aus allen freien Plätzen.";
        if (Has(OrbEffect.Fracture))
            yield return "Fracturing Orb: alle passenden Mods gleich wahrscheinlich.";
        if (steps.Any(step => step.Choice is { Orb.Effect: OrbEffect.Fracture, Marked: null }))
            yield return "Fracturing Orb ohne markedMod: Jeder Mod zählt als Treffer, der bleiben soll oder ein Ziel ist.";
        if (Has(OrbEffect.Bloodmark))
            yield return "Bloodvial: alle seine Mods gleich wahrscheinlich.";
        if (steps.Count(step => step.Choice.Orb.NeedsMarked) > 1)
            yield return "Mehrere Marks werden nacheinander gerechnet, am Bench kommen alle zugleich.";
        if (steps.Any(step => DrawsFromPool(step.Choice) && step.Choice.Strength is { MinLevel: > 0 and var level }
            && item.Pool.Mods.Any(mod => mod.Tiers.Any(tier => tier.Level <= item.Level) && !mod.Tiers.Any(tier => tier.Level <= item.Level && tier.Level >= level))))
            yield return "Greater und Perfect: Mods ohne Tier ab dem Mindestlevel kommen mit ihrem höchsten Tier.";
    }

    // Namen mit Tier, etwa "Suffix Cold Resistance T3". Ohne goals gelten die Wünsche des Spielers.
    private (Dictionary<string, int> Goals, string? Problem) ReadGoals(AffixItem item, string[]? goals, string? baseItem)
    {
        if (goals is not { Length: > 0 })
        {
            var wanted = _crafting.GoalOf(item, baseItem);
            return (wanted, wanted.Count == 0 ? "goals fehlt, und der Spieler hat keine Mods gewählt." : wanted.Count > MostGoals ? $"Höchstens {MostGoals} goals." : null);
        }
        var known = CraftingTools.KeysOf(item).ToList();
        var result = new Dictionary<string, int>();
        foreach (var goal in goals)
        {
            var (name, tier) = CraftingTools.SplitTier(goal);
            var keys = known.Where(key => OrbComparison.Matches(key.Kind, key.Name, name)).Select(key => ModKey.Of(key.Kind, key.Name)).ToList();
            if (keys.Count == 0)
            {
                var similar = CraftingTools.Suggest(known, name).ToList();
                return (result, $"{name} gibt es auf dieser Basis nicht.{(similar.Count > 0 ? $" Ähnlich: {string.Join(", ", similar)}" : " Namen aus mod_pool nehmen.")}");
            }
            if (keys.Count > 1)
                return (result, $"{name} gibt es als Prefix und Suffix, bitte die Seite davor schreiben.");
            var best = item.Pool.Mods.Where(mod => mod.Key == keys[0]).SelectMany(mod => mod.Tiers).ToList();
            if (tier is { } worst && best.Count > 0 && !best.Any(entry => entry.Tier <= worst && entry.Level <= item.Level))
                return (result, $"{name} T{worst} geht mit Item Level {item.Level} nicht, möglich ist höchstens T{best.Where(entry => entry.Level <= item.Level).Select(entry => entry.Tier).DefaultIfEmpty(0).Min()}.");
            result[keys[0]] = tier ?? WantedMod.AnyTier;
        }
        return result.Count > MostGoals ? (result, $"Höchstens {MostGoals} goals.") : (result, null);
    }

    private static ItemRarity? ReadRarity(string? rarity, ItemRarity standard) => rarity?.Trim().ToLowerInvariant() switch
    {
        null or "" => standard,
        "normal" => ItemRarity.Normal,
        "magic" => ItemRarity.Magic,
        "rare" => ItemRarity.Rare,
        _ => null,
    };

    private static bool TryRead<T>(string? text, T standard, out T value) where T : struct, Enum
    {
        value = standard;
        return string.IsNullOrWhiteSpace(text) || !char.IsAsciiDigit(text.Trim()[0]) && Enum.TryParse(text.Trim(), true, out value);
    }

    // Zu wenige Treffer in der Stichprobe
    private static bool IsRough(PathResult result, bool hasCosts) => result.Runs is not null
        && (result.Chance == 0 || result.ChanceError > RareHit * result.Chance || hasCosts && result.CostError > RareHit * result.AverageCost);

    private static bool IsFar(double value, double other) => Math.Abs(value - other) > NotableGap * Math.Abs(other);

    // Seltene Treffer brauchen mehr Stellen als zwei
    private static double? Percent(double chance) => Math.Abs(chance) is > 0 and < 0.01 ? Significant(chance * 100) : Math.Round(chance * 100, 1);

    private static double? Significant(double? value) => value is not { } number || !double.IsFinite(number) ? null
        : number == 0 ? 0 : Math.Round(number, Math.Clamp(2 - (int)Math.Floor(Math.Log10(Math.Abs(number))), 0, 10));
}
