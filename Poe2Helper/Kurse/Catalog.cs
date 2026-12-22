using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Poe2Helper.Kurse;

internal sealed record League(string Name, bool IsCurrent);

internal sealed record ItemKind(string Category, string? Image);

internal sealed record Catalog
{
    public const string OtherCategory = "Sonstiges";
    public const string UniqueCategory = "Uniques";

    public DateTimeOffset NamesLoadedAt { get; init; }
    public DateTimeOffset KindsLoadedAt { get; init; }
    public IReadOnlyList<string> KindTypes { get; init; } = [];
    public IReadOnlyList<League> Leagues { get; init; } = [];
    public IReadOnlyDictionary<string, string> Names { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, ItemKind> Kinds { get; init; } = new Dictionary<string, ItemKind>();

    // Greater und Perfect mit demselben Bild wie das normale Item bekommen II und III wie im Spiel
    public string? FindImage(string name)
    {
        var image = Kinds.GetValueOrDefault(name)?.Image;
        var tier = name.StartsWith("Greater ", StringComparison.Ordinal) ? "II"
            : name.StartsWith("Perfect ", StringComparison.Ordinal) ? "III"
            : null;
        return image is not null && tier is not null && Kinds.GetValueOrDefault(name[(name.IndexOf(' ') + 1)..])?.Image == image
            ? $"{image}{IconStore.TierMark}{tier}"
            : image;
    }
}

internal static class CatalogSource
{
    private const string LeaguesUrl = "https://poe.ninja/poe2/api/data/index-state";
    private const string NamesUrl = "https://repoe-fork.github.io/poe2/base_items.min.json";
    private const string KindsUrl = "https://poe.ninja/poe2/api/economy/exchange/current/overview";

    private static readonly HttpClient Client = Http.Create();

    private static readonly (string Type, string Category)[] Types =
    [
        ("Currency", "Currency"),
        ("Runes", "Runes"),
        ("Essences", "Essences"),
        ("SoulCores", "Soul Cores"),
        ("Idols", "Idols"),
        ("UncutGems", "Uncut Gems"),
        ("LineageSupportGems", "Lineage Gems"),
        ("Fragments", "Fragments"),
        ("Ritual", "Ritual"),
        ("Breach", "Breach"),
        ("Delirium", "Delirium"),
        ("Expedition", "Expedition"),
        ("Abyss", "Abyss"),
        ("Verisium", "Verisium"),
        ("Forgemarks", "Forgemarks"),
    ];

    public static readonly IReadOnlyList<string> Categories = [.. Types.Select(t => t.Category), Catalog.OtherCategory];

    public static string? TypeOf(string category) =>
        Types.FirstOrDefault(entry => entry.Category.Equals(category, StringComparison.OrdinalIgnoreCase)).Type;

    private sealed record IndexState([property: JsonPropertyName("economyLeagues")] NinjaLeague[] Leagues);

    private sealed record NinjaLeague(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("hardcore")] bool Hardcore,
        [property: JsonPropertyName("indexed")] bool Indexed);

    private sealed record Overview([property: JsonPropertyName("items")] NinjaItem[] Items);

    private sealed record NinjaItem(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("image")] string? Image);

    public static async Task<Catalog> LoadLeaguesAsync(Catalog previous, CancellationToken token)
    {
        var index = await Client.GetFromJsonAsync<IndexState>(LeaguesUrl, token);
        var leagues = (index?.Leagues ?? []).Where(l => l is { Name.Length: > 0 }).ToList();
        if (leagues.Count == 0)
            return previous;
        var current = leagues.Find(l => l is { Indexed: true, Hardcore: false }) ?? leagues[0];
        return previous with { Leagues = leagues.Select(l => new League(l.Name, l == current)).ToList() };
    }

    public static async Task<Catalog> LoadNamesAsync(Catalog previous, CancellationToken token)
    {
        await using var stream = await Client.GetStreamAsync(NamesUrl, token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        var names = new Dictionary<string, string>();
        foreach (var item in document.RootElement.EnumerateObject())
        {
            if (item.Value.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } text)
                names[item.Name] = text;
        }
        if (!names.ContainsKey(Orbs.Divine))
            throw new JsonException("Keine Namen");

        return previous with { NamesLoadedAt = DateTimeOffset.UtcNow, Names = names };
    }

    // Neue Kategorien sollen nicht erst nach einem Tag kommen
    public static bool LacksTypes(Catalog catalog) => Types.Any(t => !catalog.KindTypes.Contains(t.Type));

    public static async Task<Catalog> LoadKindsAsync(Catalog previous, string league, CancellationToken token)
    {
        var kinds = previous.Kinds.ToDictionary();
        foreach (var (type, category) in Types)
        {
            var url = $"{KindsUrl}?league={Uri.EscapeDataString(league)}&type={type}";
            var overview = await Client.GetFromJsonAsync<Overview>(url, token);
            foreach (var item in (overview?.Items ?? []).Where(i => i is { Name.Length: > 0 }))
                kinds[item.Name] = new ItemKind(category, item.Image);
            await Task.Delay(300, token);
        }

        return previous with { KindsLoadedAt = DateTimeOffset.UtcNow, KindTypes = [.. Types.Select(t => t.Type)], Kinds = kinds };
    }
}
