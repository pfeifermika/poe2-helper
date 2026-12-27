using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Poe2Helper.Assistant;

// Eine Frage an Claude: das Bild des Items im Ring, aufgeklappt mit Name und Schritt
internal sealed class AskBadge : Border
{
    private const double RingSize = 64;
    private const double Center = RingSize / 2;
    private const double Radius = 29;
    private const double Stroke = 4;
    private const double HeadSize = 7;
    private const double PictureSize = 41;
    private const double MarkSize = 20;
    private const double TextWidth = 280;
    private const double KeyWidth = 96;
    private const double Edge = 1;
    private const double Gap = 7;
    private const double EnterDistance = -14;
    private const double StepDistance = 7;
    // So viel vom Rest holt der Ring je Schritt auf, damit er nicht springt
    private const double CatchUp = 0.1;
    private const double FinishCatchUp = 0.25;
    private const double FullPart = 0.995;

    private static readonly bool IsAnimated = SystemParameters.ClientAreaAnimation;
    // Alles, was sich in der Breite ändert, läuft gleich lang, sonst wackelt die Reihe
    private static readonly Duration SlideTime = TimeSpan.FromMilliseconds(IsAnimated ? 400 : 0);
    private static readonly Duration FadeTime = TimeSpan.FromMilliseconds(IsAnimated ? 250 : 0);
    private static readonly Duration GlowTime = TimeSpan.FromMilliseconds(IsAnimated ? 1400 : 0);
    private static readonly Thickness ShownMargin = new(Gap, 0, Gap, 0);
    // Zugeklappt braucht die Anzeige damit keine Breite mehr
    private static readonly Thickness GoneMargin = new(-(RingSize / 2 + 4), 0, -(RingSize / 2 + 4), 0);
    private static readonly Color AreaColor = Color.FromArgb(0x99, 0x26, 0x2A, 0x2E);
    private static readonly Brush FailedBrush = CreateBrush(Color.FromRgb(0xF0, 0x7F, 0x73));
    private static readonly Brush TrackBrush = CreateBrush(Color.FromArgb(0x38, 0xEE, 0xEB, 0xE4));
    private static readonly Brush HeadBrush = CreateBrush(Color.FromRgb(0xFF, 0xF3, 0xD2));
    private static readonly Brush MarkInk = CreateBrush(Color.FromRgb(0x23, 0x27, 0x2A));

