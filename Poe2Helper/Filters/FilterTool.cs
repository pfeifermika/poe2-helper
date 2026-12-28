namespace Poe2Helper.Filters;

// Filter für die Suche im Stash: Waystones und Tablets nach Mods und Werten.
internal sealed class FilterTool : IDisposable
{
    private readonly OnlineCatalog<FilterCatalog> _catalog = new("Filters/mods.json", "filter-mods.json");
    private readonly FilterStore _store = new();

    public OnOffSetting OnOff { get; }

    public FilterTool(AppSettings settings, HelperOverlay overlay)
    {
        OnOff = new OnOffSetting(settings.IsFilterOn, isOn => settings.Change(() => settings.IsFilterOn = isOn));
        overlay.Add(PageKind.Filter, new FilterPage(_catalog, _store), OnOff);
        _catalog.Start();
    }

    public void Dispose()
    {
        _store.Save();
        _catalog.Dispose();
    }
}
