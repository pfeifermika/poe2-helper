using System.Text.Json;

namespace Poe2Helper.Assistant;

internal sealed record CraftStep(
    string Title, string? Detail, double? Chance, string? Cost, string[]? Items,
    string? Orb, string? Strength, string? Omen, string? Lord, string? Essence, string? MarkedMod, double? Risk = null);

internal sealed record ClaudeAnswer(string Text, IReadOnlyList<CraftStep>? Steps, string? Total, string? Note, string? Idea = null)
{
    public const string Schema = """
        {"type":"object","additionalProperties":false,"required":["text","steps","total","note","idea"],
         "properties":{
          "text":{"type":"string"},
          "steps":{"type":"array","items":{"type":"object","additionalProperties":false,
            "required":["title","detail","chance","cost","items","orb","strength","omen","lord","essence","markedMod","risk"],
            "properties":{
             "title":{"type":"string"},"detail":{"type":["string","null"]},"chance":{"type":["number","null"]},
             "cost":{"type":["string","null"]},"items":{"type":"array","items":{"type":"string"}},
             "orb":{"type":["string","null"]},"strength":{"type":["string","null"]},"omen":{"type":["string","null"]},
             "lord":{"type":["string","null"]},"essence":{"type":["string","null"]},"markedMod":{"type":["string","null"]},
             "risk":{"type":["number","null"]}}}},
          "total":{"type":["string","null"]},"note":{"type":["string","null"]},"idea":{"type":["string","null"]}}}
        """;

    // Für Fragen ohne Item: Zeilen ohne Auswahl auf der Seite „Crafting“
    public const string GeneralSchema = """
        {"type":"object","additionalProperties":false,"required":["text","steps","total","note"],
         "properties":{
          "text":{"type":"string"},
          "steps":{"type":"array","items":{"type":"object","additionalProperties":false,
            "required":["title","detail","chance","cost","items"],
            "properties":{
             "title":{"type":"string"},"detail":{"type":["string","null"]},"chance":{"type":["number","null"]},
             "cost":{"type":["string","null"]},"items":{"type":"array","items":{"type":"string"}}}}},
          "total":{"type":["string","null"]},"note":{"type":["string","null"]}}}
        """;

    // Was Claude gerade tut, für die Anzeige während der Arbeit: (läuft, erledigt)
    public static (string Running, string Done) Describe(string tool, JsonElement input)
    {
        string? Read(string name) => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        switch (tool.Split("__").Last())
        {
            case "current_item":
                return ("Liest das Item", "Item gelesen");
            case "crafting_rules":
                return ("Liest die Regeln", "Regeln gelesen");
            case "mod_pool":
                return ("Liest die Mods der Basis", "Mods der Basis gelesen");
            case "prices":
                return ("Holt Preise", "Preise geholt");
            case "compare_orbs":
                var isWhatIf = input.ValueKind == JsonValueKind.Object && new[] { "removed", "added" }.Any(name =>
                    input.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0);
                return isWhatIf ? ("Rechnet den nächsten Schritt", "Nächsten Schritt gerechnet") : ("Vergleicht alle Orbs", "Alle Orbs verglichen");
            case "craft_path":
                return ("Spielt ganze Wege durch", "Ganze Wege gerechnet");
            case "item_values":
                return ("Rechnet Schaden und Defences", "Schaden und Defences gerechnet");
            case "orb_outcomes":
                var orb = string.Join(" ", new[] { Read("strength"), Read("orb") }.Where(part => !string.IsNullOrEmpty(part)));
                var extra = new[] { Read("omen"), Read("lord"), Read("essence"), Read("markedMod") }.Where(part => !string.IsNullOrEmpty(part));
                var name = string.Join(" + ", new[] { orb }.Concat(extra));
                return ($"Rechnet {name}", $"{name} gerechnet");
            case "market":
                var wanted = Read("search") ?? Read("category");
                return wanted is null ? ("Liest die Kurse", "Kurse gelesen") : ($"Sucht Preise: {wanted}", $"Preise gelesen: {wanted}");
            case "price_history":
                return ("Holt den Preisverlauf", "Preisverlauf geholt");
            case "price_trends":
                return ($"Holt Trends: {Read("category")}", $"Trends geholt: {Read("category")}");
            case "find_mods":
                return ($"Sucht Mods: {Read("search")}", $"Mods gesucht: {Read("search")}");
            case "game_text":
                return ($"Schlägt nach: {Read("search")}", $"Nachgeschlagen: {Read("search")}");
            case "augments":
                return ("Sucht Runen", "Runen gesucht");
            case "uniques":
                return ($"Sucht Uniques: {Read("search")}", $"Uniques gesucht: {Read("search")}");
            case "genesis_plans":
                return ("Liest die Genesis-Setups", "Genesis-Setups gelesen");
            case "WebSearch":
                return ($"Sucht im Web: {Read("query")}", $"Im Web gesucht: {Read("query")}");
            case "WebFetch":
                var host = Uri.TryCreate(Read("url"), UriKind.Absolute, out var url) ? url.Host : "eine Webseite";
                return ($"Liest {host}", $"{host} gelesen");
            case "StructuredOutput":
                return ("Schreibt die Antwort", "Antwort geschrieben");
            default:
                return ($"Nutzt {tool}", $"{tool} genutzt");
        }
    }
}
