using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace Poe2Helper;

// Lädt neue Versionen von GitHub. Velopack installiert sie beim nächsten Start oder sofort auf Klick.
internal sealed class AppUpdates : IDisposable
{
    private const string CheckText = "Auf Updates prüfen";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly UpdateManager _manager = new(
        new GithubSource("https://github.com/pfeifermika/poe2-helper", accessToken: null, prerelease: false));
    private readonly DispatcherTimer _timer = new();
    private readonly Action _exit;
    private VelopackAsset? _ready;

    public static string Version => typeof(AppUpdates).Assembly.GetName().Version!.ToString(3);

    // Selbst gebaute Versionen aktualisieren sich nicht
    public bool IsAvailable => _manager.IsInstalled;
    public string ActionText { get; private set; } = CheckText;
    public bool IsBusy { get; private set; }

    public event Action? Changed;

    public AppUpdates(Action exit)
    {
        _exit = exit;
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = CheckInterval;
            if (!IsBusy)
                await CheckAsync();
        };
    }

    public void Start()
    {
        if (IsAvailable)
            _timer.Start();
    }

    // Sucht und lädt ein Update, ein geladenes wird installiert. Gibt die Meldung dazu zurück
    public async Task<string?> RunAsync() => _ready is null ? await CheckAsync() : Install(_ready);

    private async Task<string> CheckAsync()
    {
        Show("Sucht …", isBusy: true);
        string message;
        try
        {
            if (await _manager.CheckForUpdatesAsync() is { } update)
            {
                Show("Lädt …", isBusy: true);
                await _manager.DownloadUpdatesAsync(update);
                _ready = update.TargetFullRelease;
                _timer.Stop();
                message = $"Version {_ready.Version} ist geladen.";
            }
            else
            {
                message = $"Version {Version} ist aktuell.";
            }
        }
        catch (Exception)
        {
            message = "Update nicht möglich. Bitte später erneut versuchen.";
        }
        Show(_ready is null ? CheckText : "Update installieren", isBusy: false);
        return message;
    }

    private string? Install(VelopackAsset update)
    {
        try
        {
            _manager.WaitExitThenApplyUpdates(update, silent: true, restart: true);
        }
        catch (Exception)
        {
            return "Installieren nicht möglich. Bitte die App beenden und neu starten.";
        }
        _exit();
        return null;
    }

    private void Show(string text, bool isBusy)
    {
        ActionText = text;
        IsBusy = isBusy;
        Changed?.Invoke();
    }

    public void Dispose() => _timer.Stop();
}
