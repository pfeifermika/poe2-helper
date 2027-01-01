using System.Text.Json.Serialization;
using Poe2Helper.Kurse;

namespace Poe2Helper;

internal sealed record Favorite(string From, string To);

// Abstand zur linken oberen Ecke des Spiels in Pixeln
internal sealed record WindowOffset(int X, int Y);

internal sealed record WindowSize(double Width, double Height);

internal sealed class AppSettings
{
    private const string FileName = "einstellungen.json";

    public bool IsStartHintOn { get; set; } = true;
    // Die Tasten stehen nur beim allerersten Spielstart dabei
    public bool HasSeenKeys { get; set; }
    // null = aktuelle Liga
    public string? League { get; set; }
    public KeyCombo Hotkey { get; set; } = KeyCombo.Default;
    public KeyCombo CheckHotkey { get; set; } = CheckKey.GameCopy;
    public bool IsItemCheckOn { get; set; } = true;
    public bool IsWellOn { get; set; } = true;
    public bool IsExpeditionOn { get; set; } = true;
    public bool IsTempleOn { get; set; } = true;
    // Namen wie in Temple/web/bridge.mjs
    public string TempleGoal { get; set; } = "Atziri";
    public string? TempleLayout { get; set; }
    public WindowOffset? TemplePosition { get; set; }
    // Atlaspunkt Transcendent Progress, erst damit gibt es T4
    public bool HasTempleProgress { get; set; }
    public bool HasAllTemplePoints { get; set; }
    public bool IsAffixesOn { get; set; } = true;
    // Taste, Platz und Größe gehörten früher nur dem Affix-Fenster und heißen in der Datei noch so
    [JsonPropertyName("AffixHotkey")]
    public KeyCombo OverlayHotkey { get; set; } = KeyCombo.OverlayDefault;
    [JsonPropertyName("AffixPosition")]
    public WindowOffset? OverlayPosition { get; set; }
    [JsonPropertyName("AffixSize")]
    public WindowSize? OverlaySize { get; set; }
    public PageKind LastPage { get; set; }
    public HashSet<string> MarkedMods { get; set; } = [];
    // null = Standard von Claude Code
    public string? ClaudeModel { get; set; }
    public WindowOffset? ClaudePosition { get; set; }
    public WindowOffset? GeneralClaudePosition { get; set; }
    public WindowSize? ClaudeSize { get; set; }
    public bool IsFilterOn { get; set; } = true;
    public bool IsTreeOn { get; set; } = true;
    // Name des Buildfiles ohne Endung
    public string? TreeBuild { get; set; }
    public bool IsHideoutOn { get; set; } = true;
    public KeyCombo HideoutHotkey { get; set; } = KeyCombo.HideoutDefault;
    public bool IsGenesisOn { get; set; } = true;
    public KeyCombo GenesisHotkey { get; set; } = KeyCombo.GenesisDefault;
    public string? GenesisPlan { get; set; }
    public WindowOffset? GenesisPosition { get; set; }
    public bool IsArcaneSurgeOn { get; set; } = true;
    public KeyCombo ManaFlaskKey { get; set; } = KeyCombo.ManaFlaskDefault;
    public WindowOffset? BuffPosition { get; set; }
    public List<Favorite> Favorites { get; set; } =
    [
        new(Orbs.Divine, Orbs.Chaos),
        new(Orbs.Divine, Orbs.Exalted),
        new(Orbs.Chaos, Orbs.Exalted),
    ];

    public static AppSettings Load() => Storage.Load<AppSettings>(FileName) ?? new AppSettings();

    public void Save() => Storage.Save(FileName, this);

    public void Change(Action change)
    {
        change();
        Save();
    }
}
