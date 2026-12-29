using System.Text.Json.Serialization;

namespace Poe2Helper.Kurse;

internal static class Orbs
{
    public const string Divine = "Metadata/Items/Currency/CurrencyModValues";
    public const string Exalted = "Metadata/Items/Currency/CurrencyAddModToRare";
    public const string Chaos = "Metadata/Items/Currency/CurrencyRerollRare";
}

// Exalted = Preis pro Stück, Traded = gehandelter Wert, beides in Exalted
internal sealed record Price(double Exalted, double Traded, DateTimeOffset Hour)
{
    // Verkaufte Stück in dieser Stunde
    [JsonIgnore]
    public double Sold => Traded / Exalted;
}

internal sealed class RateTable
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    public required string League { get; init; }
    public required DateTimeOffset Hour { get; init; }
    public required double ChaosPerDivine { get; init; }
    public required Dictionary<string, Price> Prices { get; init; }

    // GGG liefert Stundenmittel, gültig ist der Stand also am Ende der Stunde
    public DateTimeOffset AsOf => Hour.AddHours(1);

    public double Rate(string from, string to) => (from, to) switch
    {
        (Orbs.Divine, Orbs.Chaos) => ChaosPerDivine,
        (Orbs.Chaos, Orbs.Divine) => 1 / ChaosPerDivine,
        _ => Prices[from].Exalted / Prices[to].Exalted,
    };

    public string UnitFor(double exalted) =>
        exalted >= Prices[Orbs.Divine].Exalted ? Orbs.Divine
        : exalted >= Prices[Orbs.Chaos].Exalted ? Orbs.Chaos
        : Orbs.Exalted;

    // Ein Orb wird nie in sich selbst angezeigt
    public string UnitFor(string id, double exalted) => id switch
    {
        Orbs.Divine => Orbs.Exalted,
        _ when exalted >= Prices[Orbs.Divine].Exalted => Orbs.Divine,
        Orbs.Chaos => Orbs.Exalted,
        Orbs.Exalted => Orbs.Chaos,
        _ when exalted >= Prices[Orbs.Chaos].Exalted => Orbs.Chaos,
        _ => Orbs.Exalted,
    };

    public static RateTable? Merge(RateTable? previous, string league, DateTimeOffset hour, IReadOnlyList<Market> markets)
    {
        // Nach dem Ende einer Liga gibt es keine Märkte mehr, der Stand bleibt dann alt
        if (markets.Count == 0)
            return previous;

        var divine = DirectRate(markets, Orbs.Divine, Orbs.Exalted) ?? previous?.Prices[Orbs.Divine].Exalted;
        var chaos = DirectRate(markets, Orbs.Chaos, Orbs.Exalted) ?? previous?.Prices[Orbs.Chaos].Exalted;
        if (divine is null || chaos is null)
            return previous;

        var anchors = new Dictionary<string, double>
        {
            [Orbs.Exalted] = 1,
            [Orbs.Divine] = divine.Value,
            [Orbs.Chaos] = chaos.Value,
        };

        var current = new Dictionary<string, Price>();
        foreach (var market in markets.Where(m => m.Pair.Length == 2))
        {
            AddPrice(market, market.Pair[0], market.Pair[1]);
            AddPrice(market, market.Pair[1], market.Pair[0]);
        }
        foreach (var (id, value) in anchors)
            current[id] = new Price(value, current.GetValueOrDefault(id)?.Traded ?? 0, hour);

        Dictionary<string, Price> prices = previous is null
            ? []
            : previous.Prices.Where(p => hour - p.Value.Hour < MaxAge).ToDictionary();
        foreach (var (id, price) in current)
            prices[id] = price;

        return new RateTable
        {
            League = league,
            Hour = hour,
            ChaosPerDivine = DirectRate(markets, Orbs.Divine, Orbs.Chaos) ?? divine.Value / chaos.Value,
            Prices = prices,
        };

        void AddPrice(Market market, string id, string other)
        {
            if (!anchors.TryGetValue(other, out var anchor))
                return;
            var amount = market.Volume.GetValueOrDefault(id);
            var traded = market.Volume.GetValueOrDefault(other) * anchor;
            // Es zählt der Markt mit den meisten Stück, ein paar teure Ausreißer zählen so kaum
            if (amount > 0 && traded > 0 && amount > (current.GetValueOrDefault(id) is { } best ? best.Traded / best.Exalted : 0))
                current[id] = new Price(traded / amount, traded, hour);
        }
    }

    private static double? DirectRate(IReadOnlyList<Market> markets, string from, string to)
    {
        var volume = markets.FirstOrDefault(m => m.Pair.Contains(from) && m.Pair.Contains(to))?.Volume;
        var given = volume?.GetValueOrDefault(from) ?? 0;
        var received = volume?.GetValueOrDefault(to) ?? 0;
        return given > 0 && received > 0 ? received / given : null;
    }
}
