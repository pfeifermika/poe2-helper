using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace Poe2Helper;

// Lädt neue Versionen von GitHub. Beim Start der App werden sie gleich installiert, später gefundene beim nächsten Start oder auf Klick.
internal sealed class AppUpdates : IDisposable
{
    // Steht nach dem Installieren vor der neuen Version
    public const string InstalledArgument = "--installed";

    private const string CheckText = "Auf Updates prüfen";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly UpdateManager _manager = new(
        new GithubSource("https://github.com/pfeifermika/poe2-helper", accessToken: null, prerelease: false));
    private readonly DispatcherTimer _timer = new() { Interval = CheckInterval };
    private readonly Action _exit;
    private VelopackAsset? _ready;

    public static string Version => typeof(AppUpdates).Assembly.GetName().Version!.ToString(3);

    // Selbst gebaute Versionen aktualisieren sich nicht
    public bool IsAvailable => _manager.IsInstalled;
    public string ActionText { get; private set; } = CheckText;
    public bool IsBusy { get; private set; }
    public bool IsReady => _ready is not null;
    // Die letzte Suche ging schief
    public bool HasFailed { get; private set; }
    // Prozent, nur beim Laden
    public int? Progress { get; private set; }

    public event Action? Changed;

    public AppUpdates(Action exit)
    {
        _exit = exit;
        _timer.Tick += async (_, _) =>
        {
            if (!IsBusy)
                await CheckAsync();
        };
    }

    // Die erste Suche läuft schon vor dem Start, in UpdateOverlay
    public void Start()
    {
        if (IsAvailable)
            _timer.Start();
    }

    // Sucht und lädt ein Update, ein geladenes wird installiert. Gibt die Meldung dazu zurück
    public async Task<string?> RunAsync() => _ready is null ? await CheckAsync() : Install();

    public async Task<string> CheckAsync()
    {
        HasFailed = false;
        Show("Sucht …", isBusy: true);
        string message;
        try
        {
            if (await _manager.CheckForUpdatesAsync() is { } update)
            {
                ShowProgress(0);
                var progress = new Progress<int>(ShowProgress);
                await _manager.DownloadUpdatesAsync(update, ((IProgress<int>)progress).Report);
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
            // Vielleicht liegt noch eins vom letzten Mal bereit
            _ready = _manager.UpdatePendingRestart;
            HasFailed = _ready is null;
            message = _ready is null ? "Update nicht möglich. Bitte später erneut versuchen." : $"Version {_ready.Version} ist geladen.";
        }
        Show(_ready is null ? CheckText : "Update installieren", isBusy: false);
        return message;
    }

    // Beendet die App, sonst gibt es die Meldung zurück
    public string? Install()
    {
        if (_ready is not { } update)
            return null;
        try
        {
            _manager.WaitExitThenApplyUpdates(update, silent: true, restart: true, [InstalledArgument, update.Version.ToString()]);
        }
        catch (Exception)
        {
            return "Installieren nicht möglich. Bitte die App beenden und neu starten.";
        }
        _exit();
        return null;
    }

    private void ShowProgress(int percent)
    {
        // Meldungen können nach dem Ende noch eintreffen
        if (IsBusy)
            Show($"Lädt {percent} %", isBusy: true, percent);
    }

    private void Show(string text, bool isBusy, int? progress = null)
    {
        ActionText = text;
        IsBusy = isBusy;
        Progress = progress;
        Changed?.Invoke();
    }

    public void Dispose() => _timer.Stop();
}
