using System.ComponentModel;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Poe2Helper.ItemCheck;

namespace Poe2Helper.WellOfSouls;

// Zeigt nach Strg+C auf dem Item im Well of Souls, welches Tier die drei Optionen haben.
internal sealed partial class WellCheck : IDisposable
{
    private const int TextZoom = 2;
    private const int HideMs = 50;

    private readonly OnlineCatalog<ModCatalog> _mods = new("WellOfSouls/mods.json", "well-mods.json");
    private readonly ModTiers _tiers;
    private readonly TextScanner _scanner = new();
    private readonly TierOverlay _overlay = new();
    private readonly ResultPopup _note = new();
    private readonly CheckKey _key;
    private bool _isScanning;

    public OnOffSetting OnOff { get; }

    public WellCheck(AppSettings settings, CheckKey key)
    {
        _key = key;
        _tiers = new ModTiers(_mods);
        OnOff = new OnOffSetting(settings.IsWellOn, isOn => settings.Change(() => settings.IsWellOn = isOn));
        key.Use(OnOff);
        key.Copied += Check;
        _mods.Start();
    }

    // Dasselbe Item lässt sich auch im Inventar kopieren
    public bool IsMeant(string text) =>
        OnOff.IsOn && HiddenModPattern().IsMatch(text) && GameWindow.FindActive() is { } game
        && new WellLayout(game).Item.Contains(Cursor.Position);

    private async void Check(string? text)
    {
        if (_isScanning || text is null || !IsMeant(text) || Item.Parse(text) is not { } item || GameWindow.FindActive() is not { } game)
            return;
        var kinds = HiddenModPattern().Matches(text).Select(match => match.Groups["kind"].Value).ToHashSet();
        var layout = new WellLayout(game);
        if (!_scanner.IsAvailable)
        {
            _note.ShowWarning("Texterkennung fehlt in Windows");
            return;
        }
        if (!_key.TryUseScreen())
            return;

        _isScanning = true;
        try
        {
            var options = layout.Options;
            _overlay.WatchInput();
            var tiers = (await ReadAsync(options)).Select(option => _tiers.Find(item, kinds, option)).ToList();
            if (_overlay.IsStillWanted() && GameWindow.FindActive() == game)
                _overlay.ShowTiers(options, tiers);
        }
        catch (Win32Exception)
        {
            _note.ShowWarning("Bildschirm nicht lesbar");
        }
        finally
        {
            _isScanning = false;
        }
    }

    private async Task<IReadOnlyList<string>> ReadAsync(IReadOnlyList<Rectangle> options)
    {
        var area = options.Aggregate(Rectangle.Union);
        // Fenster der App über den Optionen gehen für das Bild kurz weg
        var covering = SideWindow.HideOver(area);
        Bitmap image;
        try
        {
            if (covering.Count > 0)
                await Task.Delay(HideMs);
            image = ScreenCapture.Take(area);
        }
        finally
        {
            SideWindow.ShowAgain(covering);
        }
        using var taken = image;
        var texts = new List<string>();
        foreach (var option in options)
        {
            var part = option with { X = option.X - area.X, Y = option.Y - area.Y };
            using var row = ScreenCapture.Copy(image, part, WellLayout.OptionSize * TextZoom, 0);
            texts.Add(await _scanner.ReadTextAsync(row));
        }
        return texts;
    }

    public void Dispose()
    {
        _mods.Dispose();
        _overlay.Dispose();
        _note.Dispose();
    }

    // So steht ein noch verborgener Mod im kopierten Text
    [GeneratedRegex(@"^Desecrated (?<kind>Prefix|Suffix)\r?$", RegexOptions.Multiline)]
    private static partial Regex HiddenModPattern();
}
