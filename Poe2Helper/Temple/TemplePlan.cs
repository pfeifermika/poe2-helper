namespace Poe2Helper.Temple;

// Antworten von web/bridge.mjs. Alle Maße in Pixeln ab der linken oberen Ecke des Spiels.

// Mitte des obersten Felds und der Abstand zum nächsten Feld
internal sealed record TempleGeometry(double X, double Y, double Dx, double Dy);

// Eine Karte oder ein Medaillon am Rand
internal sealed record TempleArea(double X, double Y, double Size, bool IsMedallion);

internal sealed record TempleStep(int Tile, string Name, TempleArea? From, string Effect);

internal sealed record TempleMedallion(int Tile, string Kind, TempleArea? From);

internal sealed record TempleRoom(string Id, string Name);

internal sealed record TemplePlan
{
    public bool IsFound { get; init; }
    public TempleGeometry Geometry { get; init; } = new(0, 0, 1, 1);
    // Alle Karten auf der Hand von oben nach unten
    public IReadOnlyList<TempleArea> Cards { get; init; } = [];
    public IReadOnlyList<TempleStep> Steps { get; init; } = [];
    public IReadOnlyList<TempleMedallion> Medallions { get; init; } = [];
    public TempleArea? Reroll { get; init; }
    public IReadOnlyList<int> Unclear { get; init; } = [];
    public IReadOnlyList<TempleArea> UnclearCards { get; init; } = [];
    public bool IsCovered { get; init; }
    public bool HasCards { get; init; }
    // Belohnungen vom Architect, dafür muss das Spiel die erlaubten Felder grün zeigen
    public bool HasRewards { get; init; }
    public bool NeedsSlots { get; init; }
    public bool IsRoyalAtRisk { get; init; }
    // Was zum eigenen Layout noch fehlt
    public IReadOnlyList<int> Missing { get; init; } = [];
    // Stand des Tempels für das nächste Lesen, sonst weiß der Solver nicht, welcher Path vorher ein Raum war
    public string? Saved { get; init; }
}

internal sealed record TempleRequest(string Action)
{
    public int Id { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string? Goal { get; init; }
    public string? Layout { get; init; }
    public string? Saved { get; init; }
    public bool HasProgress { get; init; }
    public bool HasAllPoints { get; init; }
    // Vom Nutzer gewählte Räume je Feld, null ist leer
    public IReadOnlyDictionary<int, string?>? Fixes { get; init; }
    public string? Text { get; init; }
}
