namespace Poe2Helper.Filters;

internal sealed class FilterStore
{
    private const string FileName = "filter.json";

    public List<ItemFilter> Filters { get; } = Storage.Load<List<ItemFilter>>(FileName) ?? ItemFilter.CreateExamples();

    public void Save() => Storage.Save(FileName, Filters);
}
