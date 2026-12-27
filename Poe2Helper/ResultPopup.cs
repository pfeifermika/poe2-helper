using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Poe2Helper.Kurse;

namespace Poe2Helper;

// Kleines Fenster neben dem Mauszeiger.
internal sealed class ResultPopup : OverlayForm
{
    private const int HitDurationMs = 2000;
    private const int NoteDurationMs = 900;
    private const int BusyDurationMs = 5000;
    private const int ExtraRowDurationMs = 500;

    private const int CursorGap = 22;
    private const int PriceRowHeight = 30;
    private const int PaddingX = 8;
    private const int NotePaddingY = 6;
    private const int ListRowHeight = 24;
    private const int IconSize = 20;
    private const int OptionRowHeight = 40;
    private const int OptionImageSize = 34;
    private const int PriceBlockWidth = 36;
    private const int PriceIconSize = 26;
    private const int ListBlockWidth = 28;
    private const int Border = 1;
    private const int PieceGap = 5;

    private const int FewListings = 5;

    private sealed record Piece(string Text, Color Ink, Font Font, bool IsRight = false, Bitmap? Icon = null, int Size = IconSize);

    // Farbiger Block links mit dem Icon der Einheit
    private sealed record Block(Color Fill, Bitmap? Icon);

    private sealed record Row(int Height, IReadOnlyList<Piece> Pieces, Block? Block = null);

    private IReadOnlyList<Row> _rows = [];
    private bool _isList;
    private Color _borderColor;
    private string _text = "";
    private Font? _priceFont;
    private Font? _textFont;
    private Font? _boldFont;

    public void ShowNote(string text) => ShowPopup(text, NoteDurationMs);

    // Bleibt, bis das Ergebnis da ist
    public void ShowBusy(string text) => ShowPopup(text, BusyDurationMs);

    public void ShowWarning(string text) => ShowPopup(text, HitDurationMs);

    public void ShowPrice(ItemPrice price)
    {
        ShowRows(CreateRows, price.Tier, isList: false, HitDurationMs);

        List<Row> CreateRows()
        {
            var ink = price.Tier == ValueTier.Low ? Theme.Text : TierColors[price.Tier];
            var rows = new List<Row> { new(PriceRowHeight, [new Piece(TextOf(price.Each), ink, _priceFont!)], BlockOf(price)) };
            if (price.Total is { } total)
            {
                rows.Add(new Row(ListRowHeight,
                [
                    new Piece($"{price.Stack} Stück", Theme.Muted, _textFont!),
                    new Piece(total.Number, Theme.Text, _textFont!),
                    new Piece(total.UnitName, Theme.Muted, _textFont!, Icon: Icons.Get(total.UnitImage)),
                ]));
            }
            if (ListingsPiece(price) is { } listings)
                rows.Add(new Row(ListRowHeight, [listings]));
            return rows;
        }
    }

    // Die Optionen sind nach Wert sortiert, der Rahmen richtet sich nach der besten
    public void ShowOptions(IReadOnlyList<UniqueOption> options)
    {
        ShowRows(() => options.Select(CreateRow).ToList(), options[0].Price.Tier, isList: true,
            HitDurationMs + (options.Count - 1) * ExtraRowDurationMs);

        Row CreateRow(UniqueOption option)
        {
            var font = option.Price.Tier == ValueTier.High ? _boldFont! : _textFont!;
            var pieces = new List<Piece>
            {
                new("", Theme.Text, font, Icon: Icons.Get(option.Image), Size: OptionImageSize),
                new(option.Name, Theme.Text, font),
                new(TextOf(option.Price.Each), Theme.Text, font, IsRight: true),
            };
            if (ListingsPiece(option.Price) is { } listings)
                pieces.Add(listings);
            return new Row(OptionRowHeight, pieces, BlockOf(option.Price));
        }
    }

    private Block BlockOf(ItemPrice price) => new(TierColors[price.Tier], Icons.Get(price.Each.UnitImage));

    private Piece? ListingsPiece(ItemPrice price) => price.Listings < FewListings
        ? new Piece(price.Listings == 1 ? "nur 1 Angebot" : $"nur {price.Listings} Angebote", Theme.Muted, _textFont!)
        : null;

    private void ShowRows(Func<List<Row>> createRows, ValueTier tier, bool isList, int durationMs)
    {
        _isList = isList;
        _borderColor = tier == ValueTier.Low ? Theme.Line : TierColors[tier];
        ShowPopup("", durationMs, createRows);
    }

