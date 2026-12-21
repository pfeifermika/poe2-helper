namespace Poe2Helper.Assistant;

// Das zuletzt geprüfte Rare oder Magic, damit Claude es lesen kann
internal sealed record LastItem(string Text, DateTimeOffset CopiedAt)
{
    private const string FileName = "letztes-item.json";

    public static LastItem? Load() => Storage.Load<LastItem>(FileName);

    public static void Save(string text) => Storage.Save(FileName, new LastItem(text, DateTimeOffset.UtcNow));
}
