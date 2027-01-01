using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Poe2Helper.Tree;

[JsonConverter(typeof(JsonStringEnumConverter<PointKind>))]
internal enum PointKind { Small, Notable, Keystone, Jewel, Start }

// Icon: Ausschnitt aus icons.webp als x, y, Breite, Höhe
internal sealed record TreePoint(
    string Id, double X, double Y, PointKind Kind, string Name, string[] Stats, int[]? Icon, bool IsAscendancy, bool CanAnoint);

// Mit Mittelpunkt ist die Linie ein Bogen
internal sealed record TreeLine(int From, int To, double? CenterX, double? CenterY);

// Der Passive Tree, tree.json und icons.webp schreibt tools/tree_data.py
internal sealed class SkillTree
{
    private sealed record TreeFile(Dictionary<string, string> Aliases, List<TreePoint> Points, List<TreeLine> Lines);

    private readonly Dictionary<string, int> _indexes = [];
    private readonly List<int>[] _neighbors;
    private readonly Dictionary<int, Brush?> _icons = [];
    private readonly Lazy<BitmapSource?> _sheet = new(LoadSheet);

    public IReadOnlyList<TreePoint> Points { get; }
    public IReadOnlyList<TreeLine> Lines { get; }

    public SkillTree()
    {
        using var stream = Open("tree.json");
        var file = JsonSerializer.Deserialize<TreeFile>(stream)!;
        Points = file.Points;
        Lines = file.Lines;
        for (var i = 0; i < Points.Count; i++)
            _indexes[Points[i].Id] = i;
        foreach (var (alias, id) in file.Aliases)
            _indexes[alias] = _indexes[id];
        _neighbors = Points.Select(_ => new List<int>()).ToArray();
        foreach (var line in Lines)
        {
            _neighbors[line.From].Add(line.To);
            _neighbors[line.To].Add(line.From);
        }
    }

    public int? Find(string id) => _indexes.TryGetValue(id, out var index) ? index : null;

    public IReadOnlyList<int> NeighborsOf(int point) => _neighbors[point];

    public Brush? IconOf(int point)
    {
        if (_icons.TryGetValue(point, out var icon))
            return icon;
        if (Points[point].Icon is [var x, var y, var width, var height] && _sheet.Value is { } sheet)
        {
            icon = new ImageBrush(new CroppedBitmap(sheet, new Int32Rect(x, y, width, height)));
            icon.Freeze();
        }
        return _icons[point] = icon;
    }

    // Ohne Bilder sind die Punkte nur Kreise, der Vergleich geht trotzdem
    private static BitmapSource? LoadSheet()
    {
        try
        {
            using var stream = Open("tree-icons.webp");
            var sheet = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            sheet.Freeze();
            return sheet;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or FormatException or COMException)
        {
            return null;
        }
    }

    private static Stream Open(string name) => typeof(SkillTree).Assembly.GetManifestResourceStream(name)!;
}
