using System.IO;
using System.Text.Json;

namespace Poe2Helper.Assistant;

// Ein geprüftes Rare oder Magic mit den Wünschen dazu, damit Claude es lesen kann.
// Goals steht nur im festen Stand einer Frage, sonst gelten die Sterne aus den Einstellungen.
internal sealed record LastItem(
    string Text, DateTimeOffset CopiedAt, IReadOnlyList<string>? Unwanted = null, IReadOnlyList<string>? Goals = null)
{
    private const string FileName = "letztes-item.json";

    public static LastItem? Load() => Storage.Load<LastItem>(FileName);

    public static LastItem? LoadFrom(string path) => JsonSerializer.Deserialize<LastItem>(File.ReadAllText(path));

    public void Save() => Storage.Save(FileName, this);

    public void SaveTo(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));

    public bool IsSameItem(LastItem other) => Text == other.Text && IsSame(Unwanted, other.Unwanted);

    public bool IsSameAs(LastItem other) => IsSameItem(other) && IsSame(Goals, other.Goals);

    private static bool IsSame(IReadOnlyList<string>? one, IReadOnlyList<string>? other) => (one ?? []).ToHashSet().SetEquals(other ?? []);
}
