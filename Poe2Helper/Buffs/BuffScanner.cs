using System.Drawing;
using System.Text.RegularExpressions;

namespace Poe2Helper.Buffs;

// Sucht Arcane Surge in der Buffleiste und liest, wie lange es noch läuft.
internal sealed partial class BuffScanner(Bitmap icon)
{
    private const int DefaultSeconds = 8;
    private const int MaxSeconds = 60;

    // Alle Maße gelten für ein 1440 Pixel hohes Spiel, gemessen ab der Ecke des Icons
    private const float ReferenceHeight = 1440;
    private static readonly RectangleF Core = new(12, 10, 44, 44);
    private static readonly RectangleF TimeLabel = new(6, 74, 56, 20);

    // So vergrößert und mit diesem Rand hat die Texterkennung alle Testbilder richtig gelesen
    private const int TextZoom = 2;
    private const int TextMargin = 40;

    private readonly TextScanner _text = new();

    // Macht genau ein Bild. null heißt, dass der Buff nicht läuft.
    public async Task<int?> FindSecondsAsync(Rectangle game, IReadOnlyList<Rectangle> ownWindows)
    {
        var area = game with { Height = game.Height * 3 / 10 };
        using var bar = ScreenCapture.Take(area);
        // Der eigene Timer zeigt dasselbe Icon, andere Fenster der App können die Leiste verdecken
        using (var graphics = Graphics.FromImage(bar))
        {
            foreach (var window in ownWindows)
                graphics.FillRectangle(Brushes.Black, window with { X = window.X - area.X, Y = window.Y - area.Y });
        }

        var scale = game.Height / ReferenceHeight;
        using var pattern = ScreenCapture.Copy(icon, Core, Size.Round(new SizeF(Core.Width * scale, Core.Height * scale)), 0);
        if (await Task.Run(() => IconSearch.Find(bar, pattern)) is not { } position)
            return null;

        var label = new RectangleF(
            position.X + (TimeLabel.X - Core.X) * scale,
            position.Y + (TimeLabel.Y - Core.Y) * scale,
            TimeLabel.Width * scale,
            TimeLabel.Height * scale);
        using var text = ScreenCapture.Copy(bar, label, Size.Round(TimeLabel.Size * TextZoom), TextMargin);
        return ParseSeconds(await _text.ReadTextAsync(text)) ?? DefaultSeconds;
    }

    private static int? ParseSeconds(string text)
    {
        var match = TimePattern().Match(text);
        if (!match.Success)
            return null;
        var seconds = int.Parse(match.Groups["minutes"].Value) * 60 + int.Parse(match.Groups["seconds"].Value);
        return seconds is > 0 and <= MaxSeconds ? seconds : null;
    }

    // "0:08"
    [GeneratedRegex(@"^(?<minutes>[0-9]{1,2})[^0-9](?<seconds>[0-9]{2})$")]
    private static partial Regex TimePattern();
}
