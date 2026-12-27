using Poe2Helper.Assistant;

namespace Poe2Helper.Affixes;

// Ein geladenes Item mit allem, was im Fenster dazu gewählt ist
internal sealed class ItemTab
{
    public const string AllMods = "Alle Mods";

    // Ob im Spiel ein Orb benutzt wurde, merkt die App nicht. Die Zeit ist geschätzt.
    private static readonly TimeSpan OldAfter = TimeSpan.FromMinutes(10);

    public ItemNotes Notes { get; init; } = new();
    public AffixItem? Item { get; private set; }
    public TalkState Talk { get; set; }
    public HashSet<(string, string, int?)> Added { get; private set; } = [];
    public HashSet<(string, string, int?)> Unwanted { get; private set; } = [];
    public (string, string, int?)? Marked { get; set; }
    public string Orb { get; set; } = AllMods;
    public int Strength { get; set; }
    public string? Omen { get; set; }
    public string? Lord { get; set; }
    public SpecialMod? Essence { get; set; }
    public string? OpenMod { get; set; }
    public string Search { get; set; } = "";
    public double Scroll { get; set; }

    public IReadOnlyList<string> UnwantedKeys =>
        Item?.Affixes.Where(affix => Unwanted.Contains(affix.Identity)).Select(affix => affix.Key).ToList() ?? [];

    private TimeSpan Age => Notes.Item is { } last ? DateTimeOffset.UtcNow - last.CopiedAt : TimeSpan.Zero;

    // Ein korrumpiertes Item ändert sich nicht mehr
    public bool IsOld => Item is { Lock: null } && Age > OldAfter;

    public string AgeText => Age switch
    {
        { TotalMinutes: < 1 } => "gerade eben",
        { TotalHours: < 1 } age => $"vor {(int)age.TotalMinutes} Min.",
        { TotalDays: < 1 } age => $"vor {(int)age.TotalHours} Std.",
        { TotalDays: < 2 } => "vor 1 Tag",
        var age => $"vor {(int)age.TotalDays} Tagen",
    };

    public void Read(AffixItem item)
    {
        // Ein Fractured Mod kann nicht mehr weg
        var removable = item.Affixes.Where(affix => !affix.IsFractured).ToList();
        if (Item is { } old)
        {
            var before = old.Affixes.Select(affix => affix.Identity).ToHashSet();
            var after = item.Affixes.Select(affix => affix.Identity).ToHashSet();
            // Nochmal kopiert bleibt der neue Mod markiert
            if (!before.SetEquals(after))
                Added = after.Except(before).ToHashSet();
            Unwanted.IntersectWith(removable.Select(affix => affix.Identity));
        }
        else
        {
            Unwanted = removable.Where(affix => Notes.Unwanted.Contains(affix.Key)).Select(affix => affix.Identity).ToHashSet();
        }
        Item = item;
    }
}
