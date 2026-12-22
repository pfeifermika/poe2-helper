using System.IO;
using System.Text.Json;

namespace Poe2Helper;

internal static class Storage
{
    // So lange warten Lesen und Schreiben, wenn ein anderes Programm die Datei gerade offen hat
    private const int Attempts = 5;
    private const int RetryMs = 50;

    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Poe2Helper", "kurse");

    public static DateTime ChangedAt(string fileName) => File.GetLastWriteTimeUtc(Path.Combine(Folder, fileName));

    public static T? Load<T>(string fileName) where T : class
    {
        var path = Path.Combine(Folder, fileName);
        try
        {
            if (!File.Exists(path))
                return null;
            var text = "";
            Retry(() => text = File.ReadAllText(path));
            return JsonSerializer.Deserialize<T>(text);
        }
        catch (JsonException)
        {
            // Das nächste Speichern überschreibt die Datei
            KeepCopy(path);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Save<T>(string fileName, T value)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, fileName);
            using (var file = File.Create(path + ".tmp"))
            {
                JsonSerializer.Serialize(file, value);
                // Sonst kann die Datei nach einem Absturz von Windows leer sein
                file.Flush(flushToDisk: true);
            }
            Retry(() => File.Move(path + ".tmp", path, true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void KeepCopy(string path)
    {
        try
        {
            File.Copy(path, path + ".bak", true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (attempt < Attempts && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(RetryMs);
            }
        }
    }
}
