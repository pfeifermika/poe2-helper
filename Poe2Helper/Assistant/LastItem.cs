using System.IO;
using System.Text.Json;

namespace Poe2Helper.Assistant;

// Ein geprüftes Item mit den Wünschen dazu, damit Claude es lesen kann.
// Wanted: Mods, die noch drauf sollen, mit dem schlechtesten Tier, das reicht. Es können mehr sein als Plätze.
internal sealed record LastItem(
    string Text, DateTimeOffset CopiedAt, IReadOnlyList<string>? Unwanted = null, IReadOnlyDictionary<string, int>? Wanted = null)
{
    private const string FileName = "letztes-item.json";

    private static readonly IReadOnlyDictionary<string, int> NoMods = new Dictionary<string, int>();

    public static LastItem? Load() => Storage.Load<LastItem>(FileName);

    public static LastItem? LoadFrom(string path) => JsonSerializer.Deserialize<LastItem>(File.ReadAllText(path));

    public void Save() => Storage.Save(FileName, this);

    public void SaveTo(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));

    public bool IsSameItem(LastItem other) => Text == other.Text && IsSame(Unwanted, other.Unwanted);

    public bool IsSameAs(LastItem other) => IsSameItem(other) && (Wanted ?? NoMods).ToHashSet().SetEquals(other.Wanted ?? NoMods);

    private static bool IsSame(IReadOnlyList<string>? one, IReadOnlyList<string>? other) => (one ?? []).ToHashSet().SetEquals(other ?? []);
}
