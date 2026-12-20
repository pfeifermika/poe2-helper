using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Poe2Helper.Genesis;

// Steht neben dem Baum und nimmt dem Spiel nie den Fokus weg.
internal sealed partial class GenesisWindow : Window
{
    private const double MapWidth = 614;
    private const double MaxMapHeight = 440;
    // Platz um die geskillten Punkte, darin sind die Nachbarn zu sehen
    private const double MapPadding = 50;
    private const double PointSize = 30;
    private const double RingSize = 40;
    private const double DotSize = 10;
    private const double StartSize = 22;

    private const int Gap = 24;
    private const int SmallestVisible = 200;

    private readonly AppSettings _settings;
    private System.Drawing.Rectangle _game;
    private System.Drawing.Point _position;
    private System.Drawing.Size? _grab;

    public event Action? CloseRequested;

    public GenesisWindow(IReadOnlyList<GenesisPlan> plans, AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        var current = plans.FirstOrDefault(plan => plan.Name == settings.GenesisPlan) ?? plans[0];
        foreach (var plan in plans)
        {
            var button = new RadioButton { Content = plan.Name, IsChecked = plan == current, Style = (Style)FindResource("PlanButton") };
            button.Checked += (_, _) =>
            {
                _settings.GenesisPlan = plan.Name;
                _settings.Save();
                ShowPlan(plan);
            };
            Plans.Children.Add(button);
        }
        ShowPlan(current);
    }

    public bool IsHandle(IntPtr window) => window != IntPtr.Zero && window == new WindowInteropHelper(this).Handle;

    public void ShowOver(System.Drawing.Rectangle game)
    {
        _game = game;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        // Erst auf den Bildschirm setzen, damit dessen Skalierung gilt
        WindowPosition.Move(handle, game.Left, game.Top);
        var offset = _settings.GenesisPosition ?? new WindowOffset(game.Width, game.Height / 10);
        Place(game.Left + offset.X, game.Top + offset.Y);
        Show();
    }

    private void Place(int x, int y)
    {
        var width = (int)(Width * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var right = Math.Max(_game.Left, _game.Right - width - Gap);
        var bottom = Math.Max(_game.Top, _game.Bottom - SmallestVisible);
        x = Math.Clamp(x, _game.Left, right);
        y = Math.Clamp(y, _game.Top, bottom);
        WindowPosition.Move(new WindowInteropHelper(this).Handle, x, y);
        _position = new System.Drawing.Point(x, y);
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
        var number = CreateNumber(point, Find(point.IsExtra ? "ExtraBrush" : "BackgroundBrush"));
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.VerticalAlignment = VerticalAlignment.Center;

        return new Grid { Width = PointSize, Height = PointSize, ToolTip = CreateToolTip(point), Children = { circle, number } };
    }

    // Beim Überfahren zeigt ein Ring auf der Karte, wo der Punkt liegt
    private DockPanel CreateRow(GenesisPoint point, Ellipse ring)
    {
        var number = CreateNumber(point, Find(point.IsExtra ? "ExtraBrush" : "AccentBrush"));
        number.Width = 30;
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

    private TextBlock CreateNumber(GenesisPoint point, Brush ink) => new()
    {
        Text = point.Number.ToString(), FontFamily = (FontFamily)FindResource("NumberFont"), FontWeight = FontWeights.Bold, Foreground = ink,
    };

    private static ToolTip CreateToolTip(GenesisPoint point) => new()
    {
        Content = new TextBlock { Text = $"{point.Name}\n{point.Effect}", MaxWidth = 400, TextWrapping = TextWrapping.Wrap },
    };

    private Brush Find(string key) => (Brush)FindResource(key);

    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    // DragMove zeigt die Bewegung bei Fenstern ohne Fokus erst nach dem Loslassen
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _grab = new System.Drawing.Size(System.Windows.Forms.Cursor.Position) - new System.Drawing.Size(_position);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_grab is not { } grab)
            return;
        var target = System.Windows.Forms.Cursor.Position - grab;
        Place(target.X, target.Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_grab is null)
            return;
        _grab = null;
        _settings.GenesisPosition = new WindowOffset(_position.X - _game.Left, _position.Y - _game.Top);
        _settings.Save();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        SetWindowLong(handle, GWL_EXSTYLE, GetWindowLong(handle, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        HwndSource.FromHwnd(handle)!.AddHook(KeepGameActive);
    }

    private static IntPtr KeepGameActive(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WM_MOUSEACTIVATE)
            return IntPtr.Zero;
        handled = true;
        return MA_NOACTIVATE;
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private static readonly IntPtr MA_NOACTIVATE = new(3);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
