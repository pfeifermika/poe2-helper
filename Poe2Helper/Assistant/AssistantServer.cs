using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Poe2Helper.Affixes;
using Poe2Helper.Kurse;

namespace Poe2Helper.Assistant;

// MCP-Server für Claude Code, gestartet als "Poe2Helper.exe --mcp".
// Er liest nur, was die App schon gespeichert hat, und fasst weder Spiel noch Zwischenablage an.
internal static class AssistantServer
{
    public const string Argument = "--mcp";

    private const string Instructions = """
        Daten aus PoE2 Helper für Path of Exile 2: das zuletzt im Spiel geprüfte Rare oder Magic,
        die Mods mit Stern als Ziel, mögliche Mods mit Chancen je Orb, Omen und Essenz,
        Preise aus dem Currency Exchange und Crafting-Regeln. Alles nur lesend.
        """;

    public static void Run()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton(new CraftingData());
        builder.Services
            .AddMcpServer(options => options.ServerInstructions = Instructions)
            .WithStdioServerTransport()
            .WithTools<CraftingTools>()
            .WithPrompts<CraftingPrompts>();
        builder.Build().Run();
    }
}

// Mod-Daten und Kurse aus dem Speicher der App, Item und Sterne bei jedem Aufruf neu
internal sealed class CraftingData
{
    private readonly OnlineCatalog<AffixCatalog> _pools = new("Affixes/pools.json", "affix-pools.json");

    public PriceCheck Prices { get; } = new(new RateService(AppSettings.Load()));

    public AffixCatalog Catalog => _pools.Catalog;

    public static IReadOnlySet<string> Goal => AppSettings.Load().MarkedMods;

    public (AffixItem? Item, DateTimeOffset? CopiedAt) LoadItem() =>
        LastItem.Load() is { } last ? (AffixItem.Parse(last.Text, Catalog), last.CopiedAt) : (null, null);
}
