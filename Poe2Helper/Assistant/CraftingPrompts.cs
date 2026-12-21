using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Poe2Helper.Assistant;

[McpServerPromptType]
internal sealed class CraftingPrompts
{
    public const string GoalAsk = """
        Wie komme ich auf diesem Item zu meinen markierten Mods (goalMods)?
        Zeig den günstigsten sinnvollen Weg von hier aus. Vergleiche, wo es sich lohnt, zwei Orbs oder Omen.
        """;

    public const string ImproveAsk = """
        Was kann ich an diesem Item am besten verbessern?
        Nenne die schwächsten Mods und freien Plätze und die zwei oder drei Schritte mit dem besten Verhältnis aus Chance und Kosten.
        Sag auch, wann man besser aufhört.
        """;

    private const string Rules = """
        Hol dir zuerst das Item mit current_item und lies crafting_rules.
        Chancen nur aus orb_outcomes, Preise nur aus prices oder dem cost von orb_outcomes, nichts schätzen.
        Was dort fehlt oder unbekannt ist, als unbekannt nennen.
        """;

    private const string TextAnswer = """
        Antworte auf Deutsch, kurz, als nummerierte Schritte: Orb mit Stärke und Omen, Chance, Kosten pro Versuch.
        Am Ende die ungefähren Gesamtkosten und das größte Risiko in einem Satz.
        """;

    public const string ItemChanged = "Das Item hat sich seit der letzten Frage geändert, hol es neu.";

    // Für das Fenster in der App, gilt bei jeder Frage im Gespräch
    public const string ChatInstructions = $"""
        Du hilfst beim Craften in Path of Exile 2 mit den Werkzeugen von PoE2 Helper.
        Hol das Item bei einer Rückfrage nur neu, wenn die App schreibt, dass es sich geändert hat.
        {Rules}
        Antworte auf Deutsch im vorgegebenen Format, ohne Markdown.
        text: so kurz wie möglich, das liest jemand nebenbei im Spiel.
        Mit Schritten: genau ein Satz, höchstens 15 Wörter. Vergleiche, Tiers und Begründungen gehören nicht hinein.
        Ohne Schritte: zuerst die Antwort in einem kurzen Satz, z. B. "Lohnt sich nicht.".
        Danach höchstens zwei Zeilen mit "- ", je höchstens 12 Wörter, nur das Wichtigste.
        Nie Rechenwege, Kosten nur in einer Einheit, keine Wiederholung früherer Antworten.
        steps: bei einem Weg oder Plan höchstens fünf echte Schritte, Vergleiche gehören in text oder detail. Sonst leer.
        title: Orb mit Stärke und Omen, kurz, z. B. "Greater Exalted + Dextral Exaltation".
        detail: was der Schritt bringt, höchstens acht Wörter.
        chance: Prozent aus orb_outcomes, null wenn unbekannt.
        cost: Kosten pro Versuch aus orb_outcomes, z. B. "2,26 Chaos Orb".
        items: die genauen Namen aus costItems.
        orb, strength, omen, lord, essence, markedMod: genau wie in current_item, damit die App den Schritt auswählen kann.
        null, wenn der Schritt keinen Orb aus current_item nutzt.
        total: ungefähre Gesamtkosten der Pflichtschritte in einer Einheit, gerechnet mit costExalted, nur Zahl und Einheit, z. B. "rund 54 Exalted Orb". Ohne Plan null.
        note: größtes Risiko oder wann man aufhört, ein Satz mit höchstens 15 Wörtern. Ohne Plan null.
        """;

    [McpServerPrompt(Name = "ziel")]
    [Description("Wie komme ich zu meinen markierten Mods?")]
    public static string Goal([Description("Gewünschte Mods, falls keine mit Stern markiert sind")] string? mods = null) => $"""
        {(string.IsNullOrWhiteSpace(mods) ? GoalAsk : GoalAsk.Replace("meinen markierten Mods (goalMods)", mods))}
        Fehlen markierte Mods und Angaben, frag nach den Zielen, statt zu raten.
        {Rules}
        {TextAnswer}
        """;

    [McpServerPrompt(Name = "verbessern")]
    [Description("Was kann ich hier am besten verbessern?")]
    public static string Improve() => $"""
        {ImproveAsk}
        {Rules}
        {TextAnswer}
        """;
}
