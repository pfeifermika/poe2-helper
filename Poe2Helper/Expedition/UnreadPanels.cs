using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Poe2Helper.Kurse;

namespace Poe2Helper.Expedition;

// Behält die letzten Bilder mit Lesefehlern, nur auf diesem Rechner.
internal static class UnreadPanels
{
    private const int MostImages = 10;

    private static readonly string Folder = Path.Combine(Storage.Folder, "expedition");

    public static Task SaveAsync(Bitmap image, IReadOnlyList<IReadOnlyList<TextWord>> lines, IReadOnlyList<RewardRow> rows)
    {
        var read = lines.Select(line => string.Join(' ', line.Select(word => word.Text)));
        var unread = rows.Where(row => row.Missing is MissingPrice.Unread).Select(row => $"Nicht gelesen: {row.Text}");
        string[] text = [.. read, "", .. unread];
        return Task.Run(() => Save(image, text));
    }

    private static void Save(Bitmap image, string[] text)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss}.png");
            image.Save(path, ImageFormat.Png);
            File.WriteAllLines(Path.ChangeExtension(path, ".txt"), text);

            foreach (var old in Directory.GetFiles(Folder, "*.png").Order().SkipLast(MostImages))
            {
                File.Delete(old);
                File.Delete(Path.ChangeExtension(old, ".txt"));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ExternalException)
        {
        }
    }
}
