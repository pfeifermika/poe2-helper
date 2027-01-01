using System.IO;
using System.Text;

namespace Poe2Helper;

// Liest neue Zeilen aus einer Datei, die ein anderes Programm weiterschreibt.
internal sealed class LogReader(string path, long position)
{
    private const int MostBytes = 4_000_000;

    public string Path => path;

    public long Position { get; set; } = position;

    // Bei viel Rückstand kommt der Rest erst mit den nächsten Aufrufen
    public string[] ReadNewLines()
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < Position)
                Position = 0;
            var bytes = new byte[Math.Min(stream.Length - Position, MostBytes)];
            stream.Position = Position;
            stream.ReadExactly(bytes);

            // Die letzte Zeile kann noch unvollständig sein
            var end = Array.LastIndexOf(bytes, (byte)'\n') + 1;
            Position += end;
            return end == 0 ? [] : Encoding.UTF8.GetString(bytes, 0, end).Split('\n');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
