using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace Poe2Helper;

// Liest neue Zeilen aus dem Log des Spiels, solange es im Vordergrund ist.
internal sealed partial class GameLog : IDisposable
{
    private const int CheckMs = 250;
    // So weit zurück sucht die App nach dem Gebiet, in dem der Charakter schon ist
    private const int MostAreaBytes = 4_000_000;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(CheckMs) };
    private string? _path;
    private long _position;

    // Interner Name des Gebiets, null solange unbekannt
    public string? Area { get; private set; }

    public event Action? TreeOpened;
    public event Action? AreaChanged;

    public GameLog() => _timer.Tick += (_, _) => Read();

    public void SetInGame(bool isInGame)
    {
        if (!isInGame)
        {
            _timer.Stop();
            return;
        }

        if (GameWindow.FindFolder() is { } folder)
            Open(Path.Combine(folder, "logs", "Client.txt"));
        if (_path is not null)
            _timer.Start();
    }

    // Was bis zum nächsten Start ins Log kommt, zählt nicht mehr
    public void Forget()
    {
        _timer.Stop();
        _path = null;
        Area = null;
    }

    private void Open(string path)
    {
        if (path == _path || !File.Exists(path))
            return;
        _path = path;
        var length = new FileInfo(path).Length;
        _position = Math.Max(0, length - MostAreaBytes);
        // Beim Rest zählt nur das Gebiet, was davor passiert ist, meldet die App nicht
        Area = ReadNewLines().Select(FindArea).LastOrDefault(area => area is not null);
        _position = Math.Max(_position, length);
    }

    private static string? FindArea(string line) =>
        line.Contains("[DEBUG Client") && AreaPattern().Match(line) is { Success: true } match ? match.Groups["area"].Value : null;

    private void Read()
    {
        foreach (var line in ReadNewLines())
        {
            if (FindArea(line) is { } area)
            {
                Area = area;
                AreaChanged?.Invoke();
            }
            // Intern heißt der Genesis Tree BrequelTree, die Warnung kommt bei jedem Öffnen
            else if (line.Contains("[WARN Client") && line.Contains("] \"BrequelTree"))
                TreeOpened?.Invoke();
        }
    }

    private string[] ReadNewLines()
    {
        try
        {
            using var stream = new FileStream(_path!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < _position)
                _position = 0;
            var bytes = new byte[stream.Length - _position];
            stream.Position = _position;
            stream.ReadExactly(bytes);

            // Die letzte Zeile kann noch unvollständig sein
            var end = Array.LastIndexOf(bytes, (byte)'\n') + 1;
            _position += end;
            return end == 0 ? [] : Encoding.UTF8.GetString(bytes, 0, end).Split('\n');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public void Dispose() => _timer.Stop();

    [GeneratedRegex(@"\] Generating level \d+ area ""(?<area>[^""]+)""")]
    private static partial Regex AreaPattern();
}
