using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Poe2Helper.Kurse;

// Implicits und Mods sind nur für Claude, ältere gespeicherte Dateien haben sie nicht
internal sealed record UniquePrice(
    string Name, string BaseType, double Divine, int Listings, string? Image = null, string? Type = null,
    string[]? Implicits = null, string[]? Mods = null);

// Rarity: Normal, Magic oder Rare. Der Preis gilt für alle Tablets dieser Art, egal mit welchen Mods.
internal sealed record TabletPrice(string Name, string Rarity, double Divine, int Listings);

internal sealed class UniqueTable
{
    public required string League { get; init; }
    public required DateTimeOffset LoadedAt { get; init; }
    public required IReadOnlyList<UniquePrice> Prices { get; init; }

    // Keine Uniques, deshalb nicht bei Prices: Der Item-Check hielte sie sonst für Möglichkeiten bei unidentifizierten
    public IReadOnlyList<TabletPrice>? Tablets { get; init; }

    public bool IsOlderThan(TimeSpan age) => DateTimeOffset.UtcNow - LoadedAt > age;
}

internal static partial class UniqueSource
{
    private const string Url = "https://poe.ninja/poe2/api/economy/stash/current/item/overview";

    private const string TabletType = "PrecursorTablets";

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
        [property: JsonPropertyName("listingCount")] int? Listings,
        [property: JsonPropertyName("variant")] string? Variant,
        [property: JsonPropertyName("grantedSkillModifiers")] Modifier[]? Skills,
        [property: JsonPropertyName("implicitModifiers")] Modifier[]? Implicits,
        [property: JsonPropertyName("explicitModifiers")] Modifier[]? Mods);

    private sealed record Modifier(
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("optional")] bool IsOptional);

    public static async Task<UniqueTable> LoadAsync(string league, CancellationToken token)
    {
        var prices = new List<UniquePrice>();
        foreach (var type in Types)
        {
            if (await LoadOverviewAsync(type, league, token) is { } overview)
            {
                var factor = DivinePerPrimary(overview.Core);
                prices.AddRange(overview.Lines
                    .Where(line => line is { Name.Length: > 0, Value: > 0 })
                    .Select(line => new UniquePrice(line.Name, line.BaseType, line.Value!.Value * factor, line.Listings ?? 0, line.Image, type,
                        [.. TextsOf(line.Skills).Select(text => $"Grants Skill: {text}"), .. TextsOf(line.Implicits)], TextsOf(line.Mods))));
            }
            await Task.Delay(300, token);
        }

        return new UniqueTable
        {
            League = league, LoadedAt = DateTimeOffset.UtcNow, Prices = prices, Tablets = await LoadTabletsAsync(league, token),
        };
    }

    private static async Task<Overview?> LoadOverviewAsync(string type, string league, CancellationToken token)
    {
        var url = $"{Url}?league={Uri.EscapeDataString(league)}&type={type}";
        return await Client.GetFromJsonAsync<Overview>(url, token) is { Core.Rates: not null, Lines.Length: > 0 } overview ? overview : null;
    }

    // Fehlen sie, sollen die Preise der Uniques trotzdem kommen
    private static async Task<IReadOnlyList<TabletPrice>?> LoadTabletsAsync(string league, CancellationToken token)
    {
        try
        {
            if (await LoadOverviewAsync(TabletType, league, token) is not { } overview)
                return null;
            var factor = DivinePerPrimary(overview.Core);
            return overview.Lines
                .Where(line => line is { Name.Length: > 0, Variant.Length: > 0, Value: > 0 })
                .Select(line => new TabletPrice(line.Name, line.Variant!, line.Value!.Value * factor, line.Listings ?? 0))
                .ToList();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !token.IsCancellationRequested)
        {
            return null;
        }
    }

    // Aus "[Rune|Runes]" wird "Runes"
    private static string[] TextsOf(Modifier[]? modifiers) => (modifiers ?? [])
        .Where(modifier => modifier.Text is { Length: > 0 })
        .Select(modifier => LinkPattern().Replace(modifier.Text!, "$1").Replace("\r", "").Replace("\n", " / ") + (modifier.IsOptional ? " (optional)" : ""))
        .ToArray();

    [GeneratedRegex(@"\[(?:[^|\]]*\|)?([^\]]*)\]")]
    private static partial Regex LinkPattern();

    private static double DivinePerPrimary(Core core)
    {
        if (core.Primary == "divine")
            return 1;
        return core.Rates.TryGetValue("divine", out var rate) ? rate : throw new JsonException("Kein Divine-Kurs");
    }
}
