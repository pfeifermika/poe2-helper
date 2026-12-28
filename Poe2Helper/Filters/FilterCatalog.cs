using System.Text.Json.Serialization;
using Poe2Helper.Kurse;

namespace Poe2Helper.Filters;

[JsonConverter(typeof(JsonStringEnumConverter<FilterKind>))]
internal enum FilterKind { Waystone, Tablet }

// Pattern trifft im Item-Text nur diesen Mod. Types fehlt, wenn er auf jede Art von Tablet kann, Min und Max ohne Zahl im Text.
internal sealed record FilterMod(
    FilterKind Kind, string Id, string Name, string Group, IReadOnlyList<string>? Types, string Text, string Pattern,
    int? Min, int? Max, bool IsPercent, bool IsValueFirst)
{
    public bool FitsOn(IReadOnlyCollection<string> types) => Types is null || types.Count == 0 || Types.Any(types.Contains);

    public bool Matches(string search) => search.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(word => Name.Contains(word, StringComparison.OrdinalIgnoreCase) || Text.Contains(word, StringComparison.OrdinalIgnoreCase));
}

// Aus tools/filter_mods.py. Bilder je Stufe der Waystone und je Art von Tablet, ohne Adresse und Endung.
internal sealed record FilterCatalog(
    string Version, IReadOnlyDictionary<string, Dictionary<string, string>> Pictures, IReadOnlyList<FilterMod> Mods) : ICatalog
{
    public bool IsComplete => Pictures is not null && Mods is { Count: > 0 };

    public FilterMod? Find(FilterKind kind, string id) => Mods.FirstOrDefault(mod => mod.Kind == kind && mod.Id == id);

    public string? FindPicture(FilterKind kind, string key) =>
        Pictures.TryGetValue(kind.ToString(), out var pictures) && pictures.TryGetValue(key, out var path)
            ? $"{IconStore.PictureUrl}{path}.webp"
            : null;
}
