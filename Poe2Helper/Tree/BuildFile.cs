using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Poe2Helper.Tree;

// Ein Build aus dem Ordner BuildPlanner des Spiels. Points nennt zu jedem Punkt das Weapon Set, 0 heißt beide.
internal sealed record BuildFile(IReadOnlyDictionary<int, int> Points, string? Anoint, int UnknownCount)
{
    private const string Ending = ".build";
    // Belohnungen aus Quests stehen auch als Punkte in der Datei
    private const string QuestStart = "QuestFlag";

    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Path of Exile 2", "BuildPlanner");

    public static List<string> FindNames()
    {
        try
        {
            return new DirectoryInfo(Folder).GetFiles("*" + Ending)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Select(file => Path.GetFileNameWithoutExtension(file.Name))
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static void OpenFolder()
    {
        Directory.CreateDirectory(Folder);
        Process.Start(new ProcessStartInfo(Folder) { UseShellExecute = true });
    }

    // null, wenn sich die Datei nicht lesen lässt
    public static BuildFile? Load(string name, SkillTree tree)
    {
        try
        {
            using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(Folder, name + Ending)));
            var points = new Dictionary<int, int>();
            var unknown = 0;
            if (file.RootElement.TryGetProperty("passives", out var passives))
            {
                foreach (var passive in passives.EnumerateArray())
                {
                    var isPlain = passive.ValueKind == JsonValueKind.String;
                    var id = (isPlain ? passive : passive.GetProperty("id")).GetString()!;
                    if (tree.Find(id) is { } point)
                    {
                        if (tree.Points[point].Kind != PointKind.Start)
                            points[point] = !isPlain && passive.TryGetProperty("weapon_set", out var set) ? set.GetInt32() : 0;
                    }
                    else if (!id.StartsWith(QuestStart, StringComparison.Ordinal))
                    {
                        unknown++;
                    }
                }
            }

            // Ein Anoint ist mit keinem anderen Punkt verbunden. Das Log nennt ihn nicht, deshalb zählt er beim Vergleich nicht.
            var anoints = points.Keys
                .Where(point => tree.Points[point].CanAnoint && !tree.NeighborsOf(point).Any(points.ContainsKey))
                .ToList();
            foreach (var point in anoints)
                points.Remove(point);
            return new BuildFile(points, anoints.Count > 0 ? string.Join(", ", anoints.Select(point => tree.Points[point].Name)) : null, unknown);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
            or KeyNotFoundException or FormatException or ArgumentException)
        {
            return null;
        }
    }
}
