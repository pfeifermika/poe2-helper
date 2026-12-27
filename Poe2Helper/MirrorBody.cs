using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Poe2Helper;

// Der Mirror mit dem Namen der App darunter, auf einem dunklen Schein. Taucht aus der Unschärfe auf.
internal sealed class MirrorBody : Grid
{
    private const double MirrorSize = 96;
    private const double BlurRadius = 8;
    // Der Schein ragt so weit über den Inhalt hinaus
    public const double ShadeX = 120;
    public const double ShadeY = 40;

    private static readonly bool IsAnimated = SystemParameters.ClientAreaAnimation;
    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };
    private static readonly IEasingFunction EaseIn = new CubicEase { EasingMode = EasingMode.EaseIn };
    private static readonly IEasingFunction EaseBoth = new CubicEase { EasingMode = EasingMode.EaseInOut };

    private readonly BlurEffect _blur = new() { Radius = BlurRadius };
    private readonly ScaleTransform _size = new(0.8, 0.8);
    private readonly TranslateTransform _light = new(-1.2, 0);
    private readonly RectangleGeometry _color = new(new Rect(0, 0, MirrorSize, MirrorSize));
    private readonly StackPanel _text = new()
    {
        Margin = new Thickness(0, 8, 0, 0),
        Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.9 },
    };

    // isGray: Farbe bekommt der Mirror erst mit Fill
    public MirrorBody(bool isGray = false)
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Top;

        var shade = new Rectangle
        {
            Fill = new RadialGradientBrush(
            [
                new GradientStop(Color.FromArgb(0x9E, 0x08, 0x09, 0x0A), 0),
                new GradientStop(Color.FromArgb(0x59, 0x08, 0x09, 0x0A), 0.55),
                new GradientStop(Color.FromArgb(0, 0x08, 0x09, 0x0A), 1),
            ]),
        };
        FadeIn(shade, 0, 0.5);
        Children.Add(shade);

        var mirror = CreateMirror(isGray);
        Children.Add(new StackPanel { Margin = new Thickness(ShadeX, ShadeY, ShadeX, ShadeY), Children = { mirror, _text } });
        Animate(_blur, BlurEffect.RadiusProperty, 0, 0, 0.55, EaseOut);
        Scale(1, 0.55, EaseOut);
        FadeIn(mirror, 0, 0.55);

        Add(new TextBlock { Text = "PoE2 Helper", FontSize = 19 }, 0.6);
    }

    // Eine Zeile unter dem Namen, at in Sekunden
    public void Add(FrameworkElement line, double at)
    {
        line.HorizontalAlignment = HorizontalAlignment.Center;
        _text.Children.Add(line);
        FadeIn(line, at, 0.35);
    }

    // Ein Lichtstreifen läuft über das Glas
    public void Shine(double at, bool isForever = false)
    {
        if (!IsAnimated)
            return;
        var animation = CreateAnimation(1.2, at, isForever ? 1.15 : 0.9, EaseBoth);
        animation.From = -1.2;
        if (isForever)
            animation.RepeatBehavior = RepeatBehavior.Forever;
        _light.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    public void StopShine() => _light.BeginAnimation(TranslateTransform.XProperty, null);

    // Füllt den Mirror von unten mit Farbe, part von 0 bis 1
    public void Fill(double part) =>
        _color.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(
            new Rect(0, MirrorSize * (1 - part), MirrorSize, MirrorSize * part), TimeSpan.FromSeconds(IsAnimated ? 0.3 : 0)));

    public void Vanish(Action done)
    {
        Animate(_blur, BlurEffect.RadiusProperty, BlurRadius, 0, 0.4, EaseIn);
        Scale(1.08, 0.4, EaseIn);
        var fade = CreateAnimation(0, 0, 0.4, null);
        fade.Completed += (_, _) => done();
        BeginAnimation(OpacityProperty, fade);
    }

    private Grid CreateMirror(bool isGray)
    {
        var picture = LoadPicture();
        var mirror = new Grid
        {
            Width = MirrorSize, Height = MirrorSize, HorizontalAlignment = HorizontalAlignment.Center,
            Effect = _blur, RenderTransform = _size, RenderTransformOrigin = new Point(0.5, 0.5),
        };
        if (isGray)
        {
            var gray = CreateImage(picture);
            gray.Source = CreateGray(picture);
            mirror.Children.Add(gray);
            _color.Rect = new Rect(0, MirrorSize, MirrorSize, 0);
        }
        var image = CreateImage(picture);
        image.Clip = _color;
        mirror.Children.Add(image);
        mirror.Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush(
            [
                new GradientStop(Color.FromArgb(0, 0xFF, 0xFA, 0xEB), 0.2),
                new GradientStop(Color.FromArgb(0xF2, 0xFF, 0xFA, 0xEB), 0.5),
                new GradientStop(Color.FromArgb(0, 0xFF, 0xFA, 0xEB), 0.8),
            ], new Point(0, 0), new Point(1, 0.45)) { RelativeTransform = _light },
            OpacityMask = new ImageBrush(picture),
        });
        return mirror;
    }

    private static Image CreateImage(BitmapSource picture)
    {
        var image = new Image { Source = picture, Width = MirrorSize, Height = MirrorSize };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    private static BitmapSource LoadPicture()
    {
        using var stream = typeof(MirrorBody).Assembly.GetManifestResourceStream("app.ico")!;
        return BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.MaxBy(frame => frame.PixelWidth)!;
    }

    // Grau und dunkler, die Deckkraft bleibt
    private static BitmapSource CreateGray(BitmapSource picture)
    {
        var source = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var gray = 0.6 * (0.07 * pixels[i] + 0.72 * pixels[i + 1] + 0.21 * pixels[i + 2]);
            pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)gray;
        }
        return BitmapSource.Create(source.PixelWidth, source.PixelHeight, source.DpiX, source.DpiY, PixelFormats.Bgra32, null, pixels, stride);
    }

    private void Scale(double to, double seconds, IEasingFunction ease)
    {
        Animate(_size, ScaleTransform.ScaleXProperty, to, 0, seconds, ease);
        Animate(_size, ScaleTransform.ScaleYProperty, to, 0, seconds, ease);
    }

    private static void FadeIn(UIElement element, double at, double seconds)
    {
        element.Opacity = 0;
        Animate(element, OpacityProperty, 1, at, seconds, null);
    }

    private static void Animate(IAnimatable target, DependencyProperty property, double to, double at, double seconds, IEasingFunction? ease) =>
        target.BeginAnimation(property, CreateAnimation(to, at, seconds, ease));

    private static DoubleAnimation CreateAnimation(double to, double at, double seconds, IEasingFunction? ease) =>
        new(to, TimeSpan.FromSeconds(IsAnimated ? seconds : 0)) { BeginTime = TimeSpan.FromSeconds(IsAnimated ? at : 0), EasingFunction = ease };
}
