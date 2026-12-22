using System.IO;

namespace Poe2Helper;

// Schreibt unerwartete Fehler in eine kleine Datei, der Nutzer sieht davon nichts.
internal static class ErrorLog
{
    private const string FileName = "fehler.txt";
    private const int MostBytes = 200_000;
    private const int MostPerMinute = 10;

    private static readonly Queue<DateTime> Recent = [];

    public static void Write(object error)
    {
        try
        {
            Directory.CreateDirectory(Storage.Folder);
            var file = new FileInfo(Path.Combine(Storage.Folder, FileName));
            if (file.Exists && file.Length > MostBytes)
                file.Delete();
            File.AppendAllText(file.FullName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {AppUpdates.Version}\n{error}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // Nach jedem Fehler aufrufen
    public static bool IsRepeating()
    {
        var now = DateTime.UtcNow;
        Recent.Enqueue(now);
        while (now - Recent.Peek() > TimeSpan.FromMinutes(1))
            Recent.Dequeue();
        return Recent.Count > MostPerMinute;
    }
}
