using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Poe2Helper.Kurse;

internal sealed record UniquePrice(string Name, string BaseType, double Divine, int Listings, string? Image = null, string? Type = null);

internal sealed class UniqueTable
{
    public required string League { get; init; }
    public required DateTimeOffset LoadedAt { get; init; }
    public required IReadOnlyList<UniquePrice> Prices { get; init; }

    public bool IsOlderThan(TimeSpan age) => DateTimeOffset.UtcNow - LoadedAt > age;
}

internal static class UniqueSource
{
    private const string Url = "https://poe.ninja/poe2/api/economy/stash/current/item/overview";

    private static readonly HttpClient Client = Http.Create();

    public static readonly string[] Types =
    [
        "UniqueWeapons",
        "UniqueArmours",
        "UniqueAccessories",
        "UniqueFlasks",
        "UniqueCharms",
        "UniqueJewels",
        "UniqueSanctumRelics",
        "UniqueTablets",
    ];

    private sealed record Overview(
        [property: JsonPropertyName("core")] Core Core,
        [property: JsonPropertyName("lines")] Line[] Lines);

    private sealed record Core(
        [property: JsonPropertyName("primary")] string Primary,
        [property: JsonPropertyName("rates")] Dictionary<string, double> Rates);

    private sealed record Line(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("baseType")] string BaseType,
        [property: JsonPropertyName("icon")] string? Image,
        [property: JsonPropertyName("primaryValue")] double? Value,
        [property: JsonPropertyName("listingCount")] int? Listings);

    public static async Task<UniqueTable> LoadAsync(string league, CancellationToken token)
    {
        var prices = new List<UniquePrice>();
        foreach (var type in Types)
        {
            var url = $"{Url}?league={Uri.EscapeDataString(league)}&type={type}";
            if (await Client.GetFromJsonAsync<Overview>(url, token) is { Core.Rates: not null, Lines.Length: > 0 } overview)
            {
                var factor = DivinePerPrimary(overview.Core);
                prices.AddRange(overview.Lines
                    .Where(line => line is { Name.Length: > 0, Value: > 0 })
                    .Select(line => new UniquePrice(line.Name, line.BaseType, line.Value!.Value * factor, line.Listings ?? 0, line.Image, type)));
            }
            await Task.Delay(300, token);
        }

        return new UniqueTable { League = league, LoadedAt = DateTimeOffset.UtcNow, Prices = prices };
    }

    private static double DivinePerPrimary(Core core)
    {
        if (core.Primary == "divine")
            return 1;
        return core.Rates.TryGetValue("divine", out var rate) ? rate : throw new JsonException("Kein Divine-Kurs");
    }
}
