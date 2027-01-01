using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using static Poe2Helper.Ui;

namespace Poe2Helper.Tree;

// Zeichnet den Passive Tree mit den Unterschieden. Als Übersicht nur das Geskillte und die Unterschiede.
internal sealed class TreeMap : FrameworkElement
{
    private const double SmallestScale = 0.012;
    private const double LargestScale = 0.35;
    private const double WheelStep = 1.2;
    // So viel vom Baum ist um eine einzelne Stelle herum mindestens zu sehen
    private const double SmallestWidth = 1900;
    private const double SmallestHeight = 1425;
    private const double PlacePadding = 84;
    private const double FullPadding = 24;
    private const double OverviewPadding = 8;
    // Ab diesem Radius ist ein Bild zu erkennen
    private const double SmallestIcon = 9;
    private const double SmallestDifference = 15;
    private const double OverviewDot = 3;
    private const double LineMargin = 20;
    private const double HoverDistance = 14;
    private const double LabelSize = 16;
    private const double LabelHeight = 24;
    private const double LabelPadding = 6;
    private const double BadgeRadius = 7.5;
    private const double BadgeMark = 3.6;
    private const double FreeOpacity = 0.28;

    private static readonly Brush Ground = Freeze(new SolidColorBrush(Color.FromRgb(0x17, 0x19, 0x1B)));
    private static readonly Brush LabelGround = Freeze(new SolidColorBrush(Color.FromArgb(0xE8, 0x1C, 0x1F, 0x22)));
    private static readonly Brush FreeLine = Freeze(new SolidColorBrush(Color.FromRgb(0x3A, 0x40, 0x46)));
    private static readonly Brush SameLine = Freeze(new SolidColorBrush(Color.FromRgb(0x9A, 0x9E, 0x9C)));

