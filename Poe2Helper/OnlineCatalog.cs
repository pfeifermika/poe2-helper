using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Windows.Threading;

namespace Poe2Helper;

internal interface ICatalog
{
    bool IsComplete { get; }
}

// Hält Daten aktuell, die GitHub regelmäßig neu baut. Bis zum ersten Laden gilt die eingebaute Datei.
internal sealed class OnlineCatalog<T> : IDisposable where T : class, ICatalog
{
    private const string BaseUrl = "https://raw.githubusercontent.com/pfeifermika/poe2-helper/main/Poe2Helper/";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(10);
    private static readonly HttpClient Client = Http.Create();

    // Ändert sich mit jeder gebauten Version der App
    private static readonly Guid AppBuild = typeof(OnlineCatalog<T>).Module.ModuleVersionId;

    private sealed record SavedCatalog(string? ETag, T Catalog, Guid Build);

    private readonly string _url;
    private readonly string _fileName;
    private readonly DispatcherTimer _timer = new();
    private readonly CancellationTokenSource _cancel = new();
    private SavedCatalog _saved;

    public T Catalog => _saved.Catalog;

    // fileName heißt die eingebaute wie die gespeicherte Datei
    public OnlineCatalog(string path, string fileName)
    {
        _url = BaseUrl + path;
        _fileName = fileName;
        // Eine andere Version hat beim Speichern vielleicht Felder weggelassen, die sie nicht kennt
        _saved = Storage.Load<SavedCatalog>(fileName) is { Catalog.IsComplete: true } saved && saved.Build == AppBuild
            ? saved
            : new SavedCatalog(null, LoadBuiltIn(fileName), AppBuild);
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
    private async Task<SavedCatalog?> DownloadAsync(string? tag, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _url);
        if (EntityTagHeaderValue.TryParse(tag, out var known))
            request.Headers.IfNoneMatch.Add(known);
        using var response = await Client.SendAsync(request, token);
        if (response.StatusCode == HttpStatusCode.NotModified)
            return null;
        response.EnsureSuccessStatusCode();

        await using var content = await response.Content.ReadAsStreamAsync(token);
        if (await JsonSerializer.DeserializeAsync<T>(content, cancellationToken: token) is not { IsComplete: true } catalog)
            return null;
        var update = new SavedCatalog(response.Headers.ETag?.ToString(), catalog, AppBuild);
        Storage.Save(_fileName, update);
        return update;
    }

    private static T LoadBuiltIn(string fileName)
    {
        using var stream = typeof(OnlineCatalog<T>).Assembly.GetManifestResourceStream(fileName)!;
        return JsonSerializer.Deserialize<T>(stream)!;
    }

    public void Dispose()
    {
        _timer.Stop();
        _cancel.Cancel();
    }
}
