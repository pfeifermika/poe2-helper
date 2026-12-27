using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Poe2Helper.Genesis;

// Steht neben dem Baum.
internal sealed partial class GenesisWindow : SideWindow
{
    private const double MapWidth = 614;
    private const double MaxMapHeight = 440;
    // Platz um die geskillten Punkte, darin sind die Nachbarn zu sehen
    private const double MapPadding = 50;
    private const double PointSize = 30;
    private const double RingSize = 40;
    private const double DotSize = 10;
    private const double StartSize = 22;

    private readonly AppSettings _settings;
    private readonly double _fullWidth;
    private readonly double _fullHeight;
    private double _zoom = 1;

    protected override WindowOffset? SavedPosition
    {
        get => _settings.GenesisPosition;
        set => _settings.Change(() => _settings.GenesisPosition = value);
    }

    public GenesisWindow(IReadOnlyList<GenesisPlan> plans, AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        var current = plans.FirstOrDefault(plan => plan.Name == settings.GenesisPlan) ?? plans[0];
        foreach (var plan in plans)
        {
            var button = new RadioButton { Content = plan.Name, IsChecked = plan == current, Style = (Style)FindResource("ChoiceButton") };
            button.Checked += (_, _) =>
            {
                _settings.GenesisPlan = plan.Name;
                _settings.Save();
                ShowPlan(plan);
            };
            Plans.Children.Add(button);
        }
        _fullWidth = Width;
        // Höhe des größten Plans, damit beim Wechseln nichts springt
        _fullHeight = plans.Max(plan =>
        {
            ShowPlan(plan);
            Body.Measure(new Size(_fullWidth, double.PositiveInfinity));
            return Body.DesiredSize.Height;
        });
        ShowPlan(current);
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale) =>
        new(game.Width, Math.Min(game.Height / 10, (int)(game.Height - _fullHeight * _zoom * scale)));

    // Auf kleinen Bildschirmen verkleinern, sonst fehlen unten Punkte
    protected override void Fit(System.Drawing.Rectangle game, double scale)
    {
        _zoom = Math.Min(1, game.Height / scale / _fullHeight);
        Body.LayoutTransform = new ScaleTransform(_zoom, _zoom);
        Width = _fullWidth * _zoom;
    }

    private void ShowPlan(GenesisPlan plan)
    {
        Map.Children.Clear();
        MainPoints.Children.Clear();
        ExtraPoints.Children.Clear();

        var xs = plan.Points.Select(point => point.X).Append(plan.Start.X).ToList();
        var ys = plan.Points.Select(point => point.Y).Append(plan.Start.Y).ToList();
        double width = xs.Max() - xs.Min();
        double height = ys.Max() - ys.Min();
        var scale = Math.Min((MapWidth - 2 * MapPadding) / width, (MaxMapHeight - 2 * MapPadding) / height);
        Map.Height = height * scale + 2 * MapPadding;
        var left = (MapWidth - width * scale) / 2;

        foreach (var edge in plan.Edges.OrderBy(edge => edge.IsOn))
        {
            var (from, to) = (OnMap(edge.X1, edge.Y1), OnMap(edge.X2, edge.Y2));
            Map.Children.Add(new Line
            {
                X1 = from.X, Y1 = from.Y, X2 = to.X, Y2 = to.Y,
                Stroke = Find(edge.IsOn ? "AccentBrush" : "LineBrush"),
                StrokeThickness = edge.IsOn ? 3 : 1.5,
            });
        }
        foreach (var dot in plan.Dots)
            AddToMap(new Ellipse { Width = DotSize, Height = DotSize, Fill = Find("LineBrush") }, OnMap(dot.X, dot.Y), DotSize);

        var start = OnMap(plan.Start.X, plan.Start.Y);
        AddToMap(new Ellipse { Width = StartSize, Height = StartSize, Fill = Find("TextBrush") }, start, StartSize);
        var label = new TextBlock { Text = plan.Start.Name, Width = 200, TextAlignment = TextAlignment.Center };
        Canvas.SetLeft(label, start.X - 100);
        Canvas.SetTop(label, start.Y + StartSize / 2 + 4);
        Map.Children.Add(label);

        if (plan.ExtraTitle is { } title)
            ExtraPoints.Children.Add(new TextBlock
            {
                Text = title, Margin = new Thickness(0, 4, 0, 4), FontWeight = FontWeights.SemiBold, Foreground = Find("ExtraBrush"),
            });
        foreach (var point in plan.Points)
        {
            var ring = new Ellipse
            {
                Width = RingSize, Height = RingSize, Stroke = Find("TextBrush"), StrokeThickness = 3, Visibility = Visibility.Hidden,
            };
            AddToMap(ring, OnMap(point.X, point.Y), RingSize);
            AddToMap(CreateMarker(point), OnMap(point.X, point.Y), PointSize);
            (point.IsExtra ? ExtraPoints : MainPoints).Children.Add(CreateRow(point, ring));
        }

        Point OnMap(int x, int y) => new(left + (x - xs.Min()) * scale, MapPadding + (y - ys.Min()) * scale);
    }

    private void AddToMap(UIElement element, Point center, double size)
    {
        Canvas.SetLeft(element, center.X - size / 2);
        Canvas.SetTop(element, center.Y - size / 2);
        Map.Children.Add(element);
    }

    private Grid CreateMarker(GenesisPoint point)
    {
        var circle = new Ellipse { Fill = Find(point.IsExtra ? "BackgroundBrush" : "AccentBrush") };
        if (point.IsExtra)
        {
            circle.Stroke = Find("ExtraBrush");
            circle.StrokeThickness = 2.5;
            circle.StrokeDashArray = [2, 1.5];
        }
        var number = new TextBlock
        {
            Text = point.Number.ToString(), FontFamily = (FontFamily)FindResource("NumberFont"), FontWeight = FontWeights.Bold,
            Foreground = Find(point.IsExtra ? "ExtraBrush" : "BackgroundBrush"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };

        return new Grid { Width = PointSize, Height = PointSize, ToolTip = CreateToolTip(point), Children = { circle, number } };
    }

    // Beim Überfahren zeigt ein Ring auf der Karte, wo der Punkt liegt
    private DockPanel CreateRow(GenesisPoint point, Ellipse ring)
    {
        var number = new InlineNumber(point.Number.ToString(), FontSize, FontSize)
        {
            Width = 30, VerticalAlignment = VerticalAlignment.Top, FontWeight = FontWeights.Bold,
            Foreground = Find(point.IsExtra ? "ExtraBrush" : "AccentBrush"),
        };
        var text = new StackPanel { Children = { new TextBlock { Text = point.Name, TextWrapping = TextWrapping.Wrap } } };
        if (point.Choice is { } choice)
            text.Children.Add(new TextBlock { Text = choice, TextWrapping = TextWrapping.Wrap, Foreground = Find("AccentBrush") });

        var row = new DockPanel
        {
            Margin = new Thickness(0, 3, 0, 3), Background = Brushes.Transparent, ToolTip = CreateToolTip(point), Children = { number, text },
        };
        row.MouseEnter += (_, _) => ring.Visibility = Visibility.Visible;
        row.MouseLeave += (_, _) => ring.Visibility = Visibility.Hidden;
        return row;
    }

    private static ToolTip CreateToolTip(GenesisPoint point) => new()
    {
        Content = new TextBlock { Text = $"{point.Name}\n{point.Effect}", MaxWidth = 400, TextWrapping = TextWrapping.Wrap },
    };

    private Brush Find(string key) => (Brush)FindResource(key);
}
