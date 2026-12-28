using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Threading;

namespace Poe2Helper.Kurse;

internal sealed class RateService : IDisposable
{
    private const string RatesFile = "kurse.json";
    private const string CatalogFile = "katalog.json";
    private const string UniquesFile = "uniques.json";
    private const int MaxHours = 6;

    private static readonly TimeSpan CatalogAge = TimeSpan.FromDays(1);
    private static readonly TimeSpan UniquesAge = TimeSpan.FromMinutes(55);
    private static readonly TimeSpan MaxUniquesAge = TimeSpan.FromDays(1);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PublishDelay = TimeSpan.FromMinutes(2);

    private readonly AppSettings _settings;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource _cancel = new();
    private DateTimeOffset _nextAttempt;
    private bool _running;
    private bool _runAgain;
    private BuiltList? _built;

    private sealed record BuiltList(RateTable Rates, Catalog Catalog, UniqueTable? Uniques, ItemList Items);

    public event Action? Changed;

    public Catalog Catalog { get; private set; } = Storage.Load<Catalog>(CatalogFile) ?? new Catalog();
    public RateTable? Rates { get; private set; }
    public UniqueTable? Uniques { get; private set; }
    public bool IsLoading { get; private set; }
    public bool HasFailed { get; private set; }
    public DateTimeOffset? BlockedUntil { get; private set; }

    // Kurse, Katalog und Uniques werden nie verändert, nur ersetzt. Erst dann ist eine neue Liste nötig.
    public ItemList? Items
    {
        get
        {
            if (Rates is not { } rates)
                return null;
            var (catalog, uniques) = (Catalog, Uniques);
            if (_built is not { } built || built.Rates != rates || !ReferenceEquals(built.Catalog, catalog) || built.Uniques != uniques)
                _built = built = new BuiltList(rates, catalog, uniques, new ItemList(rates, catalog, uniques?.Prices));
            return built.Items;
        }
    }

    // Wann die App zuletzt neue Kurse gespeichert hat
    public static DateTime SavedAt => new[] { RatesFile, UniquesFile }.Max(file => Storage.ChangedAt(file));

    public string? League =>
        Catalog.Leagues.FirstOrDefault(l => l.Name == _settings.League)?.Name
        ?? Catalog.Leagues.FirstOrDefault(l => l.IsCurrent)?.Name;

    public RateService(AppSettings settings)
    {
        _settings = settings;
        if (Storage.Load<RateTable>(RatesFile) is { } saved && saved.League == League)
            Rates = saved;
        if (Storage.Load<UniqueTable>(UniquesFile) is { } uniques && uniques.League == League && !uniques.IsOlderThan(MaxUniquesAge))
            Uniques = uniques;
        _timer.Tick += (_, _) =>
        {
            if (DateTimeOffset.UtcNow >= _nextAttempt)
                Refresh();
        };
    }

    public void Start()
    {
        _timer.Start();
        _timer.Dispatcher.BeginInvoke((Action)Refresh);
    }

    public void SelectLeague(string? league)
    {
        _settings.League = league;
        _settings.Save();
        DropOtherLeague();
        Refresh();
    }

    private void DropOtherLeague()
    {
        if (Rates?.League != League)
            Rates = null;
        if (Uniques?.League != League)
            Uniques = null;
    }

    public async void Refresh()
    {
        if (BlockedUntil > DateTimeOffset.UtcNow)
        {
            Changed?.Invoke();
            return;
        }
        if (_running)
        {
            _runAgain = true;
            IsLoading = true;
            Changed?.Invoke();
            return;
        }

        _running = true;
        try
        {
            do
            {
                _runAgain = false;
                await RunAsync(_cancel.Token);
            }
            while (_runAgain);
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
        {
        }
        finally
        {
            _running = false;
        }
    }

    private async Task RunAsync(CancellationToken token)
    {
        _nextAttempt = DateTimeOffset.UtcNow + RetryDelay;
        BlockedUntil = null;
        IsLoading = true;
        Changed?.Invoke();

        await TryAsync(async () => SetCatalog(await Task.Run(() => CatalogSource.LoadLeaguesAsync(Catalog, token), token)), token);
        DropOtherLeague();
        if (DateTimeOffset.UtcNow - Catalog.NamesLoadedAt > CatalogAge || Catalog.Pictures.Count == 0)
            await TryAsync(async () => SetCatalog(await Task.Run(() => CatalogSource.LoadNamesAsync(Catalog, token), token)), token);

        HasFailed = League is not { } league || Catalog.Names.Count == 0 || !await TryAsync(() => LoadRatesAsync(league, token), token);
        IsLoading = _runAgain;
        Changed?.Invoke();

        if (League is not { } current || _runAgain)
            return;
        if (Uniques is null || Uniques.IsOlderThan(UniquesAge))
        {
            if (!await TryAsync(() => LoadUniquesAsync(current, token), token) && BlockedUntil is null)
                _nextAttempt = DateTimeOffset.UtcNow + RetryDelay;
        }
        if (DateTimeOffset.UtcNow - Catalog.KindsLoadedAt > CatalogAge || CatalogSource.LacksTypes(Catalog))
        {
            await TryAsync(async () => SetCatalog(await Task.Run(() => CatalogSource.LoadKindsAsync(Catalog, current, token), token)), token);
            Changed?.Invoke();
        }

        var images = Catalog.Kinds.Values.Select(k => k.Image).Concat(Uniques?.Prices.Select(u => u.Image) ?? []).ToList();
        var newIcons = false;
        await TryAsync(async () => newIcons = await Task.Run(() => IconStore.DownloadMissingAsync(images, token), token), token);
        if (newIcons)
            Changed?.Invoke();
    }

    private async Task LoadRatesAsync(string league, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        var latest = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero).AddHours(-1);
        var table = Rates?.League == league ? Rates : null;
        Rates = table;
        var hour = latest.AddHours(1 - MaxHours);
        if (table is not null && table.Hour >= hour)
            hour = table.Hour.AddHours(1);
        // Auch eine Stunde ohne Handel in dieser Liga zählt als geladen
        var reached = table?.Hour;

        for (; hour <= latest; hour = hour.AddHours(1))
        {
            var requested = hour;
            if (await Task.Run(() => GggApi.GetMarketsAsync(requested, league, token), token) is not { } markets)
                continue;
            if (League != league)
                return;
            table = RateTable.Merge(table, league, requested, markets);
            Rates = table;
            reached = requested;
        }

        if (reached == latest)
            _nextAttempt = latest.AddHours(2) + PublishDelay;
        if (table is not null)
            Storage.Save(RatesFile, table);
    }

    private async Task LoadUniquesAsync(string league, CancellationToken token)
    {
        var uniques = await Task.Run(() => UniqueSource.LoadAsync(league, token), token);
        if (League != league)
            return;
        Uniques = uniques;
        Storage.Save(UniquesFile, uniques);
        Changed?.Invoke();
    }

    private void SetCatalog(Catalog catalog)
    {
        Catalog = catalog;
        Storage.Save(CatalogFile, catalog);
    }

    private async Task<bool> TryAsync(Func<Task> action, CancellationToken token)
    {
        try
        {
            await action();
            return true;
        }
        catch (RateLimitedException e)
        {
            BlockedUntil = DateTimeOffset.UtcNow + e.Wait;
            _nextAttempt = BlockedUntil.Value;
            return false;
        }
        // Auch unerwartete Daten dürfen die App nicht beenden
        catch (Exception) when (!token.IsCancellationRequested)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _cancel.Cancel();
    }
}
