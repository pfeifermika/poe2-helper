using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Poe2Helper;

internal static class ScreenCapture
{
    public static Bitmap Take(Rectangle area)
    {
        var bitmap = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return bitmap;
    }

    // Schneidet part aus und skaliert es auf size, mit schwarzem Rand
    public static Bitmap Copy(Bitmap source, RectangleF part, Size size, int margin)
    {
        var copy = new Bitmap(size.Width + 2 * margin, size.Height + 2 * margin, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(copy);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.DrawImage(source, new RectangleF(margin, margin, size.Width, size.Height), part, GraphicsUnit.Pixel);
        return copy;
    }

    // Zeilenweise von oben links, je Pixel vier Bytes: Blau, Grün, Rot, ungenutzt
    public static byte[] GetPixels(Bitmap bitmap)
    {
        var area = new Rectangle(Point.Empty, bitmap.Size);
        var data = bitmap.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var pixels = new byte[data.Stride * data.Height];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        bitmap.UnlockBits(data);
        return pixels;
    }
}
