using System.Windows.Controls;
using System.Windows.Media;

namespace Poe2Helper;

// Sucht vor dem Start der App nach Updates und installiert ein gefundenes. Der Mirror bleibt, bis die App bereit ist.
internal sealed class UpdateOverlay : MirrorOverlay
{
    private static readonly TimeSpan ShortestSearch = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongestSearch = TimeSpan.FromSeconds(8);
    // So lange darf der Fortschritt stehen bleiben, geschätzt
    private static readonly TimeSpan LongestStall = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan FillTime = TimeSpan.FromSeconds(0.4);
    private static readonly TimeSpan InstalledTime = TimeSpan.FromSeconds(0.8);
    private static readonly TimeSpan ReadyTime = TimeSpan.FromSeconds(0.9);
    private static readonly TimeSpan ProblemTime = TimeSpan.FromSeconds(1.8);
    private static readonly TimeSpan VanishTime = TimeSpan.FromSeconds(0.5);

    private readonly AppUpdates _updates;
    private readonly TextBlock _status;
    private readonly MirrorBody _body = new(isGray: true);
    private int _steps;
    private bool _hasProblem;

    public UpdateOverlay(AppUpdates updates)
    {
        _updates = updates;
        _status = new TextBlock { FontSize = 16, Foreground = (Brush)FindResource("MutedBrush") };
        _body.Add(_status, 0.6);
        Content = _body;
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle screen, double scale) =>
        new((int)(screen.Width - Width * scale) / 2, (int)(screen.Height - Height * scale) / 2);

    // Bei true endet die App gerade und startet mit der neuen Version wieder.
    // installed: die Version, für deren Installation sie schon neu gestartet ist
    public async Task<bool> UpdateAsync(string? installed)
    {
        if (System.Windows.Forms.Screen.PrimaryScreen is { } screen)
            ShowOver(screen.WorkingArea);

        if (installed is not null)
            // Nicht nochmal suchen, sonst startet die App nach einer gescheiterten Installation endlos neu
            await (installed == AppUpdates.Version ? ShowAsync($"Version {installed}") : ShowProblemAsync("Update nicht möglich"));
        else if (!_updates.IsAvailable)
            await ShowAsync("Selbst gebaut");
        else if (!await SearchAsync())
            await ShowProblemAsync(_steps == 0 ? "Updates nicht erreichbar" : "Update nicht möglich");
        else if (!_updates.IsReady)
            await ShowAsync("Aktuell");
        else if (await InstallAsync())
            return true;
        else
            await ShowProblemAsync("Update nicht möglich");
        return false;
    }

    // Die App ist bereit
    public async Task FinishAsync()
    {
        _body.Shine(0);
        await Task.Delay(_hasProblem ? ProblemTime : ReadyTime);
        Vanish();
        await Task.Delay(VanishTime);
    }

    // false, wenn die Suche oder der Download nicht klappt
    private async Task<bool> SearchAsync()
    {
        _status.Text = "Sucht Updates";
        _body.Shine(0.45, isForever: true);
        _updates.Changed += ShowProgress;
        var check = _updates.CheckAsync();
        await Task.WhenAll(Task.WhenAny(check, Task.Delay(LongestSearch)), Task.Delay(ShortestSearch));
        // Ein gefundenes Update darf dauern, solange es vorangeht
        for (var steps = -1; !check.IsCompleted && _updates.Progress is not null && steps != _steps;)
        {
            steps = _steps;
            await Task.WhenAny(check, Task.Delay(LongestStall));
        }
        _updates.Changed -= ShowProgress;
        return check.IsCompleted && !_updates.HasFailed;
    }

    private async Task<bool> InstallAsync()
    {
        _status.Text = "Installiert";
        _body.Fill(1);
        await Task.Delay(InstalledTime);
        return _updates.Install() is null;
    }

    private void ShowProgress()
    {
        if (_updates.Progress is not { } percent)
            return;
        _steps++;
        _status.Text = $"Lädt {percent} %";
        _body.Fill(percent / 100.0);
    }

    // Danach baut sich die App auf, so lange steht das Bild still
    private Task ShowAsync(string text)
    {
        _status.Text = text;
        _body.StopShine();
        _body.Fill(1);
        return Task.Delay(FillTime);
    }

    private Task ShowProblemAsync(string text)
    {
        _hasProblem = true;
        _status.Foreground = (Brush)FindResource("ErrorBrush");
        return ShowAsync(text);
    }
}
