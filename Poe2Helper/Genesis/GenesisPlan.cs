using System.Text.Json;

namespace Poe2Helper.Genesis;

// Choice ist die Auswahl, die der Punkt im Spiel verlangt. IsExtra braucht zusätzliche Punkte aus dem Atlas.
internal sealed record GenesisPoint(int X, int Y, int Number, string Name, string Effect, string? Choice, bool IsExtra);

internal sealed record GenesisStart(int X, int Y, string Name);

internal sealed record GenesisDot(int X, int Y);

internal sealed record GenesisEdge(int X1, int Y1, int X2, int Y2, bool IsOn);

internal sealed record GenesisPlan(
    string Name,
    string? ExtraTitle,
    GenesisStart Start,
    IReadOnlyList<GenesisPoint> Points,
    IReadOnlyList<GenesisDot> Dots,
    IReadOnlyList<GenesisEdge> Edges)
{
    public static IReadOnlyList<GenesisPlan> LoadAll()
    {
        using var stream = typeof(GenesisPlan).Assembly.GetManifestResourceStream("genesis-plans.json")!;
        return JsonSerializer.Deserialize<List<GenesisPlan>>(stream)!;
    }
}
