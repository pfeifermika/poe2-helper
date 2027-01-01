using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace Poe2Helper.Tree;

// Was im Spiel geskillt ist: ein Build als Anfang, danach jede Änderung aus dem Log.
internal sealed partial class TreeState : IDisposable
{
    private const string FileName = "baum.json";
    private const int CheckMs = 250;

    // Points: Id und Weapon Set, 0 heißt beide oder unbekannt
    private sealed record SavedState(Dictionary<string, int> Points, string? LogPath, long Position, bool IsUnsure);

    private readonly Lazy<SkillTree> _tree;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(CheckMs) };
    private SavedState? _saved = Storage.Load<SavedState>(FileName);
    private LogReader? _reader;

    public bool IsKnown => _saved is not null;

    // Eine Zeile im Log passte nicht zum Stand, etwa nach einem abgebrochenen Umskillen
    public bool IsUnsure => _saved is { IsUnsure: true };

    public event Action? Changed;

    public TreeState(Lazy<SkillTree> tree)
    {
        _tree = tree;
        _timer.Tick += (_, _) => Read();
    }

    // Punkte, die es nach einem Patch nicht mehr gibt, fallen weg
    public Dictionary<int, int> GetPoints()
    {
        var points = new Dictionary<int, int>();
        foreach (var (id, set) in _saved?.Points ?? [])
        {
            if (_tree.Value.Find(id) is { } point)
                points[point] = set;
        }
        return points;
    }

    public void SetReading(bool isReading)
    {
        if (!isReading)
        {
            _timer.Stop();
            SavePosition();
            return;
        }
        if (GameWindow.FindFolder() is { } folder)
            Open(Path.Combine(folder, "logs", "Client.txt"));
        if (_saved is not null && _reader is not null)
            _timer.Start();
    }

    private void Open(string path)
    {
        if (path == _reader?.Path || !File.Exists(path))
            return;
        var isSameLog = _saved?.LogPath == path;
        _reader = new LogReader(path, isSameLog ? _saved!.Position : new FileInfo(path).Length);
        // In einem anderen Log fehlt, was seit dem letzten Mal passiert ist
        if (_saved is { LogPath: not null } && !isSameLog)
        {
            Save(_saved.Points, isUnsure: true);
            Changed?.Invoke();
        }
    }

    public void Begin(IReadOnlyDictionary<int, int> points)
    {
        if (_reader is not null)
        {
            _reader.Position = new FileInfo(_reader.Path).Length;
            _timer.Start();
        }
        Save(points.ToDictionary(entry => _tree.Value.Points[entry.Key].Id, entry => entry.Value), isUnsure: false);
        Changed?.Invoke();
    }

    private void Read()
    {
        if (_saved is not { } saved || _reader is null)
            return;
        var points = saved.Points;
        var isUnsure = saved.IsUnsure;
        var hasChanged = false;
        foreach (var line in _reader.ReadNewLines())
        {
            if (!line.Contains("allocated passive skill id: ") || PassivePattern().Match(line) is not { Success: true } match
                // Atlas und Genesis Tree melden ihre Punkte genauso
                || _tree.Value.Find(match.Groups["id"].Value) is not { } point || _tree.Value.Points[point].Kind == PointKind.Start)
                continue;
            var id = _tree.Value.Points[point].Id;
            isUnsure |= !(match.Groups["removed"].Success ? points.Remove(id) : points.TryAdd(id, 0));
            hasChanged = true;
        }
        if (!hasChanged)
            return;
        Save(points, isUnsure);
        Changed?.Invoke();
    }

    private void Save(Dictionary<string, int> points, bool isUnsure)
    {
        _saved = new SavedState(points, _reader?.Path ?? _saved?.LogPath, _reader?.Position ?? _saved?.Position ?? 0, isUnsure);
        Storage.Save(FileName, _saved);
    }

    // Sonst liest die App beim nächsten Mal alles seit der letzten Änderung noch einmal
    private void SavePosition()
    {
        if (_saved is { } saved && _reader is not null && _reader.Position != saved.Position)
            Save(saved.Points, saved.IsUnsure);
    }

    public void Dispose()
    {
        _timer.Stop();
        SavePosition();
    }

    [GeneratedRegex(@"\] Successfully (?<removed>un)?allocated passive skill id: (?<id>[^\s,]+)")]
    private static partial Regex PassivePattern();
}
