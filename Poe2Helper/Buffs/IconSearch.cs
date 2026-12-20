using System.Drawing;

namespace Poe2Helper.Buffs;

// Sucht ein Icon in einem Bild. Beide müssen gleich skaliert sein.
internal static class IconSearch
{
    // Mittlere Abweichung je Farbwert (0 bis 255). Gemessen: höchstens 13 mit dem Icon, mindestens 64 ohne.
    private const int MaxDifference = 35;
    private const int MaxRoughDifference = 60;

    private const int FineStep = 2;
    private const int RoughStep = 8;

    private sealed record Pixels(byte[] Values, int Width, int Height);

    public static Point? Find(Bitmap image, Bitmap icon)
    {
        var area = Read(image);
        var pattern = Read(icon);
        var maxX = area.Width - pattern.Width;
        var maxY = area.Height - pattern.Height;
        Point? found = null;
        double best = MaxDifference;

        // Erst grob auf jedem zweiten Pixel, genau nur dort, wo es passen könnte
        for (var y = 0; y <= maxY; y += 2)
        {
            for (var x = 0; x <= maxX; x += 2)
            {
                if (Compare(area, pattern, x, y, RoughStep, MaxRoughDifference) is null)
                    continue;
                for (var fineY = Math.Max(0, y - 1); fineY <= Math.Min(maxY, y + 1); fineY++)
                {
                    for (var fineX = Math.Max(0, x - 1); fineX <= Math.Min(maxX, x + 1); fineX++)
                    {
                        if (Compare(area, pattern, fineX, fineY, FineStep, best) is not { } difference)
                            continue;
                        best = difference;
                        found = new Point(fineX, fineY);
                    }
                }
            }
        }
        return found;
    }

    // Mittlere Abweichung, null sobald sie über limit liegt
    private static double? Compare(Pixels area, Pixels pattern, int left, int top, int step, double limit)
    {
        var count = 3 * ((pattern.Width + step - 1) / step) * ((pattern.Height + step - 1) / step);
        var max = limit * count;
        var sum = 0;
        for (var y = 0; y < pattern.Height; y += step)
        {
            for (var x = 0; x < pattern.Width; x += step)
            {
                var a = ((top + y) * area.Width + left + x) * 4;
                var b = (y * pattern.Width + x) * 4;
                sum += Math.Abs(area.Values[a] - pattern.Values[b])
                    + Math.Abs(area.Values[a + 1] - pattern.Values[b + 1])
                    + Math.Abs(area.Values[a + 2] - pattern.Values[b + 2]);
            }
            if (sum > max)
                return null;
        }
        return (double)sum / count;
    }

    private static Pixels Read(Bitmap bitmap) => new(ScreenCapture.GetPixels(bitmap), bitmap.Width, bitmap.Height);
}
