using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Poe2Helper.Kurse;

namespace Poe2Helper.Expedition;

// Area ist die Zeile im Spiel, Text das Gelesene, Missing der Grund für einen fehlenden Preis
internal sealed record RewardRow(Rectangle Area, string Text, Reward? Reward, MissingPrice? Missing);

// Zeigt rechts neben jeder Belohnung ihren Wert oder warum er fehlt.
internal sealed class RewardOverlay : OverlayForm
{
    private const int DurationMs = 20000;
    private const int RowGap = 14;
    private const int TagHeight = 30;
    private const int BlockWidth = 32;
    private const int IconSize = 22;
    private const int PaddingX = 8;

    private sealed record PriceTag(Rectangle Area, RewardRow Row, bool IsBest);

    private IReadOnlyList<PriceTag> _tags = [];
    private Font? _font;
    private Font? _noteFont;

    // Laufen und Skills lassen die Preise stehen
    protected override bool ClosesOn(Keys key) =>
        key is Keys.Escape or Keys.LButton or Keys.RButton or Keys.MButton or Keys.XButton1 or Keys.XButton2;

    public void ShowRewards(IReadOnlyList<RewardRow> rows)
    {
        HidePopup();

        var right = rows.Max(row => row.Area.Right);
        // Erst auf den richtigen Monitor, damit DeviceDpi stimmt
        Location = new Point(right, rows[0].Area.Top);
        _font?.Dispose();
        _font = new Font("Bahnschrift", Scaled(17), FontStyle.Bold, GraphicsUnit.Pixel);
        _noteFont?.Dispose();
        _noteFont = new Font("Segoe UI", Scaled(13), FontStyle.Regular, GraphicsUnit.Pixel);

        var height = Scaled(TagHeight);
        // Preise sind alle gleich breit, Hinweise nur so breit wie nötig
        var priceWidth = Scaled(BlockWidth) + rows.Where(row => row.Reward is not null).Select(TextWidth).DefaultIfEmpty().Max();
        var widths = rows.Select(row => row.Reward is null ? TextWidth(row) : priceWidth).ToList();
        var tops = rows.Select(row => row.Area.Top + (row.Area.Height - height) / 2).ToList();
        Bounds = Rectangle.FromLTRB(
            right + Scaled(RowGap), tops.Min(), right + Scaled(RowGap) + widths.Max(), tops.Max() + height);

        var best = rows.Count(row => row.Reward is not null) > 1 ? rows.Max(row => row.Reward?.Exalted) : null;
        _tags = rows
            .Select((row, i) => new PriceTag(
                new Rectangle(0, tops[i] - Top, widths[i], height),
                row,
                best is not null && row.Reward?.Exalted == best))
            .ToList();

        ShowOnly(_tags.Select(tag => tag.Area));
        ShowFor(DurationMs);

        int TextWidth(RewardRow row) => 2 * Scaled(PaddingX) + MeasureText(TextOf(row), FontOf(row)).Width;
    }

    private Font FontOf(RewardRow row) => row.Reward is null ? _noteFont! : _font!;

    private string TextOf(RewardRow row) => row switch
    {
        { Reward: { } reward } => (reward.IsUncertain ? "~" : "") + TextOf(reward.Worth),
        { Missing: MissingPrice.Untraded } => "kein Handel",
        { Missing: MissingPrice.DependsOnLevel } => "je nach Level",
        _ => "nicht gelesen",
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        foreach (var tag in _tags)
            DrawTag(e.Graphics, tag);
    }

    private void DrawTag(Graphics graphics, PriceTag tag)
    {
        var block = tag.Area with { Width = tag.Row.Reward is null ? 0 : Scaled(BlockWidth) };
        if (tag.Row.Reward is { } reward)
        {
            using (var fill = new SolidBrush(TierColors[reward.Tier]))
                graphics.FillRectangle(fill, block);
            if (Icons.Get(reward.Worth.UnitImage) is { } icon)
                DrawIcon(graphics, icon, block, Scaled(IconSize));
        }

        var text = Rectangle.FromLTRB(block.Right + Scaled(PaddingX), tag.Area.Top, tag.Area.Right, tag.Area.Bottom);
        var ink = tag.IsBest ? Theme.Accent : tag.Row.Reward is null ? Theme.Muted : Theme.Text;
        TextRenderer.DrawText(graphics, TextOf(tag.Row), FontOf(tag.Row), text, ink, TextFlags | TextFormatFlags.VerticalCenter);

        var border = tag.IsBest ? Theme.Accent : Theme.Line;
        var edge = Scaled(tag.IsBest ? 2 : 1);
        ControlPaint.DrawBorder(graphics, tag.Area,
            border, edge, ButtonBorderStyle.Solid, border, edge, ButtonBorderStyle.Solid,
            border, edge, ButtonBorderStyle.Solid, border, edge, ButtonBorderStyle.Solid);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font?.Dispose();
            _noteFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
