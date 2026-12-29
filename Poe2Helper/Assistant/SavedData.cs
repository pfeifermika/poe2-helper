namespace Poe2Helper.Assistant;

// Daten, die die App lädt und speichert. Der Server läuft oft tagelang und liest sie neu, sobald sich die Datei ändert.
internal sealed class SavedData<T>(string path, string fileName) where T : class, ICatalog
{
    private readonly Lock _lock = new();
    private T? _data;
    private DateTime _savedAt;

    public T Current
    {
        get
        {
            lock (_lock)
            {
                var savedAt = Storage.ChangedAt(fileName);
                if (_data is null || savedAt != _savedAt)
                {
                    using var catalog = new OnlineCatalog<T>(path, fileName);
                    (_data, _savedAt) = (catalog.Catalog, savedAt);
                }
                return _data;
            }
        }
    }
}
