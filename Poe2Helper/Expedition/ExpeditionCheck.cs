using System.ComponentModel;
using System.Drawing;
using System.Text.RegularExpressions;
using Poe2Helper.Kurse;

namespace Poe2Helper.Expedition;

// Zeigt die Werte der Belohnungen, wenn das Spiel beim Prüfen kein Item kopiert hat.
internal sealed partial class ExpeditionCheck : IDisposable
{
    private const int HideMs = 50;
    private const string Title = "runeshape";
    // Die verzierte Schrift der Überschrift liest die Texterkennung oft falsch
    private const int TitleMistakes = 3;

    private readonly PriceCheck _prices;
    private readonly TextScanner _scanner = new();
    private readonly RewardOverlay _overlay = new();
    private readonly ResultPopup _note = new();
    private readonly CheckKey _key;
    private bool _isScanning;

    public OnOffSetting OnOff { get; }

    public ExpeditionCheck(PriceCheck prices, AppSettings settings, CheckKey key)
    {
        _prices = prices;
        _key = key;
        OnOff = new OnOffSetting(settings.IsExpeditionOn, isOn => settings.Change(() => settings.IsExpeditionOn = isOn));
        key.Use(OnOff);
        key.Copied += text =>
        {
            if (text is null)
                Scan();
        };
    }

    public void SetInGame(bool isInGame)
    {
        if (!isInGame)
            _overlay.HidePopup();
    }

    private async void Scan()
    {
        if (_isScanning || !OnOff.IsOn)
            return;

        _isScanning = true;
        try
        {
            if (GameWindow.FindActive() is not { } game)
                return;
            if (!_scanner.IsAvailable)
            {
                _note.ShowWarning("Texterkennung fehlt in Windows");
                return;
            }

            if (!_key.TryUseScreen())
                return;

            // Eigene Preise und Fenster dürfen nicht mit aufs Bild
            var area = PanelArea(game);
            var covering = SideWindow.HideOver(area);
            Bitmap taken;
            try
            {
                var isCovered = _overlay.Visible || _note.Visible || covering.Count > 0;
                _overlay.HidePopup();
                _note.HidePopup();
                _overlay.WatchInput();
                if (isCovered)
                    await Task.Delay(HideMs);
                taken = ScreenCapture.Take(area);
            }
            finally
            {
                SideWindow.ShowAgain(covering);
            }
            using var image = taken;
            _note.ShowBusy("Liest …");
            var lines = await _scanner.ReadAsync(image, area.Location);
            var isWanted = _overlay.IsStillWanted() && GameWindow.FindActive() == game;
            _note.HidePopup();
            if (!isWanted)
                return;

            var found = FindRewards(lines, game.Height);
            if (found.Count > 0 && !_prices.HasRates)
            {
                _note.ShowWarning("Kurse noch nicht geladen");
                return;
            }

            var rows = found.Select(row => CreateRow(row.Area, row.Text)).ToList();
            var isRead = rows.Any(row => row.Missing is not MissingPrice.Unread);
            if (isRead)
                _overlay.ShowRewards(rows);
            else
                _note.ShowNote("Keine Belohnungen erkannt");

            if (rows.Any(row => row.Missing is MissingPrice.Unread) || rows.Count == 0 && HasTitle(lines))
                await UnreadPanels.SaveAsync(image, lines, rows);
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
    private static List<(Rectangle Area, string Text)> FindRewards(IReadOnlyList<IReadOnlyList<TextWord>> lines, int gameHeight)
    {
        var tolerance = gameHeight / 100;
        var edges = lines.SelectMany(line => line).Select(word => word.Area.Right).ToList();
        if (edges.Count == 0)
            return [];

        var right = edges.MaxBy(edge => (edges.Count(other => Math.Abs(other - edge) <= tolerance), edge));
        var found = lines
            .Select(line => line.Where(word => word.Area.Right <= right + tolerance).ToList())
            .Where(words => words.Any(word => word.Area.Right >= right - tolerance))
            .Select(words => (Area: words.Select(word => word.Area).Aggregate(Rectangle.Union), Text: string.Join(' ', words.Select(word => word.Text))))
            .ToList();
        // Belohnungen stehen immer mit Anzahl da, Listen wie im Currency Exchange nicht
        return found.Any(row => CountPattern().IsMatch(row.Text)) ? found : [];
    }

    private static bool HasTitle(IReadOnlyList<IReadOnlyList<TextWord>> lines) =>
        lines.SelectMany(line => line).Any(word => TextDistance.Between(word.Text.ToLowerInvariant(), Title) <= TitleMistakes);

    private RewardRow CreateRow(Rectangle area, string text)
    {
        var match = CountPattern().Match(text);
        var name = match.Success ? match.Groups["name"].Value : text;
        var count = match.Success ? int.Parse(LooksLikeOne().Replace(match.Groups["count"].Value, "1")) : 1;
        var reward = _prices.FindReward(name, count);
        return new RewardRow(area, text, reward, reward is null ? _prices.WhyMissing(name) : null);
    }

    public void Dispose()
    {
        _overlay.Dispose();
        _note.Dispose();
    }

    // "2x Orb of Augmentation", die 1 wird oft als I oder l gelesen
    [GeneratedRegex(@"^(?<count>[0-9Il|]{1,3})\s?[xX×]\s+(?<name>.+)$")]
    private static partial Regex CountPattern();

    [GeneratedRegex("[Il|]")]
    private static partial Regex LooksLikeOne();
}
