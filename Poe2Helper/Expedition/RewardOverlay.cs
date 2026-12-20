using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Poe2Helper.Kurse;

namespace Poe2Helper.Expedition;

// Area ist die Zeile im Spiel, ohne Reward ist der Preis unbekannt
internal sealed record RewardRow(Rectangle Area, Reward? Reward);

// Zeigt rechts neben jeder Belohnung ihren Wert.
internal sealed class RewardOverlay : OverlayForm
{
    private const int DurationMs = 20000;
    private const int RowGap = 14;
    private const int TagHeight = 30;
    private const int BlockWidth = 32;
    private const int IconSize = 22;
    private const int PaddingX = 8;

    private sealed record PriceTag(Rectangle Area, Reward? Reward, bool IsBest);

    private IReadOnlyList<PriceTag> _tags = [];
    private Font? _font;

    public void ShowRewards(IReadOnlyList<RewardRow> rows)
    {
        HidePopup();

        var right = rows.Max(row => row.Area.Right);
        // Erst auf den richtigen Monitor, damit DeviceDpi stimmt
        Location = new Point(right, rows[0].Area.Top);
        _font?.Dispose();
        _font = new Font("Bahnschrift", Scaled(17), FontStyle.Bold, GraphicsUnit.Pixel);

        var height = Scaled(TagHeight);
        var width = Scaled(BlockWidth) + 2 * Scaled(PaddingX) + rows.Max(row => MeasureText(TextOf(row.Reward), _font).Width);
        var tops = rows.Select(row => row.Area.Top + (row.Area.Height - height) / 2).ToList();
        Bounds = Rectangle.FromLTRB(
            right + Scaled(RowGap), tops.Min(), right + Scaled(RowGap) + width, tops.Max() + height);

        var best = rows.Count(row => row.Reward is not null) > 1 ? rows.Max(row => row.Reward?.Exalted) : null;
        _tags = rows
            .Select((row, i) => new PriceTag(
                new Rectangle(0, tops[i] - Top, width, height),
                row.Reward,
                best is not null && row.Reward?.Exalted == best))
            .ToList();

        ShowOnly(_tags.Select(tag => tag.Area));
        ShowFor(DurationMs);
    }

    private string TextOf(Reward? reward) => reward is null ? "?" : TextOf(reward.Worth);

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        foreach (var tag in _tags)
            DrawTag(e.Graphics, tag);
    }

    private void DrawTag(Graphics graphics, PriceTag tag)
    {
        var block = tag.Area with { Width = Scaled(BlockWidth) };
        if (tag.Reward is { } reward)
        {
            using (var fill = new SolidBrush(TierColors[reward.Tier]))
                graphics.FillRectangle(fill, block);
            if (Icons.Get(reward.Worth.UnitImage) is { } icon)
                DrawIcon(graphics, icon, block, Scaled(IconSize));
        }

        var text = Rectangle.FromLTRB(block.Right + Scaled(PaddingX), tag.Area.Top, tag.Area.Right, tag.Area.Bottom);
        var ink = tag.IsBest ? Theme.Accent : tag.Reward is null ? Theme.Muted : Theme.Text;
        TextRenderer.DrawText(graphics, TextOf(tag.Reward), _font, text, ink, TextFlags | TextFormatFlags.VerticalCenter);

        var border = tag.IsBest ? Theme.Accent : Theme.Line;
        var edge = Scaled(tag.IsBest ? 2 : 1);
        ControlPaint.DrawBorder(graphics, tag.Area,
            border, edge, ButtonBorderStyle.Solid, border, edge, ButtonBorderStyle.Solid,
            border, edge, ButtonBorderStyle.Solid, border, edge, ButtonBorderStyle.Solid);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _font?.Dispose();
        base.Dispose(disposing);
    }
}
