using System.Windows.Controls;
using System.Windows.Media;

namespace Poe2Helper;

// Zeigt beim Start der App die Suche nach Updates und installiert ein gefundenes gleich.
internal sealed class UpdateOverlay : MirrorOverlay
{
    private static readonly TimeSpan ShortestSearch = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan LongestSearch = TimeSpan.FromSeconds(8);
    // Danach lädt die App ohne Anzeige weiter
    private static readonly TimeSpan LongestLoad = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ResultTime = TimeSpan.FromSeconds(1.2);

    private readonly AppUpdates _updates;
    private readonly TextBlock _status;
    private readonly MirrorBody _body = new(isGray: true);

    public UpdateOverlay(AppUpdates updates)
    {
        _updates = updates;
        _status = new TextBlock { FontSize = 16, Foreground = (Brush)FindResource("MutedBrush") };
        _body.Add(_status, 0.6);
        Content = _body;
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle screen, double scale) =>
        new((int)(screen.Width - Width * scale) / 2, (int)(screen.Height - Height * scale) / 2);

    public async Task SearchAsync()
    {
        if (!_updates.IsAvailable)
        {
            await ShowResultAsync("Selbst gebaut");
            return;
        }

        _status.Text = "Sucht Updates";
        _body.Shine(0.45, isForever: true);
        Open();
        _updates.Changed += ShowProgress;
        var check = _updates.CheckAsync();
        await Task.WhenAll(Task.WhenAny(check, Task.Delay(LongestSearch)), Task.Delay(ShortestSearch));
        if (!check.IsCompleted && _updates.Progress is not null)
            await Task.WhenAny(check, Task.Delay(LongestLoad));
        _updates.Changed -= ShowProgress;

        if (!check.IsCompleted)
        {
            if (_updates.Progress is null)
                await ShowProblemAsync("Updates nicht erreichbar");
            else
                Vanish();
        }
        else if (_updates.IsReady)
        {
            await InstallAsync();
        }
        else if (_updates.HasFailed)
        {
            await ShowProblemAsync("Updates nicht erreichbar");
        }
        else
        {
            await ShowResultAsync("Aktuell");
        }
    }

    // Nach dem Installieren startet die App neu
    public Task ShowInstalledAsync(string version) => version == AppUpdates.Version
        ? ShowResultAsync($"Version {version}")
        : ShowProblemAsync("Update nicht möglich");

    private async Task InstallAsync()
    {
        _status.Text = "Installiert";
        _body.Fill(1);
        await Task.Delay(ResultTime);
        // Mitten im Spiel startet die App nicht von selbst neu, das Update wartet dann in den Einstellungen
        if (GameWindow.Find() is not null)
            Vanish();
        else if (_updates.Install() is not null)
            await ShowProblemAsync("Update nicht möglich");
    }

    private void ShowProgress()
    {
        if (_updates.Progress is not { } percent)
            return;
        _status.Text = $"Lädt {percent} %";
        _body.Fill(percent / 100.0);
    }

    private async Task ShowResultAsync(string text)
    {
        _status.Text = text;
        Open();
        _body.Fill(1);
        _body.Shine(0.2);
        await Task.Delay(ResultTime);
        Vanish();
    }

    private async Task ShowProblemAsync(string text)
    {
        _status.Text = text;
        _status.Foreground = (Brush)FindResource("ErrorBrush");
        Open();
        await Task.Delay(ResultTime + ResultTime);
        Vanish();
    }

    private void Open()
    {
        if (System.Windows.Forms.Screen.PrimaryScreen is { } screen)
            ShowOver(screen.WorkingArea);
    }
}