    private readonly Grid _ring = new() { Width = RingSize, Height = RingSize };
    private readonly ArcSegment _arc = new() { Size = new Size(Radius, Radius), SweepDirection = SweepDirection.Clockwise };
    private readonly Path _line;
    private readonly Ellipse _head = new() { Width = HeadSize, Height = HeadSize, Fill = HeadBrush };
    private readonly StackPanel _text = new() { Width = TextWidth - 12, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly SolidColorBrush _glow = new(((SolidColorBrush)Find("AccentBrush")).Color) { Opacity = 0 };
    private TextBlock _step = CreateStep();
    private TextBlock _oldStep = CreateStep();
    private readonly Border _textArea;
    private readonly Border _keyArea;
    private AskState? _shownState;
    private bool _isOpen;
    private bool _hasMark;
    private double _part;

    public AskProgress Progress { get; }

    public bool IsShown { get; private set; }

    public bool IsLeaving { get; private set; }

    // Steht fest, sobald die Antwort einmal aufgeklappt war
    public DateTime? EndsAt { get; set; }

    public AskBadge(AskProgress progress, string name, ImageSource? picture, string key)
    {
        Progress = progress;
        Background = CreateBrush(AreaColor);
        CornerRadius = new CornerRadius(RingSize / 2 + 4);
        BorderBrush = _glow;
        BorderThickness = new Thickness(Edge);
        Padding = new Thickness(4 - Edge);
        Margin = GoneMargin;
        Opacity = 0;
        RenderTransform = new TranslateTransform();

        _line = new Path
        {
            Stroke = Find("AccentBrush"), StrokeThickness = Stroke,
            Data = new PathGeometry([new PathFigure(new Point(Center, Center - Radius), [_arc], false)]),
        };
        var image = new Image { Width = PictureSize, Height = PictureSize, Source = picture };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        _ring.Children.Add(image);
        _ring.Children.Add(CreateRing(TrackBrush, 3));
        _ring.Children.Add(_line);
        _ring.Children.Add(new Canvas { Children = { _head } });
        if (IsAnimated)
        {
            var pulse = new DoubleAnimation(1, 0.25, TimeSpan.FromSeconds(0.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(pulse, 30);
            _head.BeginAnimation(OpacityProperty, pulse);
        }

        _text.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
        _text.Children.Add(new Grid { Children = { _oldStep, _step } });
        _text.Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.9 };
        _textArea = new Border { Width = 0, ClipToBounds = true, Child = _text };
        _keyArea = new Border
        {
            Width = 0, ClipToBounds = true,
            Child = new Border
            {
                Padding = new Thickness(8, 1, 8, 1), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                BorderBrush = Find("TextBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = key, FontSize = 16, FontFamily = (FontFamily)Application.Current.FindResource("NumberFont") },
            },
        };
        Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _ring, _textArea, _keyArea } };
        ShowPart();
    }

    public void SetShown(bool isShown)
    {
        if (IsShown == isShown)
            return;
        IsShown = isShown;
        if (isShown)
            Move(this, 1, EnterDistance, 0);
        else
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, FadeTime));
        BeginAnimation(MarginProperty, CreateMargin(isShown));
    }

    // Die anderen rücken dabei zusammen
    public void Leave(Action done)
    {
        IsShown = false;
        IsLeaving = true;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, FadeTime));
        var margin = CreateMargin(false);
        margin.Completed += (_, _) => done();
        BeginAnimation(MarginProperty, margin);
    }

    public void Refresh(bool isOpen)
    {
        if (_step.Text != Progress.Text)
            ShowStep();
        if (_shownState != Progress.State)
            ShowState();
        if (!_hasMark)
            MoveRing();
        if (_isOpen == isOpen)
            return;
        _isOpen = isOpen;
        Slide(_textArea, isOpen ? TextWidth : 0);
        Slide(_keyArea, isOpen && Progress.IsFinished ? KeyWidth : 0);
    }

    // Der alte Schritt geht nach oben weg, der neue kommt von unten
    private void ShowStep()
    {
        (_step, _oldStep) = (_oldStep, _step);
        _step.Text = Progress.Text;
        _step.Foreground = Find(Progress.State switch
        {
            AskState.Answered => "AccentBrush",
            AskState.Failed => "ErrorBrush",
            _ => "MutedBrush",
        });
        Move(_step, 1, StepDistance, 0);
        Move(_oldStep, 0, 0, -StepDistance);
    }

    private void ShowState()
    {
        _shownState = Progress.State;
        _ring.BeginAnimation(OpacityProperty, new DoubleAnimation(Progress.State == AskState.Waiting ? 0.5 : 1, FadeTime));
        if (Progress.IsFinished && _isOpen)
            Slide(_keyArea, KeyWidth);
    }

    private void MoveRing()
    {
        _part += (Progress.Part - _part) * (!IsAnimated ? 1 : Progress.IsFinished ? FinishCatchUp : CatchUp);
        ShowPart();
        // Bei einer Antwort läuft der Ring erst voll
        if (Progress.State == AskState.Failed || Progress.State == AskState.Answered && _part > FullPart)
            ShowMark();
    }

    private void ShowMark()
    {
        _hasMark = true;
        var ink = Progress.State == AskState.Answered ? Find("AccentBrush") : FailedBrush;
        _line.Visibility = _head.Visibility = Visibility.Collapsed;
        _ring.Children.Add(CreateRing(ink, Stroke));
        var mark = new Path
        {
            Stroke = MarkInk, StrokeThickness = 2.4,
            Data = Geometry.Parse(Progress.State == AskState.Answered ? "M5.5,10.3 L8.7,13.5 L14.6,7" : "M10,4.8 V11 M10,13.4 V15.4"),
        };
        var size = new ScaleTransform();
        _ring.Children.Add(new Grid
        {
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = size, Width = MarkSize, Height = MarkSize,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Children = { new Ellipse { Fill = ink }, mark },
        });
        if (Progress.State == AskState.Answered)
            _glow.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(1, 0, GlowTime));
        var pop = new DoubleAnimation(0, 1, FadeTime) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut } };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

    private void ShowPart()
    {
        var angle = 2 * Math.PI * _part;
        var end = new Point(Center + Radius * Math.Sin(angle), Center - Radius * Math.Cos(angle));
        _arc.IsLargeArc = _part > 0.5;
        _arc.Point = end;
        Canvas.SetLeft(_head, end.X - HeadSize / 2);
        Canvas.SetTop(_head, end.Y - HeadSize / 2);
    }

    private static void Move(UIElement element, double opacity, double from, double to)
    {
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(opacity, FadeTime));
        element.RenderTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, to, FadeTime) { EasingFunction = CreateEase() });
    }

    private static void Slide(Border area, double width) =>
        area.BeginAnimation(WidthProperty, new DoubleAnimation(width, SlideTime) { EasingFunction = CreateEase() });

    private static ThicknessAnimation CreateMargin(bool isShown) =>
        new(isShown ? ShownMargin : GoneMargin, SlideTime) { EasingFunction = CreateEase() };

    private static CubicEase CreateEase() => new() { EasingMode = EasingMode.EaseOut };

    private static TextBlock CreateStep() => new()
    {
        FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0, RenderTransform = new TranslateTransform(),
    };

    // Der Rand einer Ellipse liegt innen, die Linie des Bogens in der Mitte
    private static Ellipse CreateRing(Brush ink, double thickness) => new()
    {
        Width = 2 * Radius + thickness, Height = 2 * Radius + thickness, Stroke = ink, StrokeThickness = thickness,
    };

    private static Brush Find(string key) => (Brush)Application.Current.FindResource(key);

    private static SolidColorBrush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
