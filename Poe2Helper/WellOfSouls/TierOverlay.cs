using System.Drawing;
using System.Windows.Forms;

namespace Poe2Helper.WellOfSouls;

// Zeigt rechts neben jeder Option ihr Tier und den möglichen Bereich.
internal sealed class TierOverlay : OverlayForm
{
    private const int DurationMs = 20000;
    private const int Gap = 14;
    private const int TagHeight = 40;
    private const int PaddingX = 12;
    private const int RangeGap = 10;

    private static readonly Color WarningColor = ColorTranslator.FromHtml("#FFC2A8");

    private sealed record TierTag(
        Rectangle Area, string Label, Rectangle LabelArea, string Range, Rectangle RangeArea, Color Ink, Color Border);

    private IReadOnlyList<TierTag> _tags = [];
    private Font? _font;
    private Font? _rangeFont;

    // Ohne Tier wurde die Option nicht erkannt
    public void ShowTiers(IReadOnlyList<Rectangle> options, IReadOnlyList<ModTier?> tiers)
    {
        HidePopup();

        // Erst auf den richtigen Monitor, damit DeviceDpi stimmt
        Location = new Point(options[0].Right, options[0].Top);
        _font?.Dispose();
        _font = new Font("Bahnschrift", Scaled(24), FontStyle.Bold, GraphicsUnit.Pixel);
        _rangeFont?.Dispose();
        _rangeFont = new Font("Bahnschrift", Scaled(24), FontStyle.Regular, GraphicsUnit.Pixel);

        var height = Scaled(TagHeight);
        var tops = options.Select(option => option.Top + (option.Height - height) / 2).ToList();
        _tags = tiers.Select((tier, i) => CreateTag(tier, tops[i] - tops[0], height)).ToList();
        Bounds = new Rectangle(
            options[0].Right + Scaled(Gap), tops[0], _tags.Max(tag => tag.Area.Width), tops[^1] + height - tops[0]);

        ShowOnly(_tags.Select(tag => tag.Area));
        ShowFor(DurationMs);
    }

    private TierTag CreateTag(ModTier? tier, int top, int height)
    {
        var label = tier?.Label ?? "Nicht erkannt";
        var range = tier?.Range ?? "";
        var labelArea = new Rectangle(Scaled(PaddingX), top, label.Length > 0 ? MeasureText(label, _font!).Width : 0, height);
        var gap = label.Length > 0 && range.Length > 0 ? Scaled(RangeGap) : 0;
        var rangeArea = new Rectangle(
            labelArea.Right + gap, top, range.Length > 0 ? MeasureText(range, _rangeFont!).Width : 0, height);

        var isBest = tier is { IsBest: true };
        return new TierTag(
            new Rectangle(0, top, rangeArea.Right + Scaled(PaddingX), height),
            label, labelArea, range, rangeArea,
            isBest ? Theme.Accent : tier is null ? WarningColor : Theme.Text,
            isBest ? Theme.Accent : Theme.Line);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        foreach (var tag in _tags)
        {
            TextRenderer.DrawText(
                e.Graphics, tag.Label, _font, tag.LabelArea, tag.Ink, TextFlags | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(
                e.Graphics, tag.Range, _rangeFont, tag.RangeArea, Theme.Text, TextFlags | TextFormatFlags.VerticalCenter);
            ControlPaint.DrawBorder(e.Graphics, tag.Area, tag.Border, ButtonBorderStyle.Solid);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font?.Dispose();
            _rangeFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
