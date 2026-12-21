using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Poe2Helper.Affixes;
using Poe2Helper.Kurse;

namespace Poe2Helper.Assistant;

// MCP-Server für Claude Code, gestartet als "Poe2Helper.exe --mcp". Das Fenster in der App gibt dazu die Datei
// mit dem Item seines Gesprächs an, ohne sie gilt das zuletzt geprüfte.
// Er liest nur, was die App schon gespeichert hat, und fasst weder Spiel noch Zwischenablage an.
internal static class AssistantServer
{
    public const string Argument = "--mcp";

    private const string Instructions = """
        Daten aus PoE2 Helper für Path of Exile 2: das zuletzt im Spiel geprüfte Rare oder Magic,
        die Mods mit Stern als Ziel, mögliche Mods mit Chancen je Orb, Omen und Essenz,
        Preise aus dem Currency Exchange und Crafting-Regeln. Alles nur lesend.
        """;

    public static void Run(string? itemFile)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton(new CraftingData(itemFile));
        builder.Services
            .AddMcpServer(options => options.ServerInstructions = Instructions)
            .WithStdioServerTransport()
            .WithTools<CraftingTools>()
            .WithPrompts<CraftingPrompts>();
        builder.Build().Run();
    }
}

// Mod-Daten und Kurse aus dem Speicher der App, Item und Sterne bei jedem Aufruf neu
internal sealed class CraftingData(string? itemFile)
{
    private readonly OnlineCatalog<AffixCatalog> _pools = new("Affixes/pools.json", "affix-pools.json");

    public PriceCheck Prices { get; } = new(new RateService(AppSettings.Load()));

    public AffixCatalog Catalog => _pools.Catalog;

    public IReadOnlySet<string> Goal => ReadItem()?.Goals?.ToHashSet() ?? AppSettings.Load().MarkedMods;

    // Unwanted: Mods, die der Spieler angekreuzt hat, sie dürfen weg
    public (AffixItem? Item, DateTimeOffset? CopiedAt, IReadOnlyList<string> Unwanted) LoadItem() =>
        ReadItem() is { } last ? (AffixItem.Parse(last.Text, Catalog), last.CopiedAt, last.Unwanted ?? []) : (null, null, []);

    private LastItem? ReadItem() => itemFile is null ? LastItem.Load() : LastItem.LoadFrom(itemFile);
}
