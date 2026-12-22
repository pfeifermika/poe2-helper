using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace Poe2Helper.Kurse;

// Prices: Wert je Einheit (divine, exalted, chaos)
internal sealed record DayPrice(DateOnly Day, IReadOnlyDictionary<string, double> Prices, double? Traded, int? Listings);

// Change: Veränderung in 7 Tagen in Prozent
internal sealed record Trend(string Name, string? BaseType, double Price, string Unit, double? Change, double? Traded, int? Listings);

// Tageskurse und Trends von poe.ninja, nur auf Nachfrage geladen
internal static class NinjaHistory
{
    private const string ExchangeUrl = "https://poe.ninja/poe2/api/economy/exchange/current/";
    private const string UniquesUrl = "https://poe.ninja/poe2/api/economy/stash/current/item/";

    private static readonly HttpClient Client = Http.Create();

    private sealed record Overview(Core Core, ExchangeName[]? Items, Line[]? Lines);

    private sealed record Core(string Primary);

    private sealed record ExchangeName(string Id, string Name, string? DetailsId);

    // Id ist bei Uniques eine Zahl, sonst Text. Name und BaseType stehen nur bei Uniques da.
    private sealed record Line(
        JsonElement Id, string? Name, string? BaseType, double? PrimaryValue, double? VolumePrimaryValue, int? ListingCount, Sparkline? Sparkline);

    private sealed record Sparkline(double? TotalChange);

    private sealed record Details(Pair[]? Pairs);

    private sealed record Pair(string Id, PairDay[]? History);

    private sealed record PairDay(DateTimeOffset Timestamp, double Rate, double? VolumePrimaryValue);

    private sealed record UniqueDay(int DaysAgo, double Value, int Count);

    public static string? TypeOf(string category) =>
        CatalogSource.TypeOf(category) ?? UniqueSource.Types.FirstOrDefault(type => type.Equals(category, StringComparison.OrdinalIgnoreCase));

    // Leer, wenn es zu dem Item keinen Verlauf gibt
    public static async Task<IReadOnlyList<DayPrice>> LoadDaysAsync(ExchangeItem item, string league, CancellationToken token)
    {
        if ((item.Unique is { } unique ? unique.Type : CatalogSource.TypeOf(item.Category)) is not { } type)
            return [];
        var overview = await LoadOverviewAsync(type, league, token);
        return item.Unique is null
            ? await LoadExchangeDaysAsync(overview, item.Name, type, league, token)
            : await LoadUniqueDaysAsync(overview, item.Unique, type, league, token);
    }

    public static async Task<IReadOnlyList<Trend>> LoadTrendsAsync(string type, string league, CancellationToken token)
    {
        var overview = await LoadOverviewAsync(type, league, token);
        var names = (overview?.Items ?? []).DistinctBy(item => item.Id).ToDictionary(item => item.Id, item => item.Name);
        return (overview?.Lines ?? [])
            .Where(line => line.PrimaryValue > 0)
            .Select(line => new Trend(line.Name ?? names.GetValueOrDefault(line.Id.ToString(), ""), line.BaseType, line.PrimaryValue!.Value,
                overview!.Core.Primary, line.Sparkline?.TotalChange, line.VolumePrimaryValue, line.ListingCount))
            .Where(trend => trend.Name.Length > 0)
            .ToList();
    }

    private static async Task<IReadOnlyList<DayPrice>> LoadExchangeDaysAsync(
        Overview? overview, string name, string type, string league, CancellationToken token)
    {
        if (overview?.Items?.FirstOrDefault(item => item.Name == name)?.DetailsId is not { } id)
            return [];
        var details = await Client.GetFromJsonAsync<Details>($"{ExchangeUrl}details?{Query(type, league)}&id={Uri.EscapeDataString(id)}", token);
        return (details?.Pairs ?? [])
            .SelectMany(pair => (pair.History ?? []).Select(day => (Unit: pair.Id, Day: day)))
            .GroupBy(entry => DateOnly.FromDateTime(entry.Day.Timestamp.UtcDateTime))
            .OrderBy(group => group.Key)
            .Select(group => new DayPrice(group.Key,
                group.DistinctBy(entry => entry.Unit).ToDictionary(entry => entry.Unit, entry => entry.Day.Rate),
                group.Sum(entry => entry.Day.VolumePrimaryValue), null))
            .ToList();
    }

    private static async Task<IReadOnlyList<DayPrice>> LoadUniqueDaysAsync(
        Overview? overview, UniquePrice unique, string type, string league, CancellationToken token)
    {
        if (overview?.Lines?.FirstOrDefault(line => line.Name == unique.Name && line.BaseType == unique.BaseType) is not { } known)
            return [];
        var days = await Client.GetFromJsonAsync<UniqueDay[]>($"{UniquesUrl}history?{Query(type, league)}&id={known.Id}", token);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return (days ?? [])
            .OrderByDescending(day => day.DaysAgo)
            .Select(day => new DayPrice(today.AddDays(-day.DaysAgo),
                new Dictionary<string, double> { [overview.Core.Primary] = day.Value }, null, day.Count))
            .ToList();
    }

    private static Task<Overview?> LoadOverviewAsync(string type, string league, CancellationToken token)
    {
        var url = UniqueSource.Types.Contains(type) ? UniquesUrl : ExchangeUrl;
        return Client.GetFromJsonAsync<Overview>($"{url}overview?{Query(type, league)}", token);
    }

    private static string Query(string type, string league) => $"league={Uri.EscapeDataString(league)}&type={type}";
}
