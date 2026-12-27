using System.Globalization;
using System.Text.RegularExpressions;

namespace Poe2Helper.Kurse;

internal sealed record ExchangeItem(string Id, string Name, string Category, string? Image, Price Price, UniquePrice? Unique = null);

internal sealed record Query(double Amount, string Text, IReadOnlyList<ExchangeItem> Matches, ExchangeItem? Target);

internal sealed partial class ItemList
{
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["d"] = "divine orb",
        ["div"] = "divine orb",
        ["divs"] = "divine orb",
        ["divine"] = "divine orb",
        ["e"] = "exalted orb",
        ["ex"] = "exalted orb",
        ["exa"] = "exalted orb",
        ["exalt"] = "exalted orb",
        ["exalted"] = "exalted orb",
        ["c"] = "chaos orb",
        ["chaos"] = "chaos orb",
        ["annul"] = "orb of annulment",
        ["mirror"] = "mirror of kalandra",
        ["alch"] = "orb of alchemy",
        ["regal"] = "regal orb",
        ["vaal"] = "vaal orb",
        ["gcp"] = "gemcutter's prism",
        ["lock"] = "hinekora's lock",
        ["chance"] = "orb of chance",
    };

    private const int ShortAlias = 3;

    private readonly Dictionary<string, ExchangeItem> _byId;
    private readonly Dictionary<string, ExchangeItem> _byName = [];
    private readonly List<ExchangeItem> _byTrade;
    private readonly List<(ExchangeItem Item, string[] Words)> _searchable;

    public RateTable Rates { get; }
    public IReadOnlyList<(string Category, IReadOnlyList<ExchangeItem> Items)> Categories { get; }

    public ItemList(RateTable rates, Catalog catalog, IReadOnlyList<UniquePrice>? uniques = null)
    {
        Rates = rates;
        var items = new List<ExchangeItem>();
        foreach (var (id, price) in rates.Prices)
        {
            if (!catalog.Names.TryGetValue(id, out var name))
                continue;
            var kind = catalog.Kinds.GetValueOrDefault(name);
            items.Add(new ExchangeItem(id, name, kind?.Category ?? Catalog.OtherCategory, catalog.FindImage(name), price));
        }

        _byId = items.ToDictionary(i => i.Id);
        foreach (var item in items)
            _byName.TryAdd(item.Name.ToLowerInvariant(), item);
        _byTrade = items
            .OrderBy(Rank)
            .ThenByDescending(i => i.Price.Traded)
            .ToList();

        var divine = rates.Prices[Orbs.Divine];
        items.AddRange((uniques ?? [])
            .OrderByDescending(u => u.Divine)
            .Select(u => new ExchangeItem($"{u.Name}|{u.BaseType}", u.Name, Catalog.UniqueCategory, u.Image,
                new Price(u.Divine * divine.Exalted, 0, divine.Hour), u)));
        _searchable = _byTrade.Concat(items.Where(i => i.Unique is not null))
            .Select(i => (i, WordsOf($"{i.Name} {i.Unique?.BaseType}")))
            .ToList();
        Categories = CatalogSource.Categories.Append(Catalog.UniqueCategory)
            .Select(category => (Category: category, Items: InCategory(category)))
            .Where(c => c.Items.Count > 0)
            .ToList();

        IReadOnlyList<ExchangeItem> InCategory(string category) =>
            items.Where(i => i.Category == category).OrderByDescending(i => i.Price.Exalted).ToList();
    }

    private static int Rank(ExchangeItem item) => item.Id switch
    {
        Orbs.Divine => 0,
        Orbs.Exalted => 1,
        Orbs.Chaos => 2,
        _ => item.Category == "Currency" ? 3 : 4,
    };

    public double Rate(ExchangeItem from, ExchangeItem to) => from.Unique is { } unique
        ? unique.Divine * Rates.Rate(Orbs.Divine, to.Id)
        : Rates.Rate(from.Id, to.Id);

    public ExchangeItem UnitFor(ExchangeItem item, double amount) => _byId[Rates.UnitFor(item.Id, item.Price.Exalted * amount)];

    // Für eine Summe die Zieleinheit oder die passende
    public ExchangeItem UnitFor(IReadOnlyList<Query> queries) =>
        queries[^1].Target ?? _byId[Rates.UnitFor(queries.Sum(q => q.Amount * q.Matches[0].Price.Exalted))];

    public double Sum(IReadOnlyList<Query> queries, ExchangeItem unit) => queries.Sum(q => q.Amount * Rate(q.Matches[0], unit));

    public ExchangeItem? Find(string? id) => id is null ? null : _byId.GetValueOrDefault(id);

    public ExchangeItem? FindByName(string name) => _byName.GetValueOrDefault(name.ToLowerInvariant());

    // Verzeiht bis zu zwei falsche Zeichen, bei Gleichstand kein Treffer
    public ExchangeItem? FindSimilar(string name)
    {
        var best = _byName
            .Select(entry => (Item: entry.Value, Distance: DistanceTo(name, entry.Key)))
            .Where(match => match.Distance is not null)
            .OrderBy(match => match.Distance)
            .Take(2)
            .ToList();
        return best.Count == 1 || best.Count == 2 && best[0].Distance < best[1].Distance ? best[0].Item : null;
    }

    // Anzahl falscher Zeichen, null wenn es zu viele sind
    public static int? DistanceTo(string text, string known)
    {
        var limit = Math.Min(2, text.Length / 8);
        if (Math.Abs(text.Length - known.Length) > limit)
            return null;
        var distance = TextDistance.Between(text.ToLowerInvariant(), known.ToLowerInvariant());
        return distance <= limit ? distance : null;
    }

    public IReadOnlyList<Query> Parse(string text)
    {
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var queries = parts.Select(ParsePart).ToList();
        return queries.Count > 1 ? queries.Where(q => q.Text.Length > 0).ToList() : queries;
    }

    private Query ParsePart(string text)
    {
        var input = InputPattern().Match(text);
        var amount = ParseAmount(input.Groups["amount"].Value);
        var name = input.Groups["name"].Value.Trim();

        if (!_searchable.Any(entry => entry.Item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            if (ConversionPattern().Match(name) is { Success: true } conversion)
            {
                var source = conversion.Groups["name"].Value;
                var target = conversion.Groups["target"].Value.Trim();
                return new Query(amount, source, SearchTolerant(source),
                    target.Length == 0 ? null : SearchTolerant(target).FirstOrDefault(i => i.Unique is null));
            }
            if (SplitTarget(name) is { } split)
                return new Query(amount, name, split.Matches, split.Target);
        }
        return new Query(amount, name, SearchTolerant(name), null);
    }

    // "ex div" ohne "in", nur wenn es kein Item mit diesen Wörtern gibt
    private (IReadOnlyList<ExchangeItem> Matches, ExchangeItem Target)? SplitTarget(string name)
    {
        var words = name.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || !words.All(IsShortAlias) && Search(name).Count > 0)
            return null;

        for (var count = 1; count < words.Length; count++)
        {
            if (FindExact(string.Join(' ', words[^count..])) is { } target
                && Search(string.Join(' ', words[..^count])) is { Count: > 0 } matches)
            {
                return (matches, target);
            }
        }
        return null;
    }

    private IReadOnlyList<ExchangeItem> SearchTolerant(string text) =>
        Search(text) is { Count: > 0 } matches ? matches : Match(WordsOf(text), IsSimilarStart);

    private IReadOnlyList<ExchangeItem> Search(string text)
    {
        var query = text.Trim().ToLowerInvariant();
        if (query.Length == 0)
            return _byTrade;

        var exact = FindExact(query);
        if (exact is not null && IsShortAlias(query))
            return [exact];
        var matches = Match(WordsOf(query), (typed, word) => word.StartsWith(typed, StringComparison.Ordinal));
        return exact is null ? matches : [exact, .. matches.Where(i => i != exact)];
    }

    private ExchangeItem? FindExact(string query) =>
        _byName.GetValueOrDefault(Aliases.GetValueOrDefault(query, query))
        ?? _byName.GetValueOrDefault($"orb of {query}")
        ?? _byName.GetValueOrDefault($"{query} orb");

    private static bool IsShortAlias(string text) => text.Length <= ShortAlias && Aliases.ContainsKey(text);

    // Regal Orb vor Greater und Perfect Regal Orb
    private List<ExchangeItem> Match(string[] typed, Func<string, string, bool> matches) => _searchable
        .Where(entry => typed.All(text => entry.Words.Any(word => matches(text, word))))
        .Select(entry => entry.Item)
        .GroupBy(item => VariantPattern().Replace(item.Name, ""))
        .SelectMany(family => family.OrderBy(item => item.Name != family.Key))
        .ToList();

    private static string[] WordsOf(string text) =>
        text.ToLowerInvariant().Replace("(", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // Ab 4 Buchstaben ein Fehler, ab 7 zwei
    private static bool IsSimilarStart(string typed, string word)
    {
        var limit = typed.Length >= 7 ? 2 : typed.Length >= 4 ? 1 : 0;
        for (var length = typed.Length - 1; length <= typed.Length + 1; length++)
        {
            if (TextDistance.Between(typed, word[..Math.Min(length, word.Length)]) <= limit)
                return true;
        }
        return false;
    }

    // Deutsche Schreibweise (1.500 oder 1,5), Punkt als Komma (1.5) und k für Tausend
    private static double ParseAmount(string text)
    {
        var number = text.ToLowerInvariant();
        var factor = 1;
        if (number.EndsWith('k'))
        {
            factor = 1000;
            number = number[..^1];
        }
        if (number.Contains(','))
            number = number.Replace(".", "").Replace(',', '.');
        else if (ThousandsPattern().IsMatch(number))
            number = number.Replace(".", "");

        return double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            ? amount * factor
            : 1;
    }

    [GeneratedRegex(@"^(?<amount>\d[\d.,]*k?(?=\s|$|[a-z]))?\s*(?<name>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex InputPattern();

    [GeneratedRegex(@"^(?<name>.+?)\s+(?:in|zu|to)(?:\s+(?<target>.*))?$", RegexOptions.IgnoreCase)]
    private static partial Regex ConversionPattern();

    [GeneratedRegex("^(Lesser|Greater|Perfect) ")]
    private static partial Regex VariantPattern();

    [GeneratedRegex(@"^[1-9]\d{0,2}(\.\d{3})+$")]
    private static partial Regex ThousandsPattern();
}
