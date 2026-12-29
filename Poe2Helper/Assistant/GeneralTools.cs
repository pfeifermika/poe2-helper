using System.ComponentModel;
using System.Net.Http;
using System.Text.Json;
using ModelContextProtocol.Server;
using Poe2Helper.Affixes;
using Poe2Helper.Genesis;
using Poe2Helper.Kurse;

namespace Poe2Helper.Assistant;

// Werkzeuge für Fragen, die sich nicht um ein bestimmtes Item drehen
[McpServerToolType]
internal sealed class GeneralTools(CraftingData data)
{
    private const int MostRows = 100;
    private const int MostHistories = 5;
    private const int MostMods = 25;
    private const int MostNames = 6;
    private const string TabletCategory = "Tablets";
    private const string NoRates = "Noch keine Kurse gespeichert. Die App muss einmal gelaufen sein.";
    private const string NoNinja = "poe.ninja antwortet gerade nicht. Der Verlauf ist unbekannt.";

    [McpServerTool(Name = "market", ReadOnly = true)]
    [Description("""
        Search and list current prices in the player's league: all Currency Exchange items, all uniques, and Tablets by rarity.
        exalted is the value in Exalted Orbs, use it to compare. sold: units sold in that hour, below 10 the price is unreliable.
        hoursOld: this price is that much older than asOf. listings: for uniques and Tablets, few listings mean an unreliable price.
        A Tablet price is for that rarity with any mods. Other Rare and Magic items have no market price here.
        """)]
    public string Market(
        [Description("Words from the item name or the base type of a unique, e.g. omen erasure")] string? search = null,
        [Description("One of categories in the result, e.g. Currency, Ritual, Uniques or Tablets")] string? category = null,
        [Description("price (highest first), cheap (lowest first) or traded (most traded first)")] string sort = "price",
        [Description("How many items, at most 100")] int limit = 30)
    {
        if (data.Market.Items is not { Rates: var rates } list)
            return NoRates;

        var found = list.Categories
            .Where(entry => string.IsNullOrWhiteSpace(category) || entry.Category.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase))
            .SelectMany(entry => entry.Items)
            .Where(item => ContainsAll($"{item.Name} {item.Unique?.BaseType}", search))
            .ToList();
        if (data.Market.Uniques?.Tablets is { } tablets && (string.IsNullOrWhiteSpace(category) || category.Trim().Equals(TabletCategory, StringComparison.OrdinalIgnoreCase)))
        {
            // Tablets stehen nicht in der Liste, weil sie sonst auf der Seite „Kurse“ unter den Uniques auftauchten
            var divine = rates.Prices[Orbs.Divine];
            found.AddRange(tablets.Where(tablet => ContainsAll($"{tablet.Rarity} {tablet.Name} {TabletCategory}", search))
                .Select(tablet => new ExchangeItem("", $"{tablet.Name} ({tablet.Rarity})", TabletCategory, null, new Price(tablet.Divine * divine.Exalted, 0, divine.Hour),
                    new UniquePrice(tablet.Name, "", tablet.Divine, tablet.Listings))));
        }
        var sorted = sort switch
        {
            "cheap" => found.OrderBy(item => item.Price.Exalted),
            "traded" => found.OrderByDescending(item => item.Price.Traded),
            _ => found.OrderByDescending(item => item.Price.Exalted),
        };
        return CraftingTools.Write(new
        {
            league = rates.League,
            asOf = rates.AsOf,
            exaltedPerDivine = CraftingTools.Round(rates.Rate(Orbs.Divine, Orbs.Exalted)),
            chaosPerDivine = CraftingTools.Round(rates.ChaosPerDivine),
            categories = list.Categories.Select(entry => entry.Category).Append(TabletCategory),
            found = found.Count,
            items = sorted.Take(Math.Clamp(limit, 1, MostRows)).Select(item =>
            {
                var unit = list.Find(rates.UnitFor(item.Id, item.Price.Exalted))!;
                return new
                {
                    item.Name,
                    baseType = item.Unique?.BaseType is { Length: > 0 } baseType ? baseType : null,
                    item.Category,
                    price = $"{NumberText.Rate(list.Rate(item, unit))} {unit.Name}",
                    exalted = Significant(item.Price.Exalted),
                    sold = item.Unique is null ? CraftingTools.Sales(item.Price.Sold) : null,
                    hoursOld = item.Unique is null ? CraftingTools.HoursOld(item.Price.Hour, rates.AsOf) : null,
                    listings = item.Unique?.Listings,
                };
            }),
        });
    }

    [McpServerTool(Name = "uniques", ReadOnly = true)]
    [Description("""
        Uniques of Path of Exile 2 with implicits, mods and price, searched by name, base type or mod text. Use it for questions like
        "what does it do" or "which unique has this mod". (optional): poe.ninja marks the mod so, probably not every copy has it.
        """)]
    public string Uniques(
        [Description("Words that all have to be in name, base type or mods, e.g. ring chaos resistance")] string search,
        [Description("How many uniques")] int limit = 6)
    {
        if (data.Market.Items is not { Rates: var rates } || data.Market.Uniques is not { Prices: var prices })
            return NoRates;
        if (!prices.Any(unique => unique.Mods is not null))
            return "Noch keine Mods gespeichert. Die App lädt sie mit den nächsten Preisen, spätestens nach einer Stunde.";

        var found = prices.Where(unique => ContainsAll(string.Join('\n', [unique.Name, unique.BaseType, .. unique.Implicits ?? [], .. unique.Mods ?? []]), search))
            .OrderByDescending(unique => ContainsAll(unique.Name, search)).ThenByDescending(unique => unique.Divine).ToList();
        return CraftingTools.Write(new
        {
            found = found.Count,
            uniques = found.Take(Math.Clamp(limit, 1, MostRows)).Select(unique => new
            {
                unique.Name,
                unique.BaseType,
                exalted = Significant(unique.Divine * rates.Rate(Orbs.Divine, Orbs.Exalted)),
                divine = unique.Divine >= 1 ? Significant(unique.Divine) : null,
                unique.Listings,
                implicits = CraftingTools.Filled(unique.Implicits),
                unique.Mods,
            }),
        });
    }

    [McpServerTool(Name = "augments", ReadOnly = true)]
    [Description("""
        Runes, Soul Cores, Idols and other augments for sockets: what they do in which slot, required level, limit and price (fewSales: unreliable).
        Use it for questions like "which rune for my boots". bonded: extra effect only for a Shaman with Wisdom of the Maji.
        """)]
    public string Augments(
        [Description("Words from the name or the effect, e.g. fire resistance")] string? search = null,
        [Description("Only effects in this item class, e.g. Boots, Wand or Bow")] string? itemClass = null,
        [Description("Also bonded effects")] bool withBonded = false,
        [Description("How many")] int limit = 15)
    {
        var found = data.Game.Augments.Select(augment => (Augment: augment, Effects: augment.Effects
                .Where(effect => string.IsNullOrWhiteSpace(itemClass) || AugmentSlots.Fits(effect.Slot, itemClass))
                .Where(effect => effect.Text.Length > 0 || withBonded && effect.Bonded is not null)
                .Where(effect => ContainsAll($"{augment.Name} {augment.Type} {effect.Text} {(withBonded ? effect.Bonded : "")}", search)).ToList()))
            .Where(entry => entry.Effects.Count > 0)
            .OrderByDescending(entry => ContainsAll(entry.Augment.Name, search)).ThenByDescending(entry => entry.Augment.Level ?? 0).ToList();
        return CraftingTools.Write(new
        {
            found = found.Count,
            augments = found.Take(Math.Clamp(limit, 1, MostRows)).Select(entry => new
            {
                entry.Augment.Name,
                entry.Augment.Type,
                entry.Augment.Level,
                entry.Augment.Limit,
                exalted = Significant(data.Prices.FindExalted(entry.Augment.Name)),
                fewSales = data.Prices.FindPrice(entry.Augment.Name)?.Sold < PriceCheck.FewSales ? true : (bool?)null,
                effects = entry.Effects.Select(effect => new { effect.Slot, text = effect.Text.Length > 0 ? effect.Text : null, bonded = withBonded ? effect.Bonded : null }),
            }),
        });
    }

    [McpServerTool(Name = "game_text", ReadOnly = true)]
    [Description("""
        The game's own texts: rules and keywords (Fractured Modifiers, Quality, Freeze, Abysses ...) and the descriptions of currency, omens, essences,
        bones and Liquid Emotions. Use it before the web when the question is how a mechanic works or what an item does.
        Which mod an essence brings is in find_mods, runes are in augments.
        """)]
    public string GameTexts(
        [Description("Words from the name or the text, e.g. omen of light")] string search,
        [Description("How many texts")] int limit = 5)
    {
        var found = data.Game.Texts.Where(text => text.Names.Any(name => ContainsAll($"{name} {text.Text}", search)))
            .OrderBy(text => text.Names.Any(name => name.Equals(search.Trim(), StringComparison.OrdinalIgnoreCase)) ? 0
                : text.Names.Any(name => ContainsAll(name, search)) ? 1 : 2)
            .ThenBy(text => text.Names.Min(name => name.Length)).ToList();
        return CraftingTools.Write(new
        {
            found = found.Count,
            texts = found.Take(Math.Clamp(limit, 1, MostRows)).Select(text => new
            {
                names = text.Names.OrderByDescending(name => ContainsAll(name, search)).Take(MostNames),
                others = text.Names.Length > MostNames ? text.Names.Length - MostNames : (int?)null,
                text.Kind,
                text.Text,
            }),
        });
    }

    [McpServerTool(Name = "price_history", ReadOnly = true)]
    [Description("""
        Price per day from poe.ninja: Currency Exchange items since the league started, uniques for the last 7 days.
        prices: value of one item in each unit (divine, exalted, chaos). traded: value traded that day, in Divine Orbs in most leagues.
        The numbers can differ a little from market, which uses the hourly rates from GGG.
        """)]
    public async Task<string> PriceHistory(
        [Description("Exact item names as in market, at most 5. For uniques with several base types: Name|Base Type")] string[] items,
        CancellationToken token)
    {
        if (data.Market.Items is not { Rates: var rates } list)
            return NoRates;

        var all = list.Categories.SelectMany(entry => entry.Items).ToList();
        var results = new List<object>();
        foreach (var name in items.Take(MostHistories))
        {
            var wanted = name.Trim();
            var item = all.FirstOrDefault(known => known.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(known => known.Id.Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (item is null)
            {
                results.Add(new { name, problem = "Unbekannt, den genauen Namen liefert market." });
                continue;
            }
            var (days, problem) = await TryAsync(() => NinjaHistory.LoadDaysAsync(item, rates.League, token), token);
            results.Add(new
            {
                item.Name,
                baseType = item.Unique?.BaseType,
                problem = problem ?? (days is { Count: > 0 } ? null : "Kein Verlauf vorhanden."),
                days = days?.Select(day => new
                {
                    day = day.Day.ToString("yyyy-MM-dd"),
                    prices = day.Prices.ToDictionary(price => price.Key, price => Significant(price.Value)),
                    traded = Significant(day.Traded),
                    day.Listings,
                }),
            });
        }
        return CraftingTools.Write(new { league = rates.League, items = results });
    }

    [McpServerTool(Name = "price_trends", ReadOnly = true)]
    [Description("""
        What rose or fell the most within 7 days in one category, from poe.ninja. change is in percent, measured in the given unit.
        Items with little traded or few listings jump around by chance.
        """)]
    public async Task<string> PriceTrends(
        [Description("""
            A category from market except Uniques and Sonstiges. For uniques one of: UniqueWeapons, UniqueArmours, UniqueAccessories,
            UniqueFlasks, UniqueCharms, UniqueJewels, UniqueSanctumRelics, UniqueTablets
            """)] string category,
        CancellationToken token,
        [Description("How many risers and how many fallers")] int limit = 10)
    {
        if (NinjaHistory.TypeOf(category.Trim()) is not { } type)
            return $"Kategorie {category} gibt es nicht. Möglich: {string.Join(", ", CatalogSource.Categories.Where(name => name != Catalog.OtherCategory).Concat(UniqueSource.Types))}";
        if (data.Market.League is not { } league)
            return NoRates;

        var (trends, problem) = await TryAsync(() => NinjaHistory.LoadTrendsAsync(type, league, token), token);
        if (trends is null)
            return problem!;
        var count = Math.Clamp(limit, 1, MostRows);
        var known = trends.Where(trend => trend.Change is not null).ToList();
        return CraftingTools.Write(new
        {
            league,
            unit = trends.FirstOrDefault()?.Unit,
            risers = known.Where(trend => trend.Change > 0).OrderByDescending(trend => trend.Change).Take(count).Select(Row),
            fallers = known.Where(trend => trend.Change < 0).OrderBy(trend => trend.Change).Take(count).Select(Row),
        });

        static object Row(Trend trend) => new
        {
            trend.Name,
            trend.BaseType,
            price = Significant(trend.Price),
            change = CraftingTools.Round(trend.Change),
            traded = Significant(trend.Traded),
            trend.Listings,
        };
    }

    [McpServerTool(Name = "find_mods", ReadOnly = true)]
    [Description("""
        Finds a mod on all item bases, Flasks and Charms: which item classes can have it, its best tier and the item level for it. Best matches first.
        source: null for normal mods, otherwise an essence, an Alloy, a Liquid Emotion, Bone (desecrated), Blood (Bloodvial) or Vaal (implicit from a Vaal Orb).
        For all tiers and weights of one base use mod_pool with baseItem.
        """)]
    public string FindMods(
        [Description("Words from the mod, e.g. spirit or increased movement speed")] string search,
        [Description("Only this item class, e.g. Ring")] string? itemClass = null)
    {
        var all = data.Catalog.Pools.Concat(data.Game.Flasks).ToList();
        var pools = all
            .Where(entry => string.IsNullOrWhiteSpace(itemClass) || entry.Value.Class.Equals(itemClass.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (pools.Count == 0)
            return $"Klasse {itemClass} gibt es nicht. Möglich: {string.Join(", ", all.Select(entry => entry.Value.Class).Distinct())}";

        var poolCounts = all.GroupBy(entry => entry.Value.Class).ToDictionary(group => group.Key, group => group.Count());
        var found = pools.SelectMany(entry => ModsOf(entry.Value).Select(mod => (Mod: mod, entry.Value.Class, Base: entry.Key)))
            .Where(entry => ContainsAll($"{entry.Mod.Name} {entry.Mod.Text}", search))
            .GroupBy(entry => entry.Mod, entry => (entry.Class, entry.Base))
            .OrderBy(group => RankOf(group.Key, search.Trim())).ThenBy(group => group.Key.Source is not null).ThenByDescending(group => group.Count())
            .ThenBy(group => group.Key.Name.Length)
            .ToList();
        return CraftingTools.Write(new
        {
            found = found.Count,
            mods = found.Take(MostMods).Select(group => new
            {
                group.Key.Kind,
                group.Key.Name,
                bestTier = group.Key.Text,
                itemLevel = group.Key.Level,
                group.Key.Source,
                group.Key.Lord,
                // Bei Rüstung und Stäben hängt der Pool von der Basis ab, genannt wird sie nur, wenn der Mod nicht überall geht
                items = group.Distinct().GroupBy(place => place.Class).SelectMany(places => places.Count() == poolCounts[places.Key]
                    ? [places.Key] : places.Select(place => $"{place.Class} ({place.Base})")),
            }),
        });
    }

    [McpServerTool(Name = "genesis_plans", ReadOnly = true)]
    [Description("The app's setups for the Genesis Tree. Without name: the list of setups. With name: its points in order.")]
    public string GenesisPlans([Description("Name of a setup")] string? name = null)
    {
        var plans = GenesisPlan.LoadAll();
        if (plans.FirstOrDefault(plan => plan.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase)) is not { } chosen)
            return CraftingTools.Write(plans.Select(plan => new { plan.Name, start = plan.Start.Name, points = plan.Points.Count }));
        return CraftingTools.Write(new
        {
            chosen.Name,
            start = chosen.Start.Name,
            extra = chosen.ExtraTitle,
            points = chosen.Points.OrderBy(point => point.Number).Select(point => new
            {
                point.Number,
                point.Name,
                point.Effect,
                point.Choice,
                isExtra = point.IsExtra ? true : (bool?)null,
            }),
        });
    }

    private sealed record FoundMod(string Kind, string Name, string Text, int Level, string? Source, string? Lord);

    private static IEnumerable<FoundMod> ModsOf(AffixPool pool) => pool.Mods
        .Where(mod => mod.Tiers.Count > 0)
        .Select(mod => (Mod: mod, Best: mod.Tiers.MinBy(tier => tier.Tier)!))
        .Select(entry => new FoundMod(entry.Mod.Kind, entry.Mod.Name, entry.Best.Text, entry.Best.Level, null, null))
        .Concat(pool.Specials.Concat(pool.Liquids ?? []).Select(mod => new FoundMod(mod.Kind, mod.Name, mod.Text, mod.Level, mod.Source, mod.Lord)))
        .Concat((pool.Vaal ?? []).Select(text => new FoundMod("Implicit", text, text, 1, "Vaal", null)));

    // Genauer Name, dann der Name mit allen Wörtern, dann nur der Text
    private static int RankOf(FoundMod mod, string search) =>
        mod.Name.Equals(search, StringComparison.OrdinalIgnoreCase) ? 0
        : mod.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ? 1
        : ContainsAll(mod.Name, search) ? 2 : 3;

    private static bool ContainsAll(string text, string? search) => (search ?? "")
        .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    // Billige Items kosten weit unter 0,01 Divine, feste Nachkommastellen würden daraus 0 machen
    private static double? Significant(double? value) =>
        value is not { } number ? null
        : number == 0 ? 0
        : Math.Round(number, Math.Clamp(3 - (int)Math.Floor(Math.Log10(Math.Abs(number))), 0, 10));

    private static async Task<(IReadOnlyList<T>? Result, string? Problem)> TryAsync<T>(Func<Task<IReadOnlyList<T>>> load, CancellationToken token)
    {
        try
        {
            return (await load(), null);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !token.IsCancellationRequested)
        {
            return (null, NoNinja);
        }
    }
}
