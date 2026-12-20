using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Media.Imaging;

namespace Poe2Helper.Kurse;

// GDI+ kann kein WebP, deshalb liest WPF die Icons.
internal sealed class UnitIcons
{
    private readonly IconStore _store = new();
    private readonly Dictionary<string, Bitmap> _bitmaps = [];

    public Bitmap? Get(string? url)
    {
        if (url is null)
            return null;
        if (_bitmaps.TryGetValue(url, out var known))
            return known;
        return _store.Get(url) is BitmapSource image ? _bitmaps[url] = Convert(image) : null;
    }

    private static Bitmap Convert(BitmapSource image)
    {
        var source = new FormatConvertedBitmap(image, System.Windows.Media.PixelFormats.Pbgra32, null, 0);
        var bitmap = new Bitmap(source.PixelWidth, source.PixelHeight, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.WriteOnly, bitmap.PixelFormat);
        source.CopyPixels(System.Windows.Int32Rect.Empty, data.Scan0, data.Stride * data.Height, data.Stride);
        bitmap.UnlockBits(data);
        return bitmap;
    }
}