    private void ShowPopup(string text, int durationMs, Func<List<Row>>? createRows = null)
    {
        HidePopup();
        _text = text;

        var cursor = Cursor.Position;
        // Erst auf den richtigen Monitor, damit DeviceDpi stimmt
        Location = cursor;
        UpdateFonts();
        _rows = createRows?.Invoke() ?? [];

        var size = Measure();
        var screen = Screen.FromPoint(cursor).Bounds;
        var gap = Scaled(CursorGap);
        var x = cursor.X + gap + size.Width <= screen.Right ? cursor.X + gap : cursor.X - gap - size.Width;
        var y = cursor.Y + gap + size.Height <= screen.Bottom ? cursor.Y + gap : cursor.Y - gap - size.Height;
        Bounds = new Rectangle(new Point(x, y), size);

        ShowFor(durationMs);
    }

    private void UpdateFonts()
    {
        _priceFont?.Dispose();
        _textFont?.Dispose();
        _boldFont?.Dispose();
        _priceFont = new Font("Bahnschrift", Scaled(20), FontStyle.Bold, GraphicsUnit.Pixel);
        _textFont = new Font("Segoe UI", Scaled(13), FontStyle.Regular, GraphicsUnit.Pixel);
        _boldFont = new Font("Segoe UI Semibold", Scaled(13), FontStyle.Regular, GraphicsUnit.Pixel);
    }

    private int WidthOf(Piece piece) => piece.Icon is null ? MeasureText(piece.Text, piece.Font).Width : Scaled(piece.Size);

    // Nur die Liste hat gemeinsame Spalten, unter einem Einzelpreis steht jede Zeile für sich
    private int[] WidthsOf(Row row) => !_isList
        ? row.Pieces.Select(WidthOf).ToArray()
        : Enumerable.Range(0, row.Pieces.Count)
            .Select(column => _rows.Where(other => column < other.Pieces.Count).Max(other => WidthOf(other.Pieces[column])))
            .ToArray();

    private int BlockWidth => Scaled(_isList ? ListBlockWidth : PriceBlockWidth);

    private Size Measure()
    {
        if (_rows.Count > 0)
        {
            var width = _rows.Max(row => WidthsOf(row).Sum() + (row.Pieces.Count - 1) * Scaled(PieceGap));
            return new Size(
                2 * Border + BlockWidth + width + 2 * Scaled(PaddingX),
                2 * Border + _rows.Sum(row => Scaled(row.Height)));
        }

        var text = MeasureText(_text, _textFont!);
        return new Size(text.Width + 2 * Scaled(PaddingX), text.Height + 2 * Scaled(NotePaddingY));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_rows.Count > 0)
        {
            DrawRows(e.Graphics);
            return;
        }
        ControlPaint.DrawBorder(e.Graphics, ClientRectangle, Theme.Line, ButtonBorderStyle.Solid);
        TextRenderer.DrawText(e.Graphics, _text, _textFont, ClientRectangle, Theme.Muted,
            TextFlags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private void DrawRows(Graphics graphics)
    {
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;

        var y = Border;
        foreach (var row in _rows)
        {
            var height = Scaled(row.Height);
            if (row.Block is { } block)
                DrawBlock(graphics, block, new Rectangle(Border, y, BlockWidth, _isList ? height : ClientSize.Height - 2 * Border));

            var columns = WidthsOf(row);
            var x = Border + BlockWidth + Scaled(PaddingX);
            for (var i = 0; i < columns.Length; i++)
            {
                DrawPiece(graphics, row.Pieces[i], new Rectangle(x, y, columns[i], height));
                x += columns[i] + Scaled(PieceGap);
            }
            y += height;
        }
        ControlPaint.DrawBorder(graphics, ClientRectangle, _borderColor, ButtonBorderStyle.Solid);
    }

    private void DrawBlock(Graphics graphics, Block block, Rectangle area)
    {
        using (var fill = new SolidBrush(block.Fill))
            graphics.FillRectangle(fill, area);
        if (block.Icon is { } icon)
            DrawIcon(graphics, icon, area, Scaled(_isList ? IconSize : PriceIconSize));
    }

    private void DrawPiece(Graphics graphics, Piece piece, Rectangle area)
    {
        if (piece.Icon is { } icon)
        {
            DrawIcon(graphics, icon, area, Scaled(piece.Size));
            return;
        }
        var align = piece.IsRight ? TextFormatFlags.Right : TextFormatFlags.Left;
        TextRenderer.DrawText(graphics, piece.Text, piece.Font, area, piece.Ink, TextFlags | TextFormatFlags.VerticalCenter | align);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _priceFont?.Dispose();
            _textFont?.Dispose();
            _boldFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}
