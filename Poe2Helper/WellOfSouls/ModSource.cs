using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Windows.Threading;

namespace Poe2Helper.WellOfSouls;

// Ohne Tier sind Mods, die es nur durch Desecration gibt
internal sealed record CatalogMod(string Kind, string Text, int? Tier);

// Uniques haben einen eigenen Pool unter ihrem Namen
internal sealed record ModCatalog(
    string Version, Dictionary<string, string> Bases, HashSet<string> Uniques, Dictionary<string, List<CatalogMod>> Pools)
{
    public bool IsComplete =>
        Bases is { Count: > 0 } && Uniques is not null && Pools is not null
        && Bases.Values.Concat(Uniques).All(name => Pools.GetValueOrDefault(name) is { Count: > 0 });
}

// Hält die Mod-Daten aktuell. mods.json schreibt tools/well_mods.py, auf GitHub alle paar Stunden neu.
internal sealed class ModSource : IDisposable
{
    private const string Url =
        "https://raw.githubusercontent.com/pfeifermika/poe2-helper/main/Poe2Helper/WellOfSouls/mods.json";
    private const string FileName = "well-mods.json";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(10);
    private static readonly HttpClient Client = Http.Create();

    private sealed record SavedCatalog(string? ETag, ModCatalog Catalog);

    private readonly DispatcherTimer _timer = new();
    private readonly CancellationTokenSource _cancel = new();
    private SavedCatalog _saved;

    public ModCatalog Catalog => _saved.Catalog;

    public ModSource()
    {
        _saved = Storage.Load<SavedCatalog>(FileName) is { Catalog.IsComplete: true } saved
            ? saved
            : new SavedCatalog(null, LoadBuiltIn());
        _timer.Tick += (_, _) => Refresh();
    }

    public void Start() => _timer.Start();

    private async void Refresh()
    {
        _timer.Stop();
        try
        {
            var current = _saved;
            if (await Task.Run(() => DownloadAsync(current.ETag, _cancel.Token)) is { } update)
                _saved = update;
            _timer.Interval = CheckInterval;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            _timer.Interval = RetryDelay;
        }
        if (!_cancel.IsCancellationRequested)
            _timer.Start();
    }

    // null heißt, dass es nichts Neues gibt
    private static async Task<SavedCatalog?> DownloadAsync(string? tag, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Url);
        if (EntityTagHeaderValue.TryParse(tag, out var known))
            request.Headers.IfNoneMatch.Add(known);
        using var response = await Client.SendAsync(request, token);
        if (response.StatusCode == HttpStatusCode.NotModified)
            return null;
        response.EnsureSuccessStatusCode();

        await using var content = await response.Content.ReadAsStreamAsync(token);
        if (await JsonSerializer.DeserializeAsync<ModCatalog>(content, cancellationToken: token) is not { IsComplete: true } catalog)
            return null;
        var update = new SavedCatalog(response.Headers.ETag?.ToString(), catalog);
        Storage.Save(FileName, update);
        return update;
    }

    private static ModCatalog LoadBuiltIn()
    {
        using var stream = typeof(ModSource).Assembly.GetManifestResourceStream("well-mods.json")!;
        return JsonSerializer.Deserialize<ModCatalog>(stream)!;
    }

    public void Dispose()
    {
        _timer.Stop();
        _cancel.Cancel();
    }
}