    private readonly Brush _free = Find("LineBrush");
    private readonly Brush _same = Find("MutedBrush");
    private readonly Brush _missing = Find("GoodBrush");
    private readonly Brush _extra = Find("DangerBrush");
    private readonly Pen _mark = new(Find("OnAccentBrush"), 2);
    private readonly Pen _ring = new(Find("TextBrush"), 2);
    private readonly Typeface _textFace = new((FontFamily)Application.Current.FindResource("TextFont"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private readonly FontFamily _numberFont = (FontFamily)Application.Current.FindResource("NumberFont");

    private TreeCompare? _compare;
    private IReadOnlyList<int> _place = [];
    private Point _center;
    private double _scale;
    // Solange der Nutzer nichts verschoben hat, passt sich der Ausschnitt der Größe an
    private bool _isMoved;
    private Point? _grab;

    public bool IsOverview { get; set; }

    // Oben rechts liegt die Übersicht, dort steht kein Name
    public Size KeepFree { get; set; }

    // Punkt unter der Maus, null wenn dort keiner ist
    public event Action<int?, Point>? Hovered;

    // Nur in der Übersicht: der nächste Unterschied zum Klick
    public event Action<int>? Chosen;

    public TreeMap()
    {
        ClipToBounds = true;
        _mark.Freeze();
        _ring.Freeze();
    }

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    public void Show(TreeCompare compare, IReadOnlyList<int> place, bool keepView)
    {
        _compare = compare;
        _place = place;
        // Beim Umskillen schrumpft die Stelle, der Ausschnitt soll dabei stehen bleiben
        _isMoved = keepView && _scale > 0;
        InvalidateVisual();
    }

    private static double RadiusOf(PointKind kind) => kind switch
    {
        PointKind.Keystone => 82,
        PointKind.Notable or PointKind.Jewel => 58,
        _ => 34,
    };

    private Point ToScreen(double x, double y) => new((x - _center.X) * _scale + ActualWidth / 2, (y - _center.Y) * _scale + ActualHeight / 2);

    private Point ToScreen(TreePoint point) => ToScreen(point.X, point.Y);

    private void FitView(TreeCompare compare)
    {
        var points = compare.Tree.Points;
        var shown = !IsOverview && _place.Count > 0
            ? _place
            : Enumerable.Range(0, points.Count).Where(i => compare[i] != PointState.Free && !points[i].IsAscendancy).ToList();
        if (shown.Count == 0)
            shown = Enumerable.Range(0, points.Count).Where(i => !points[i].IsAscendancy).ToList();
        var (left, right) = (shown.Min(i => points[i].X), shown.Max(i => points[i].X));
        var (top, bottom) = (shown.Min(i => points[i].Y), shown.Max(i => points[i].Y));
        var padding = IsOverview ? OverviewPadding : _place.Count > 0 ? PlacePadding : FullPadding;
        _center = new Point((left + right) / 2, (top + bottom) / 2);
        _scale = Math.Clamp(
            Math.Min(
                Math.Max(1, ActualWidth - 2 * padding) / Math.Max(SmallestWidth, right - left),
                Math.Max(1, ActualHeight - 2 * padding) / Math.Max(SmallestHeight, bottom - top)),
            IsOverview ? 0.001 : SmallestScale, LargestScale);
    }

    protected override void OnRender(DrawingContext context)
    {
        var area = new Rect(0, 0, ActualWidth, ActualHeight);
        // Ohne Fläche käme die Maus nur auf den Linien an
        context.DrawRectangle(IsOverview ? LabelGround : Ground, null, area);
        if (_compare is not { } compare || area.Width == 0 || area.Height == 0)
            return;
        if (!_isMoved)
            FitView(compare);

        DrawLines(context, compare, area);
        if (!IsOverview)
            DrawPoints(context, compare, area);
        var differences = DrawDifferences(context, compare, area);
        if (IsOverview)
            DrawRing(context, compare);
        else
            DrawLabels(context, compare, differences);
    }

    private void DrawLines(DrawingContext context, TreeCompare compare, Rect area)
    {
        var geometries = new StreamGeometry?[4];
        var figures = new StreamGeometryContext?[4];
        area.Inflate(LineMargin, LineMargin);
        foreach (var line in compare.Tree.Lines)
        {
            var state = StateOf(compare[line.From], compare[line.To]);
            if (IsOverview && state == PointState.Free)
                continue;
            var from = compare.Tree.Points[line.From];
            var start = ToScreen(from);
            var end = ToScreen(compare.Tree.Points[line.To]);
            var radius = 0.0;
            if (line is { CenterX: { } x, CenterY: { } y })
                radius = Math.Sqrt(Math.Pow(from.X - x, 2) + Math.Pow(from.Y - y, 2)) * _scale;
            var bounds = new Rect(start, end);
            bounds.Inflate(radius, radius);
            if (!bounds.IntersectsWith(area))
                continue;

            var figure = figures[(int)state] ??= (geometries[(int)state] = new StreamGeometry()).Open();
            figure.BeginFigure(start, isFilled: false, isClosed: false);
            if (radius > 0)
            {
                var center = ToScreen(line.CenterX!.Value, line.CenterY!.Value);
                var turn = Vector.CrossProduct(start - center, end - center);
                figure.ArcTo(end, new Size(radius, radius), 0, isLargeArc: false,
                    turn > 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, isStroked: true, isSmoothJoin: false);
            }
            else
            {
                figure.LineTo(end, isStroked: true, isSmoothJoin: false);
            }
        }

        var width = IsOverview ? 1 : Math.Clamp(_scale * 22, 1, 3);
        foreach (var state in Enum.GetValues<PointState>())
        {
            figures[(int)state]?.Close();
            if (geometries[(int)state] is not { } geometry)
                continue;
            geometry.Freeze();
            context.DrawGeometry(null, state switch
            {
                PointState.Free => new Pen(FreeLine, Math.Min(width, 1.5)),
                PointState.Same => new Pen(SameLine, width),
                _ => new Pen(BrushOf(state), width + 1.5),
            }, geometry);
        }
    }

    // Eine Linie gehört zum Stand oder zum Build, wenn beide Enden dazugehören
    private static PointState StateOf(PointState from, PointState to) => (from, to) switch
    {
        (PointState.Same, _) => to,
        (_, PointState.Same) => from,
        _ => from == to ? from : PointState.Free,
    };

    private Brush BrushOf(PointState state) => state switch
    {
        PointState.Missing => _missing,
        PointState.Extra => _extra,
        PointState.Same => _same,
        _ => _free,
    };

    private void DrawPoints(DrawingContext context, TreeCompare compare, Rect area)
    {
        var sameRing = new Pen(_same, 1.5);
        var freeRing = new Pen(_free, 1.5);
        for (var i = 0; i < compare.Tree.Points.Count; i++)
        {
            if (compare.IsDifferent(i))
                continue;
            var point = compare.Tree.Points[i];
            var isSame = compare[i] == PointState.Same;
            var radius = Math.Max(isSame ? 1.8 : 1, RadiusOf(point.Kind) * _scale);
            var center = ToScreen(point);
            if (!IsNear(center, radius, area))
                continue;
            if (radius <= SmallestIcon || compare.Tree.IconOf(i) is not { } icon)
            {
                context.DrawEllipse(isSame ? _same : _free, null, center, radius, radius);
                continue;
            }
            context.DrawEllipse(Ground, null, center, radius, radius);
            if (!isSame)
                context.PushOpacity(FreeOpacity);
            context.DrawEllipse(icon, null, center, radius, radius);
            if (!isSame)
                context.Pop();
            context.DrawEllipse(null, isSame ? sameRing : freeRing, center, radius, radius);
        }
    }

    private static bool IsNear(Point center, double radius, Rect area) =>
        center.X > -radius && center.Y > -radius && center.X < area.Width + radius && center.Y < area.Height + radius;

    private List<(int Point, Point Center, double Radius)> DrawDifferences(DrawingContext context, TreeCompare compare, Rect area)
    {
        var drawn = new List<(int, Point, double)>();
        foreach (var i in compare.Places.SelectMany(place => place))
        {
            var point = compare.Tree.Points[i];
            if (IsOverview && point.IsAscendancy)
                continue;
            var center = ToScreen(point);
            var radius = Math.Max(IsOverview ? OverviewDot : SmallestDifference, RadiusOf(point.Kind) * _scale * 1.1);
            if (!IsNear(center, radius, area))
                continue;
            var brush = BrushOf(compare[i]);
            if (IsOverview)
            {
                context.DrawEllipse(brush, null, center, radius, radius);
                continue;
            }
            context.DrawEllipse(Ground, null, center, radius, radius);
            context.DrawEllipse(compare.Tree.IconOf(i), new Pen(brush, 3), center, radius, radius);
            var badge = new Point(center.X + radius * 0.72, center.Y + radius * 0.72);
            context.DrawEllipse(brush, null, badge, BadgeRadius, BadgeRadius);
            context.DrawLine(_mark, new Point(badge.X - BadgeMark, badge.Y), new Point(badge.X + BadgeMark, badge.Y));
            if (compare[i] == PointState.Missing)
                context.DrawLine(_mark, new Point(badge.X, badge.Y - BadgeMark), new Point(badge.X, badge.Y + BadgeMark));
            drawn.Add((i, center, radius));
        }
        return drawn;
    }

    // Wo die gezeigte Stelle im Baum liegt
    private void DrawRing(DrawingContext context, TreeCompare compare)
    {
        var centers = _place.Select(i => compare.Tree.Points[i]).Where(point => !point.IsAscendancy).Select(point => ToScreen(point)).ToList();
        if (centers.Count == 0)
            return;
        var bounds = new Rect(
            new Point(centers.Min(center => center.X), centers.Min(center => center.Y)),
            new Point(centers.Max(center => center.X), centers.Max(center => center.Y)));
        var radius = Math.Max(9, Math.Max(bounds.Width, bounds.Height) / 2 + 6);
        context.DrawEllipse(null, _ring, new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), radius, radius);
    }

    private void DrawLabels(DrawingContext context, TreeCompare compare, List<(int Point, Point Center, double Radius)> differences)
    {
        var used = differences.Select(entry => new Rect(
            entry.Center.X - entry.Radius - 3, entry.Center.Y - entry.Radius - 3, 2 * entry.Radius + 8, 2 * entry.Radius + 8)).ToList();
        if (KeepFree is { Width: > 0, Height: > 0 })
            used.Add(new Rect(Math.Max(0, ActualWidth - KeepFree.Width), 0, KeepFree.Width, KeepFree.Height));

        // Notables und Keystones zuerst, sie sagen am meisten
        var labeled = differences.Where(entry => _place.Contains(entry.Point))
            .OrderBy(entry => compare.Tree.Points[entry.Point].Kind == PointKind.Small)
            .ThenBy(entry => entry.Center.Y);
        foreach (var (i, center, radius) in labeled)
        {
            var brush = BrushOf(compare[i]);
            var text = CreateLabel(compare.Tree.Points[i].Name, compare.SetOf(i), brush);
            var size = new Size(text.Width + 2 * LabelPadding, LabelHeight);
            if (FindSpot(center, radius, size, used) is not { } spot)
                continue;
            used.Add(spot);

            var nearest = new Point(Math.Clamp(center.X, spot.Left, spot.Right), Math.Clamp(center.Y, spot.Top, spot.Bottom));
            var way = nearest - center;
            if (way.Length > radius + 12)
                context.DrawLine(new Pen(brush, 1), center + way * (radius / way.Length), nearest);
            context.DrawRoundedRectangle(LabelGround, null, spot, 4, 4);
            context.DrawText(text, new Point(spot.X + LabelPadding, spot.Y + (LabelHeight - text.Height) / 2));
        }
    }

    private FormattedText CreateLabel(string name, int set, Brush brush)
    {
        var label = set > 0 ? $"{name}  Set {set}" : name;
        var text = new FormattedText(
            label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _textFace, LabelSize, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (set > 0)
            text.SetFontFamily(_numberFont, label.Length - 1, 1);
        return text;
    }

    private Rect? FindSpot(Point center, double radius, Size size, List<Rect> used)
    {
        var area = new Rect(4, 4, Math.Max(0, ActualWidth - 8), Math.Max(0, ActualHeight - 8));
        foreach (var corner in FindCorners(center, radius, size))
        {
            var spot = new Rect(corner, size);
            if (area.Contains(spot) && !used.Any(spot.IntersectsWith))
                return spot;
        }
        return null;
    }

    // Erst direkt daneben, dann darüber und darunter, zuletzt weiter weg mit einer Linie zum Punkt
    private static IEnumerable<Point> FindCorners(Point center, double radius, Size size)
    {
        foreach (var shift in new[] { 0, -24, 24, -46, 46 })
        {
            yield return new Point(center.X + radius + 7, center.Y + shift - size.Height / 2);
            yield return new Point(center.X - radius - 7 - size.Width, center.Y + shift - size.Height / 2);
        }
        yield return new Point(center.X - size.Width / 2, center.Y - radius - 7 - size.Height);
        yield return new Point(center.X - size.Width / 2, center.Y + radius + 9);
        foreach (var distance in new[] { 60, 95, 135 })
        {
            for (var angle = 0.0; angle < 2 * Math.PI; angle += 0.4)
                yield return new Point(center.X + Math.Cos(angle) * distance * 1.3 - size.Width / 2, center.Y + Math.Sin(angle) * distance - size.Height / 2);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        // Sonst verschiebt der Klick das Fenster
        e.Handled = true;
        var position = e.GetPosition(this);
        if (!IsOverview)
        {
            _grab = position;
            Hovered?.Invoke(null, position);
            CaptureMouse();
        }
        else if (_compare is { } compare)
        {
            var points = compare.Places.SelectMany(place => place).Where(i => !compare.Tree.Points[i].IsAscendancy).ToList();
            if (points.Count > 0)
                Chosen?.Invoke(points.MinBy(i => (ToScreen(compare.Tree.Points[i]) - position).Length));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (IsOverview || _scale == 0)
            return;
        var position = e.GetPosition(this);
        if (_grab is not { } grab)
        {
            Hovered?.Invoke(FindPoint(position), position);
            return;
        }
        _center -= (position - grab) / _scale;
        _grab = position;
        _isMoved = true;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _grab = null;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Hovered?.Invoke(null, default);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
        if (IsOverview || _scale == 0)
            return;
        // Der Punkt unter der Maus bleibt, wo er ist
        var shift = e.GetPosition(this) - new Point(ActualWidth / 2, ActualHeight / 2);
        var scale = Math.Clamp(e.Delta > 0 ? _scale * WheelStep : _scale / WheelStep, SmallestScale, LargestScale);
        _center += shift / _scale - shift / scale;
        _scale = scale;
        _isMoved = true;
        Hovered?.Invoke(null, default);
        InvalidateVisual();
    }

    private int? FindPoint(Point position)
    {
        if (_compare is not { } compare)
            return null;
        int? nearest = null;
        var least = HoverDistance;
        for (var i = 0; i < compare.Tree.Points.Count; i++)
        {
            var point = compare.Tree.Points[i];
            var distance = (ToScreen(point) - position).Length - RadiusOf(point.Kind) * _scale;
            if (distance >= least)
                continue;
            least = distance;
            nearest = i;
        }
        return nearest;
    }
}
