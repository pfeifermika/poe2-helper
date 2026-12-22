using System.IO;
using System.Text;
using System.Windows.Threading;

namespace Poe2Helper.Genesis;

// Liest neue Zeilen aus dem Log des Spiels, solange es im Vordergrund ist.
internal sealed class GameLog : IDisposable
{
    private const int CheckMs = 250;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(CheckMs) };
    private string? _path;
    private long _position;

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
    }

    private void Open(string path)
    {
        if (path == _path || !File.Exists(path))
            return;
        _path = path;
        _position = new FileInfo(path).Length;
    }

    private void Read()
    {
        foreach (var line in ReadNewLines())
        {
            if (line.Contains("[DEBUG Client") && line.Contains("] Generating level "))
                AreaChanged?.Invoke();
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
}
