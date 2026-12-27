using Poe2Helper.Assistant;

namespace Poe2Helper.Affixes;

// Ohne Antwort wurde die Frage abgebrochen
internal sealed class TalkEntry
{
    public string Question { get; set; } = "";
    public ClaudeAnswer? Answer { get; set; }
}

// Alles zu einem Item: letzter Stand, Kreuze, gewünschte Mods und Gespräch
internal sealed class ItemNotes
{
    public string Key { get; set; } = "";
    public IReadOnlyList<string> Unwanted { get; set; } = [];
    // Gewünschte Mods mit dem schlechtesten Tier, das reicht
    public Dictionary<string, int> Wanted { get; set; } = [];
    public LastItem? Item { get; set; }
    // null, wenn das Item keinen Tab hat
    public DateTimeOffset? OpenedAt { get; set; }
    // Der Stand, den Claude zuletzt gelesen hat
    public LastItem? Asked { get; set; }
    public string? SessionId { get; set; }
    public List<TalkEntry> Talk { get; set; } = [];
}

// Merkt sich die zuletzt geprüften Items, das neueste steht vorne
internal sealed class ItemMemory
{
    private const string FileName = "item-notizen.json";
    private const int MostItems = 30;

    private readonly List<ItemNotes> _items = Storage.Load<List<ItemNotes>>(FileName) ?? [];

    public ItemNotes? Find(string key) => _items.FirstOrDefault(notes => notes.Key == key);

    public IReadOnlyList<ItemNotes> FindOpen() => _items.Where(notes => notes.OpenedAt is not null).ToList();

    // Je höher, desto länger nicht benutzt
    public int RankOf(ItemNotes notes) => _items.IndexOf(notes);

    public void Use(ItemNotes notes)
    {
        _items.Remove(notes);
        _items.RemoveAll(IsEmpty);
        _items.Insert(0, notes);
        if (_items.Count > MostItems)
            _items.RemoveRange(MostItems, _items.Count - MostItems);
    }

    public void Save() => Storage.Save(FileName, _items.Where(notes => !IsEmpty(notes)).ToList());

    private static bool IsEmpty(ItemNotes notes) => notes.Unwanted.Count == 0 && notes.Wanted.Count == 0 && notes.Talk.Count == 0 && notes.OpenedAt is null;
}
