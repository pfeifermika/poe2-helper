using Poe2Helper.Assistant;

namespace Poe2Helper.Affixes;

// Ein geladenes Item mit allem, was im Fenster dazu gewählt ist
internal sealed class ItemTab
{
    public const string NextOrb = "Nächster Orb";

    // Ob im Spiel ein Orb benutzt wurde, merkt die App nicht. Die Zeit ist geschätzt.
    private static readonly TimeSpan OldAfter = TimeSpan.FromMinutes(10);

    public ItemNotes Notes { get; init; } = new();
    public AffixItem? Item { get; private set; }
    public TalkState Talk { get; set; }
    public HashSet<AffixIdentity> Added { get; private set; } = [];
    public HashSet<AffixIdentity> Unwanted { get; private set; } = [];
    public AffixIdentity? Marked { get; set; }
    public string Orb { get; set; } = NextOrb;
    public string? Strength { get; set; }
    public string? Omen { get; set; }
    public string? Lord { get; set; }
    public SpecialMod? Essence { get; set; }
    public string? OpenMod { get; set; }
    // Die Seite, für die gerade ein Mod gewählt wird
    public string? Picking { get; set; }
    // Der Mod in der Auswahl, dessen Tiers aufgeklappt sind
    public string? OpenWanted { get; set; }
    public string Search { get; set; } = "";
    public double Scroll { get; set; }

    // Alles, was auf das fertige Item kommen kann
    public IReadOnlyList<WantedMod> Mods { get; private set; } = [];

    // Gewünschte Mods, die noch nicht gut genug drauf sind, mit dem schlechtesten Tier, das reicht
    public IReadOnlyList<(WantedMod Mod, int WorstTier)> Missing => Mods
        .Where(mod => Notes.Wanted.ContainsKey(mod.Key)).Select(mod => (Mod: mod, WorstTier: Notes.Wanted[mod.Key]))
        .Where(entry => !Kept.Any(affix => entry.Mod.IsMetBy(affix, entry.WorstTier))).ToList();

    // Wünsche, die auf dieses Item nicht mehr kommen können, etwa aus einer Greater Essence, seit es Rare ist.
    // Ob so ein Mod schon drauf ist, erkennt die App nicht immer.
    public IReadOnlyList<string> OutOfReach => Notes.Wanted.Keys
        .Where(key => Mods.All(mod => mod.Key != key) && !IsOnItem(key)).ToList();

    // Bei einer Auswahl wie „Strength, Dexterity or Intelligence“ steht auf dem Item nur, was es geworden ist
    private bool IsOnItem(string key)
    {
        var choices = Item?.Pool.Specials.Where(mod => mod.IsChoice && mod.Key == key).ToList() ?? [];
        return Kept.Any(affix => affix.Key == key
            || choices.Exists(mod => mod.Kind == affix.Kind && affix.Groups.Any(group => mod.Groups.Contains(group))));
    }

    // Ein Mark ist noch kein Mod, für den Platz lässt sich noch einer wählen
    public IEnumerable<ItemAffix> Kept => Item?.Affixes.Where(affix => !affix.IsMark && !Unwanted.Contains(affix.Identity)) ?? [];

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
        var removable = item.Affixes.Where(affix => affix.CanBeUnwanted).ToList();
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
        Mods = WantedMod.AllFor(item);
    }
}
