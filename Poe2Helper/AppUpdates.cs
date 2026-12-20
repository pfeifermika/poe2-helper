using System.Windows.Forms;
using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace Poe2Helper;

// Lädt neue Versionen von GitHub. Velopack installiert sie beim nächsten Start oder sofort über das Tray-Menü.
internal sealed class AppUpdates : IDisposable
{
    private const string CheckText = "Auf Updates prüfen";

    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly UpdateManager _manager = new(
        new GithubSource("https://github.com/pfeifermika/poe2-helper", accessToken: null, prerelease: false));
    private readonly DispatcherTimer _timer = new();
    private readonly Action _exit;
    private VelopackAsset? _ready;

    public ToolStripMenuItem MenuItem { get; }

    public event Action<string>? Notified;

    public static string Version => typeof(AppUpdates).Assembly.GetName().Version!.ToString(3);

    public AppUpdates(Action exit)
    {
        _exit = exit;
        MenuItem = new ToolStripMenuItem(CheckText, null, (_, _) => OnClick()) { Visible = _manager.IsInstalled };
        _timer.Tick += (_, _) => Check(isManual: false);
    }

    // Selbst gebaute Versionen aktualisieren sich nicht
    public void Start()
    {
        if (_manager.IsInstalled)
            _timer.Start();
    }

    private void OnClick()
    {
        if (_ready is null)
            Check(isManual: true);
        else
            Restart(_ready);
    }

    private async void Check(bool isManual)
    {
        _timer.Interval = CheckInterval;
        if (!MenuItem.Enabled)
            return;

        MenuItem.Enabled = false;
        MenuItem.Text = "Sucht Updates …";
        string message;
        try
        {
            if (await _manager.CheckForUpdatesAsync() is { } update)
            {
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
        MenuItem.Text = _ready is null ? CheckText : $"Neu starten für {_ready.Version}";
        MenuItem.Enabled = true;
        if (isManual)
            Notified?.Invoke(message);
    }

    private void Restart(VelopackAsset update)
    {
        try
        {
            _manager.WaitExitThenApplyUpdates(update, silent: true, restart: true);
        }
        catch (Exception)
        {
            Notified?.Invoke("Neustart nicht möglich. Bitte die App beenden und neu starten.");
            return;
        }
        _exit();
    }

    public void Dispose() => _timer.Stop();
}
