using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ModelContextProtocol.Server;
using Poe2Helper.Affixes;
using Poe2Helper.Kurse;

namespace Poe2Helper.Assistant;

// MCP-Server für Claude Code, gestartet als "Poe2Helper.exe --mcp". Das Fenster in der App gibt dazu die Datei
// mit dem Item seines Gesprächs an, ohne sie gilt das zuletzt geprüfte.
// Er liest nur, was die App schon gespeichert hat, dazu Preisverläufe von poe.ninja. Spiel und Zwischenablage fasst er nicht an.
internal static class AssistantServer
{
    public const string Argument = "--mcp";

    private const string Instructions = """
        Daten aus PoE2 Helper für Path of Exile 2: das zuletzt im Spiel geprüfte normale Item, Magic oder Rare,
        die Mods, die der Spieler darauf haben will, mögliche Mods mit Chancen je Orb, Omen und Essenz,
        Preise aus dem Currency Exchange und Crafting-Regeln. Alles nur lesend.
        """;

    private const string GeneralInstructions = "Dazu Regeltexte und Beschreibungen aus dem Spiel, Runen, Uniques mit Mods, Preise und Verläufe, Mods aller Basen und Genesis-Setups.";

    public static void Run(string? itemFile)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        var data = new CraftingData(itemFile);
        // Damit die erste Frage nicht darauf wartet
        _ = Task.Run(() => data.Catalog);
        builder.Services.AddSingleton(data);
        var server = builder.Services
            .AddMcpServer(options => options.ServerInstructions = itemFile is null ? $"{Instructions}\n{GeneralInstructions}" : Instructions)
            .WithStdioServerTransport()
            .WithTools<CraftingTools>()
            .WithTools<PathTools>()
            .WithPrompts<CraftingPrompts>();
        if (itemFile is null || ItemValues.Fits(data.ItemText))
            server.WithTools<ValueTools>();
        // Das Gespräch zu einem Item kommt ohne aus, jedes Werkzeug kostet dort nur Tokens
        if (itemFile is null)
            server.WithTools<GeneralTools>();
        builder.Services.PostConfigure<McpServerOptions>(options =>
        {
            foreach (var tool in options.ToolCollection ?? [])
                tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(Shorten(JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!));
        });
        builder.Build().Run();
    }

    // Dass eine Angabe fehlen darf, steht schon darin, dass sie nicht unter "required" steht. "null" zusätzlich zu erlauben kostet nur Tokens.
    private static JsonNode Shorten(JsonNode node)
    {
        if (node is JsonArray list)
        {
            foreach (var part in list.OfType<JsonNode>())
                Shorten(part);
        }
        if (node is not JsonObject schema)
            return node;
        if (schema.TryGetPropertyValue("default", out var standard) && standard is null)
            schema.Remove("default");
        if (schema["type"] is JsonArray types && types.Select(type => type!.GetValue<string>()).Where(type => type != "null").ToList() is [var only])
            schema["type"] = only;
        foreach (var (_, value) in schema.ToList())
        {
            if (value is not null)
                Shorten(value);
        }
        return node;
    }
}

// Mod-Daten und Kurse aus dem Speicher der App, Item, Wünsche und Kurse immer auf dem neuesten Stand
internal sealed class CraftingData(string? itemFile)
{
    private readonly SavedData<AffixCatalog> _pools = new("Affixes/pools.json", "affix-pools.json");
    private readonly SavedData<GameData> _game = new(GameData.Path, GameData.FileName);

    private readonly Lock _lock = new();
    private RateService? _market;
    private DateTime _marketSavedAt;

    // Die App lädt jede Stunde neue Kurse, der Server läuft oft länger
    public RateService Market
    {
        get
        {
            lock (_lock)
            {
                var savedAt = RateService.SavedAt;
                if (_market is null || _marketSavedAt != savedAt)
                    (_market, _marketSavedAt) = (new RateService(AppSettings.Load()), savedAt);
                return _market;
            }
        }
    }

    public PriceCheck Prices => new(Market);

    public AffixCatalog Catalog => _pools.Current;

    public GameData Game => _game.Current;

    // Mods, die der Spieler auf dem geprüften Item haben will, mit dem schlechtesten Tier, das reicht
    public IReadOnlyDictionary<string, int> Goals => ReadItem()?.Wanted ?? new Dictionary<string, int>();

    // Der kopierte Text, null wenn noch kein Item kopiert ist
    public string? ItemText => ReadItem()?.Text;

    // Unwanted: Mods, die der Spieler angekreuzt hat, sie dürfen weg
    public (AffixItem? Item, DateTimeOffset? CopiedAt, IReadOnlyList<string> Unwanted) LoadItem() =>
        ReadItem() is { } last ? (AffixItem.Parse(last.Text, Catalog), last.CopiedAt, last.Unwanted ?? []) : (null, null, []);

    private LastItem? ReadItem() => itemFile is null ? LastItem.Load() : LastItem.LoadFrom(itemFile);
}
