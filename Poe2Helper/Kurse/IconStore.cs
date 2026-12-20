using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Poe2Helper.Kurse;

internal sealed class IconStore
{
    private const string NinjaUrl = "https://assets.poe.ninja/";
    private const string GggUrl = "https://web.poecdn.com/gen/image/";
    private static readonly string Folder = Path.Combine(Storage.Folder, "icons");
    private static readonly HttpClient Client = Http.Create();

    private readonly Dictionary<string, ImageSource?> _cache = [];

    public ImageSource? Get(string? url)
    {
        if (url is null || GetPath(url) is not { } path)
            return null;
        if (_cache.TryGetValue(url, out var icon))
            return icon;
        if (!File.Exists(path))
            return null;
        return _cache[url] = Read(path);
    }

    public static async Task<bool> DownloadMissingAsync(IEnumerable<string?> urls, CancellationToken token)
    {
        var missing = urls.OfType<string>().Distinct()
            .Select(url => (Url: url, Path: GetPath(url)))
            .Where(icon => icon.Path is not null && !File.Exists(icon.Path))
            .ToList();
        if (missing.Count == 0)
            return false;

        Directory.CreateDirectory(Folder);
        var options = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token };
        await Parallel.ForEachAsync(missing, options, async (icon, cancel) =>
        {
            using var response = await Client.GetAsync(icon.Url, cancel);
            if (!response.IsSuccessStatusCode)
                return;
            var image = await response.Content.ReadAsByteArrayAsync(cancel);
            var temporary = icon.Path + ".tmp";
            await File.WriteAllBytesAsync(temporary, ToPng(image), cancel);
            File.Move(temporary, icon.Path!, true);
        });
        return true;
    }

    // WebP braucht beim Lesen rund 10-mal so lange und bremst sonst das Scrollen
    private static byte[] ToPng(byte[] image)
    {
        try
        {
            using var source = new MemoryStream(image);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source, BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
            using var target = new MemoryStream();
            encoder.Save(target);
            return target.ToArray();
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FormatException or COMException)
        {
            return image;
        }
    }

    private static string? GetPath(string url)
    {
        string name;
        if (url.StartsWith(NinjaUrl, StringComparison.Ordinal))
            name = Path.ChangeExtension(url[NinjaUrl.Length..].Replace('/', '_'), ".png");
        else if (url.StartsWith(GggUrl, StringComparison.Ordinal))
            // Prüfsumme und Dateiname, der Rest ist zu lang für einen Dateinamen
            name = string.Join('_', url.Split('/')[^2..]);
        else
            return null;
        return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 ? Path.Combine(Folder, name) : null;
    }

    private static ImageSource? Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FormatException or COMException)
        {
            return null;
        }
    }
}
