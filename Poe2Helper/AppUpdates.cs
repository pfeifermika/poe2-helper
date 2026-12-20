using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace Poe2Helper;

// Lädt neue Versionen von GitHub. Installiert werden sie von Velopack beim nächsten Start.
internal sealed class AppUpdates : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly UpdateManager _manager = new(
        new GithubSource("https://github.com/pfeifermika/poe2-helper", accessToken: null, prerelease: false));
    private readonly DispatcherTimer _timer = new();

    public static string Version => typeof(AppUpdates).Assembly.GetName().Version!.ToString(3);

    public AppUpdates() => _timer.Tick += (_, _) => Check();

    // Selbst gebaute Versionen aktualisieren sich nicht
    public void Start()
    {
        if (_manager.IsInstalled)
            _timer.Start();
    }

    private async void Check()
    {
        _timer.Interval = CheckInterval;
        try
        {
            if (await _manager.CheckForUpdatesAsync() is { } update)
                await _manager.DownloadUpdatesAsync(update);
        }
        catch (Exception)
        {
            // Ohne Internet oder bei einem Fehler zählt der nächste Versuch
        }
    }

    public void Dispose() => _timer.Stop();
}
