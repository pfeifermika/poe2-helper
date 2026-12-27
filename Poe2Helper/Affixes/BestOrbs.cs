using Poe2Helper.Assistant;
using Poe2Helper.Kurse;

namespace Poe2Helper.Affixes;

// Was eine Auswahl von den gewünschten Mods bringen kann. Loss: Chance, dass ein Mod weggeht, der bleiben soll.
internal sealed record BestOrb(OrbChoice Choice, IReadOnlyList<ModOdds> Hits, double Loss)
{
    // Ohne die Mods, deren Chance niemand kennt
    public double Chance { get; } = Hits.Sum(hit => hit.Chance ?? 0);

    public bool HasUnknown { get; } = Hits.Any(hit => hit.Chance is null);
}

internal static class BestOrbs
{
    private const double SureLoss = 0.995;

    // Je Orb und Essenz nur die Auswahl mit dem niedrigsten Preis pro Treffer
    public static IReadOnlyList<BestOrb> Find(
        AffixItem item, IReadOnlyDictionary<string, int> wanted, Func<ItemAffix, bool> isUnwanted, PriceCheck prices)
    {
        var options = OrbComparison.All(item)
            .Where(entry => entry.Choice.Marked is not { } marked || isUnwanted(marked))
            .Select(entry => new BestOrb(
                entry.Choice, OrbComparison.HitsOf(entry.Choice, entry.Outcome, wanted),
                entry.Outcome.Losses.Where(loss => !isUnwanted(loss.Key)).Sum(loss => loss.Value)))
            .Where(option => option.Hits.Count > 0 && option.Loss < SureLoss)
            .ToList();
        var known = prices.FindAllExalted(options.SelectMany(option => option.Choice.Items).Distinct());

        double Cost(BestOrb option) => option.Choice.Items.Sum(name => known.TryGetValue(name, out var price) ? price : double.PositiveInfinity);
        double Success(BestOrb option) => option.Chance * (1 - option.Loss);

        return options.GroupBy(option => (option.Choice.Orb.Label, option.Choice.Essence?.Source))
            .Select(group => group.OrderBy(option => Cost(option) / Success(option)).ThenBy(option => option.Choice.Items.Length)
                .ThenBy(Cost).ThenBy(option => option.Loss).First())
            .OrderByDescending(Success).ThenBy(Cost)
            .ToList();
    }

    // Für Mods, die gerade kein Orb bringt
    public static string WhyNot(AffixItem item, WantedMod mod)
    {
        if (!item.IsMagic || item.Affixes.Any(mod.Excludes))
            return "Dafür muss erst ein Mod weg";
        return item.IsNormal && !mod.NeedsRare ? "Erst, wenn das Item Magic ist" : "Erst, wenn das Item Rare ist";
    }
}
