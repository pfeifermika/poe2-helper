using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Keys = System.Windows.Forms.Keys;

namespace Poe2Helper.Temple;

// Zeichnet den Plan direkt auf Karten und Felder. Klicks gehen durch ans Spiel, das Fenster schaut nur, wohin sie gehen.
internal sealed class TempleMarks : SideWindow
{
    private const int WatchMs = 40;
    private const int Side = 9;

    private readonly Layer _layer = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(WatchMs) };
    private System.Drawing.Rectangle _game;
    private bool _wasDown;

    // Beim Drücken und beim Loslassen, Karten lassen sich vielleicht auch ziehen
    public event Action<int, bool>? TileClicked;

    // Der Nutzer schließt die Konsole oder startet den Tempel
    public event Action? ConsoleLeft;

    protected override WindowOffset? SavedPosition
    {
        get => null;
        set { }
    }

    protected override bool IsClickThrough => true;

    public TempleMarks()
    {
        Title = "PoE2 Helper";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        Content = _layer;
        _watch.Tick += (_, _) => Watch();
        IsVisibleChanged += (_, _) =>
        {
            _wasDown = KeyState.IsDown(Keys.LButton);
            _watch.IsEnabled = IsVisible;
        };
    }

    public void ShowPlan(TemplePlan plan, IReadOnlySet<int> done, System.Drawing.Rectangle game)
    {
        _game = game;
        _layer.Show(plan, done);
        ShowOver(game);
    }

    // Mitte eines Felds auf dem Bildschirm
    public System.Drawing.Point FindTile(int tile)
    {
        var center = _layer.CenterOf(tile);
        return new System.Drawing.Point(_game.X + (int)center.X, _game.Y + (int)center.Y);
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale) => new(0, 0);

    protected override void Fit(System.Drawing.Rectangle game, double scale)
    {
        Width = game.Width / scale;
        Height = game.Height / scale;
        _layer.PixelScale = scale;
    }

    private void Watch()
    {
        var cursor = System.Windows.Forms.Cursor.Position;
        var isDown = KeyState.IsDown(Keys.LButton);
        var isClick = isDown != _wasDown;
        _wasDown = isDown;

        var isOverApp = AreasOver(new System.Drawing.Rectangle(cursor, new System.Drawing.Size(1, 1)), this).Count > 0;
        var x = cursor.X - _game.X;
        var y = cursor.Y - _game.Y;
        var tile = isOverApp ? null : _layer.TileAt(x, y);
        _layer.Hover(tile);
        if (!isClick || isOverApp)
            return;
        if (tile is { } clicked)
            TileClicked?.Invoke(clicked, isDown);
        else if (isDown && _layer.IsExit(x, y))
            ConsoleLeft?.Invoke();
    }

    private sealed class Layer : FrameworkElement
    {
        // Zeichen aus der Symbolschrift von Windows
        private const string Check = "\uE73E";
        private const string Again = "\uE72C";
        private static readonly Dictionary<string, string> Signs = new()
        {
            ["upgrade"] = "\uE74A", ["lock"] = "\uE72E", ["extra"] = "\uE710", ["reward"] = Again,
        };

        // Karten und Medaillons im Verhältnis zu einem Feld, gemessen vom Temple Solver
        private const double CardSize = 2.2;
        private const double CardRadius = 1.09;
        private const double MedallionSize = 1.82;
        private const double MedallionDrop = 0.17;
        private const double Flat = 0.84;

        private static readonly Typeface NumberFace = new(new FontFamily("Bahnschrift"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        private static readonly Typeface SignFace = new("Segoe MDL2 Assets");
        private static readonly Typeface TextFace = new("Segoe UI");
        private static readonly Typeface NameFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        // Eine Farbe je Schritt, Karte und Feld gleich. Das Grün ist das der möglichen Felder im Spiel.
        private static readonly StepColor[] StepColors =
        [
            new(0xA4, 0xD0, 0x3C), new(0x4F, 0xB3, 0xF0), new(0xF0, 0x8A, 0x3C), new(0xB4, 0x8A, 0xF0),
            new(0xF0, 0x6F, 0xA8), new(0x3F, 0xD0, 0xB5), new(0xEE, 0xEB, 0xE4), new(0xE8, 0x5D, 0x55),
        ];

        // Dunkles Gold der Karten im Spiel
        private readonly Brush _medallion = Freeze(Color.FromRgb(0xAF, 0x96, 0x3D));
        private readonly Brush _unclear = Find("ErrorBrush");
        private readonly Brush _text = Find("TextBrush");
        private readonly Brush _muted = Find("MutedBrush");
        private readonly Brush _background = Find("BackgroundBrush");
        private readonly Brush _line = Find("LineBrush");

        private sealed class StepColor(byte red, byte green, byte blue)
        {
            public Brush Line { get; } = Freeze(Color.FromRgb(red, green, blue));
            public Brush Fill { get; } = Freeze(Color.FromArgb(0x38, red, green, blue));
        }

        private TemplePlan _plan = new();
        private IReadOnlySet<int> _done = new HashSet<int>();
        private int? _hover;

        public double PixelScale { get; set; } = 1;

        private TempleGeometry Grid => _plan.Geometry;

        private static Brush Find(string key) => (Brush)Application.Current.FindResource(key);

        private static SolidColorBrush Freeze(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        public void Show(TemplePlan plan, IReadOnlySet<int> done)
        {
            _plan = plan;
            _done = done;
            InvalidateVisual();
        }

        public void Hover(int? tile)
        {
            if (_hover == tile)
                return;
            _hover = tile;
            InvalidateVisual();
        }

        public Point CenterOf(int tile)
        {
            var (row, column) = Math.DivRem(tile, Side);
            return new Point(Grid.X + (column - row) * Grid.Dx, Grid.Y + (column + row) * Grid.Dy);
        }

        public int? TileAt(double x, double y)
        {
            var across = (x - Grid.X) / Grid.Dx;
            var down = (y - Grid.Y) / Grid.Dy;
            var column = (int)Math.Round((down + across) / 2);
            var row = (int)Math.Round((down - across) / 2);
            return Math.Min(column, row) >= 0 && Math.Max(column, row) < Side ? row * Side + column : null;
        }

        // Das rote X oben und „Run Temple“ unten, gemessen bei 2560×1440
        public bool IsExit(double x, double y)
        {
            var across = (x - Grid.X) / Grid.Dx;
            var down = (y - Grid.Y) / Grid.Dy;
            return Math.Abs(across - 4.95) < 0.3 && Math.Abs(down + 3.02) < 0.35
                || Math.Abs(across) < 2.9 && Math.Abs(down - 18.5) < 0.7;
        }

        protected override void OnRender(DrawingContext context)
        {
            // Gezeichnet wird in Pixeln des Spiels
            context.PushTransform(new ScaleTransform(1 / PixelScale, 1 / PixelScale));

            foreach (var tile in _plan.Missing)
                DrawTile(context, tile, null, new Pen(_muted, 2) { DashStyle = DashStyles.Dot });
            foreach (var medallion in _plan.Medallions)
                DrawTile(context, medallion.Tile, null, new Pen(_medallion, 3));
            for (var i = 0; i < _plan.Steps.Count; i++)
            {
                var tile = _plan.Steps[i].Tile;
                var isDone = _done.Contains(tile);
                DrawTile(context, tile, isDone ? null : ColorOf(i).Fill, new Pen(ColorOf(i).Line, isDone ? 1.5 : 4));
            }

            foreach (var medallion in _plan.Medallions)
            {
                var sign = Signs.GetValueOrDefault(medallion.Kind, Again);
                var center = CenterOf(medallion.Tile);
                DrawBadge(context, new Point(center.X + Grid.Dx * 0.5, center.Y - Grid.Dy * 0.5), sign, SignFace, _medallion);
                DrawFrom(context, medallion.From, sign, SignFace, _medallion);
            }
            DrawFrom(context, _plan.Reroll, Again, SignFace, _medallion);

            for (var i = 0; i < _plan.Steps.Count; i++)
            {
                var step = _plan.Steps[i];
                var color = ColorOf(i).Line;
                var center = CenterOf(step.Tile);
                var top = new Point(center.X, center.Y - Grid.Dy * 0.62);
                if (_done.Contains(step.Tile))
                {
                    DrawBadge(context, top, Check, SignFace, color);
                    continue;
                }
                DrawBadge(context, top, $"{i + 1}", NumberFace, color);
                DrawFrom(context, step.From, $"{i + 1}", NumberFace, color);
            }

            foreach (var tile in _plan.Unclear)
            {
                DrawTile(context, tile, null, new Pen(_unclear, 3) { DashStyle = DashStyles.Dash });
                DrawBadge(context, CenterOf(tile), "?", NumberFace, _unclear);
            }
            foreach (var area in _plan.UnclearCards)
                DrawFrom(context, area, "?", NumberFace, _unclear);

            if (_hover is { } hover && _plan.Steps.FirstOrDefault(step => step.Tile == hover) is { } hovered)
                DrawLabel(context, hovered);
            context.Pop();
        }

        private static StepColor ColorOf(int step) => StepColors[step % StepColors.Length];

        private static StreamGeometry CreateDiamond(Point center, double width, double height)
        {
            var geometry = new StreamGeometry();
            using (var figure = geometry.Open())
            {
                figure.BeginFigure(new Point(center.X, center.Y - height), isFilled: true, isClosed: true);
                figure.LineTo(new Point(center.X + width, center.Y), true, true);
                figure.LineTo(new Point(center.X, center.Y + height), true, true);
                figure.LineTo(new Point(center.X - width, center.Y), true, true);
            }
            geometry.Freeze();
            return geometry;
        }

        private void DrawTile(DrawingContext context, int tile, Brush? fill, Pen pen) =>
            context.DrawGeometry(fill, pen, CreateDiamond(CenterOf(tile), Grid.Dx * 0.88, Grid.Dy * 0.88));

        // Nach jedem Legen rücken die übrigen Karten im Spiel neu in die Mitte
        private TempleArea? FindNow(TempleArea area)
        {
            var used = _plan.Steps.Where(step => _done.Contains(step.Tile)).Select(step => step.From).OfType<TempleArea>().ToList();
            // Wie die Medaillons nachrücken, ist nicht bekannt
            if (area.IsMedallion)
                return used.Any(other => other.IsMedallion) ? null : area;

            var cards = _plan.Cards;
            var left = cards.Except(used).ToList();
            var place = left.IndexOf(area);
            if (place < 0 || cards.Count < 2)
                return area;
            var gap = (cards[^1].Y - cards[0].Y) / (cards.Count - 1);
            var middle = (cards[^1].Y + cards[0].Y) / 2;
            return area with { Y = middle + (place - (left.Count - 1) / 2.0) * gap };
        }

        private void DrawFrom(DrawingContext context, TempleArea? source, string text, Typeface face, Brush brush)
        {
            if (source is null || FindNow(source) is not { } from)
                return;
            var pen = new Pen(brush, 4);
            if (from.IsMedallion)
            {
                var center = new Point(from.X, from.Y + from.Size / MedallionSize * MedallionDrop);
                var half = from.Size / 2;
                context.DrawRectangle(null, pen, new Rect(center.X - half, center.Y - half, from.Size, from.Size));
                DrawBadge(context, new Point(center.X + half * 0.8, center.Y - half * 0.8), text, face, brush);
                return;
            }
            var width = from.Size / CardSize * CardRadius;
            context.DrawGeometry(null, pen, CreateDiamond(new Point(from.X, from.Y), width, width * Flat));
            DrawBadge(context, new Point(from.X + width * 0.6, from.Y - width * Flat * 0.6), text, face, brush);
        }

        private void DrawBadge(DrawingContext context, Point center, string text, Typeface face, Brush brush)
        {
            var radius = Grid.Dx * 0.26;
            context.DrawEllipse(brush, new Pen(_background, 3), center, radius, radius);
            var label = CreateText(text, face, radius * 1.2, _background);
            context.DrawText(label, new Point(center.X - label.Width / 2, center.Y - label.Height / 2));
        }

        private void DrawLabel(DrawingContext context, TempleStep step)
        {
            var size = Grid.Dx * 0.25;
            var name = CreateText(step.Name, NameFace, size, _text);
            var effect = step.Effect.Length > 0 ? CreateText(step.Effect, TextFace, size, _muted) : null;
            var width = Math.Max(name.Width, effect?.Width ?? 0) + size;
            var height = name.Height + (effect?.Height ?? 0) + size * 0.6;
            var center = CenterOf(step.Tile);
            var area = new Rect(center.X - width / 2, center.Y + Grid.Dy, width, height);
            context.DrawRectangle(_background, new Pen(_line, 1), area);
            context.DrawText(name, new Point(area.X + size / 2, area.Y + size * 0.3));
            if (effect is not null)
                context.DrawText(effect, new Point(area.X + size / 2, area.Y + size * 0.3 + name.Height));
        }

        private FormattedText CreateText(string text, Typeface face, double size, Brush brush) =>
            new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush, PixelScale);
    }
}
