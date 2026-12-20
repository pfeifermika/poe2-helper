using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Poe2Helper.Buffs;

// Zeigt nach der Mana Flask, wie lange Arcane Surge noch läuft.
internal sealed class BuffTimer : IDisposable
{
    // So lange bekommt das Spiel, um den Buff in die Leiste zu setzen
    private const int ScanDelayMs = 400;

    private readonly Bitmap _icon = LoadIcon();
    private readonly BuffScanner _scanner;
    private readonly BuffOverlay _overlay;
    private bool _isScanning;
    private bool _isInGame;

    public GameKey Key { get; }
    public OnOffSetting OnOff { get; }

    public BuffTimer(AppSettings settings, RawKeyboard keyboard)
    {
        _scanner = new BuffScanner(_icon);
        _overlay = new BuffOverlay(_icon, settings);
        Key = new GameKey("Mana Flask", settings.ManaFlaskKey, keyboard,
            combo => settings.Change(() => settings.ManaFlaskKey = combo));
        Key.Pressed += Scan;
        OnOff = new OnOffSetting(settings.IsArcaneSurgeOn, isOn => settings.Change(() => settings.IsArcaneSurgeOn = isOn));
        OnOff.Changed += () =>
        {
            Key.SetActive(_isInGame && OnOff.IsOn);
            if (!OnOff.IsOn)
                _overlay.Stop();
        };
    }

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        Key.SetActive(_isInGame && OnOff.IsOn);
        _overlay.SetInGame(isInGame);
    }

    public void SetMoving(bool isMoving)
    {
        if (isMoving)
            _overlay.StartMoving(GameWindow.Find() ?? Screen.PrimaryScreen!.Bounds);
        else
            _overlay.StopMoving();
    }

    // GGG erlaubt nur ein Bild pro Tastendruck, deshalb zählt die App danach selbst herunter
    private async void Scan()
    {
        if (_isScanning)
            return;

        // Das Spiel rundet die Restzeit auf, deshalb zählt sie ab dem Tastendruck und nicht ab dem Bild
        var pressedAt = DateTime.UtcNow;
        _isScanning = true;
        try
        {
            await Task.Delay(ScanDelayMs);
            if (!OnOff.IsOn || GameWindow.FindActive() is not { } game)
                return;
            List<Rectangle> ownWindows = [.. SideWindow.AreasOver(game), .. _overlay.Visible ? [_overlay.Bounds] : Array.Empty<Rectangle>()];
            if (await _scanner.FindSecondsAsync(game, ownWindows) is { } seconds)
                _overlay.Start(game, pressedAt.AddSeconds(seconds));
            else
                _overlay.Stop();
        }
        catch (Win32Exception)
        {
            // Windows gibt gerade kein Bild her, etwa auf dem Sperrbildschirm
        }
        finally
        {
            _isScanning = false;
        }
    }

    private static Bitmap LoadIcon()
    {
        using var stream = typeof(BuffTimer).Assembly.GetManifestResourceStream("arcane-surge.png")!;
        using var image = new Bitmap(stream);
        return new Bitmap(image);
    }

    public void Dispose()
    {
        Key.Dispose();
        _overlay.Dispose();
        _icon.Dispose();
    }
}
