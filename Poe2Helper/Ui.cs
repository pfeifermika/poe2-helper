using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Poe2Helper;

// Kleine Helfer für alle WPF-Fenster.
internal static class Ui
{
    public static Visibility VisibleWhen(bool isVisible) => isVisible ? Visibility.Visible : Visibility.Collapsed;

    // Farbe aus Theme.xaml
    public static Brush Find(string key) => (Brush)Application.Current.FindResource(key);

    public static Image CreateImage(ImageSource? source, double width, double height)
    {
        var image = new Image { Width = width, Height = height, Source = source };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }
}
