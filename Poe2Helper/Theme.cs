using System.Windows;

namespace Poe2Helper;

// Farben aus Theme.xaml für Windows Forms.
internal static class Theme
{
    public static readonly System.Drawing.Color Background = Read("BackgroundColor");
    public static readonly System.Drawing.Color Surface = Read("SurfaceColor");
    public static readonly System.Drawing.Color Line = Read("LineColor");
    public static readonly System.Drawing.Color Text = Read("TextColor");
    public static readonly System.Drawing.Color Muted = Read("MutedColor");
    public static readonly System.Drawing.Color Accent = Read("AccentColor");

    private static System.Drawing.Color Read(string key)
    {
        var color = (System.Windows.Media.Color)Application.Current.FindResource(key);
        return System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
    }
}
