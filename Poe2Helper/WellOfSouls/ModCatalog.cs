namespace Poe2Helper.WellOfSouls;

// Ohne Tier sind Mods, die es nur durch Desecration gibt
internal sealed record CatalogMod(string Kind, string Text, int? Tier);

// Uniques haben einen eigenen Pool unter ihrem Namen
internal sealed record ModCatalog(
    string Version, Dictionary<string, string> Bases, HashSet<string> Uniques, Dictionary<string, List<CatalogMod>> Pools)
    : ICatalog
{
    public bool IsComplete =>
        Bases is { Count: > 0 } && Uniques is not null && Pools is not null
        && Bases.Values.Concat(Uniques).All(name => Pools.GetValueOrDefault(name) is { Count: > 0 });
}
