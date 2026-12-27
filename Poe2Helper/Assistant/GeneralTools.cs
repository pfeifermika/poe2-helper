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
    private const string NoRates = "Noch keine Kurse gespeichert. Die App muss einmal gelaufen sein.";
    private const string NoNinja = "poe.ninja antwortet gerade nicht. Der Verlauf ist unbekannt.";

    [McpServerTool(Name = "market", ReadOnly = true)]
    [Description("""
        Search and list current prices in the player's league: all Currency Exchange items and all uniques.
        exalted is the value in Exalted Orbs, use it to compare. traded is the value traded in the last hour, in Exalted Orbs.
        listings: only for uniques, few listings mean an unreliable price. Rare and Magic items have no market price here.
        """)]
    public string Market(
        [Description("Words from the item name or the base type of a unique, e.g. omen erasure")] string? search = null,
        [Description("One of categories in the result, e.g. Currency, Ritual or Uniques")] string? category = null,
        [Description("price (highest first), cheap (lowest first) or traded (most traded first)")] string sort = "price",
        [Description("How many items, at most 100")] int limit = 30)
    {
        var market = data.Market;
        if (market.Rates is not { } rates)
            return NoRates;

        var list = new ItemList(rates, market.Catalog, market.Uniques?.Prices);
        var found = list.Categories
            .Where(entry => string.IsNullOrWhiteSpace(category) || entry.Category.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase))
            .SelectMany(entry => entry.Items)
            .Where(item => ContainsAll($"{item.Name} {item.Unique?.BaseType}", search))
            .ToList();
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
            categories = list.Categories.Select(entry => entry.Category),
            found = found.Count,
            items = sorted.Take(Math.Clamp(limit, 1, MostRows)).Select(item =>
            {
                var unit = list.UnitFor(item, 1);
                return new
                {
                    item.Name,
                    baseType = item.Unique?.BaseType,
                    item.Category,
                    price = $"{NumberText.Rate(list.Rate(item, unit))} {unit.Name}",
                    exalted = Significant(item.Price.Exalted),
                    traded = item.Unique is null ? Significant(item.Price.Traded) : null,
                    listings = item.Unique?.Listings,
                };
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
        var market = data.Market;
        if (market.Rates is not { } rates)
            return NoRates;

        var list = new ItemList(rates, market.Catalog, market.Uniques?.Prices);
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
        Finds a mod on all item bases: which item classes can have it, its best tier and the item level for it.
        source: null for normal mods, otherwise an essence, an Alloy, Bone (desecrated) or Blood (Bloodvial).
        For all tiers and weights of one base use mod_pool with baseItem.
        """)]
    public string FindMods(
        [Description("Words from the mod, e.g. spirit or increased movement speed")] string search,
        [Description("Only this item class, e.g. Ring")] string? itemClass = null)
    {
        var pools = data.Catalog.Pools
            .Where(entry => string.IsNullOrWhiteSpace(itemClass) || entry.Value.Class.Equals(itemClass.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (pools.Count == 0)
            return $"Klasse {itemClass} gibt es nicht. Möglich: {string.Join(", ", data.Catalog.Pools.Values.Select(pool => pool.Class).Distinct())}";

        var severalPools = data.Catalog.Pools.Values.GroupBy(pool => pool.Class).Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        var found = pools.SelectMany(entry => ModsOf(entry.Value).Select(mod => (Mod: mod,
                Place: severalPools.Contains(entry.Value.Class) ? $"{entry.Value.Class} ({entry.Key})" : entry.Value.Class)))
            .Where(entry => ContainsAll($"{entry.Mod.Name} {entry.Mod.Text}", search))
            .GroupBy(entry => entry.Mod, entry => entry.Place)
            .ToList();
        return CraftingTools.Write(new
        {
            found = found.Count,
            mods = found.Take(MostRows).Select(group => new
            {
                group.Key.Kind,
                group.Key.Name,
                bestTier = group.Key.Text,
                itemLevel = group.Key.Level,
                group.Key.Source,
                group.Key.Lord,
                items = group.Distinct(),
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
        .Concat(pool.Specials.Select(mod => new FoundMod(mod.Kind, mod.Name, mod.Text, mod.Level, mod.Source, mod.Lord)));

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
