using System.ComponentModel;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Poe2Helper.Kurse;

namespace Poe2Helper.Expedition;

// Zeigt nach Strg+C die Werte der Belohnungen, wenn das Spiel dabei keinen Text kopiert hat.
internal sealed partial class ExpeditionCheck : IDisposable
{
    // So lange bekommt das Spiel, um ein Item zu kopieren
    private const int CopyWaitMs = 200;
    private const int HideMs = 50;

    private readonly PriceCheck _prices;
    private readonly RawKeyboard _keyboard;
    private readonly ClipboardWatcher _clipboard = new();
    private readonly TextScanner _scanner = new();
    private readonly RewardOverlay _overlay = new();
    private readonly ResultPopup _note = new();
    private bool _isInGame;
    private bool _isActive;
    private bool _hasCopied;
    private bool _isScanning;

    public OnOffSetting OnOff { get; }

    public ExpeditionCheck(PriceCheck prices, AppSettings settings, RawKeyboard keyboard)
    {
        _prices = prices;
        _keyboard = keyboard;
        OnOff = new OnOffSetting(settings.IsExpeditionOn, isOn => settings.Change(() => settings.IsExpeditionOn = isOn));
        OnOff.Changed += Apply;
        _clipboard.TextCopied += _ => _hasCopied = true;
    }

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        Apply();
    }

    private void Apply() => SetActive(_isInGame && OnOff.IsOn);

    private void SetActive(bool isActive)
    {
        if (_isActive == isActive)
            return;
        _isActive = isActive;
        _clipboard.SetActive(isActive);
        if (isActive)
            _keyboard.Pressed += Check;
        else
            _keyboard.Pressed -= Check;
    }

    private void Check(Keys key)
    {
        if (key == Keys.C && _keyboard.IsDown(Keys.ControlKey))
            Scan();
    }

    private async void Scan()
    {
        if (_isScanning)
            return;

        _isScanning = true;
        try
        {
            _hasCopied = false;
            await Task.Delay(CopyWaitMs);
            if (_hasCopied || !_isActive || GameWindow.FindActive() is not { } game)
                return;
            if (!_scanner.IsAvailable)
            {
                _note.ShowWarning("Texterkennung fehlt in Windows");
                return;
            }

            // Eigene Preise dürfen nicht mit aufs Bild
            if (_overlay.Visible || _note.Visible)
            {
                _overlay.HidePopup();
                _note.HidePopup();
                await Task.Delay(HideMs);
            }
            var rows = FindRows(await _scanner.ReadAsync(PanelArea(game)), game.Height);
            // Ohne Meldung, denn auch ein Strg+C neben ein Item landet hier
            if (rows.Count > 0)
                _overlay.ShowRewards(rows);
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

    // Das Fenster klebt links, seine Größe hängt nur von der Höhe des Spiels ab
    private static Rectangle PanelArea(Rectangle game) => new(
        game.X,
        game.Y + (int)(game.Height * 0.09),
        Math.Min(game.Width, (int)(game.Height * 0.55)),
        (int)(game.Height * 0.6));

    // Alle Belohnungen enden rechts an derselben Kante, so fallen Überschrift und anderer Text weg.
    // Was in einer Zeile danach kommt, hat die Texterkennung aus dem Rahmen gelesen.
    private List<RewardRow> FindRows(IReadOnlyList<IReadOnlyList<TextWord>> lines, int gameHeight)
    {
        var tolerance = gameHeight / 100;
        var edges = lines.SelectMany(line => line).Select(word => word.Area.Right).ToList();
        if (edges.Count == 0)
            return [];

        var right = edges.MaxBy(edge => (edges.Count(other => Math.Abs(other - edge) <= tolerance), edge));
        var rows = lines
            .Select(line => line.Where(word => word.Area.Right <= right + tolerance).ToList())
            .Where(words => words.Any(word => word.Area.Right >= right - tolerance))
            .Select(words => new RewardRow(
                words.Select(word => word.Area).Aggregate(Rectangle.Union),
                FindReward(string.Join(' ', words.Select(word => word.Text)))))
            .ToList();
        return rows.Any(row => row.Reward is not null) ? rows : [];
    }

    private Reward? FindReward(string text)
    {
        var match = CountPattern().Match(text);
        return match.Success
            ? _prices.FindReward(match.Groups["name"].Value, int.Parse(LooksLikeOne().Replace(match.Groups["count"].Value, "1")))
            : _prices.FindReward(text, 1);
    }

    public void Dispose()
    {
        SetActive(false);
        _clipboard.Dispose();
        _overlay.Dispose();
        _note.Dispose();
    }

    // "2x Orb of Augmentation", die 1 wird oft als I oder l gelesen
    [GeneratedRegex(@"^(?<count>[0-9Il|]{1,3})\s?[xX×]\s+(?<name>.+)$")]
    private static partial Regex CountPattern();

    [GeneratedRegex("[Il|]")]
    private static partial Regex LooksLikeOne();
}
