using Poe2Helper.Assistant;

namespace Poe2Helper.Affixes;

// Orb, Stärke und Omen, wie Claude sie nennt: kurz wie in current_item oder mit dem vollen Namen des Items
internal sealed record StepNames(CraftingOrb Orb, OrbStrength? Strength, OrbOmen? Omen, OrbOmen? Lord, string? Essence)
{
    private const string OmenPrefix = "Omen of ";

    // Ein Schritt aus einer Antwort für dieses Item. null heißt, die Seite „Crafting“ kann ihn gerade nicht genau so auswählen.
    public static OrbChoice? Find(AffixItem item, CraftStep step)
    {
        if (item.Lock is not null || CraftingOrbs.IsExtraStep(step.Orb, step.Omen, step.Essence, step.Items)
            || Read(CraftingOrbs.For(item), step.Orb, step.Strength, step.Omen, step.Lord, step.Essence, out _, step.Items) is not { } names)
            return null;
        var choice = new OrbChoice(names.Orb, names.Strength, names.Omen, names.Lord);
        if (names.Orb.Effect == OrbEffect.Essence)
        {
            // Die Seite zeigt nur Essenzen, die gerade gehen
            var wanted = new[] { names.Essence }.Concat(names.Essence is null ? step.Items ?? [] : []).OfType<string>();
            return CraftingOrbs.EssencesFor(item).Where(essence => wanted.Any(name => Is(essence.Source, name)))
                .Select(essence => choice with { Essence = essence }).FirstOrDefault(option => AffixOdds.Calculate(item, option).Problem is null);
        }
        if (!names.Orb.NeedsMarked || Clean(step.MarkedMod) is not { } mod)
            return choice;
        return item.Affixes.FirstOrDefault(affix => CraftingOrbs.CanMark(names.Orb, affix) && OrbComparison.Matches(affix.Kind, affix.Name, mod)) is { } marked
            ? choice with { Marked = marked } : null;
    }

    // problem sagt, welche Angabe es nicht gibt. items: Namen, unter denen ein vergessenes Omen stehen kann.
    public static StepNames? Read(
        IReadOnlyList<CraftingOrb> orbs, string? orb, string? strength, string? omen, string? lord, string? essence, out string problem,
        IReadOnlyList<string>? items = null)
    {
        problem = "";
        if (Clean(orb) is not { } name)
        {
            problem = "Der Orb fehlt.";
            return null;
        }
        StepNames? best = null;
        var isKnown = false;
        foreach (var (option, named) in orbs.Select(option => (option, NamedStrength(option, name))))
        {
            var isEssence = option.Effect == OrbEffect.Essence && SpecialMod.IsEssenceSource(name) && !Is(name, option.Label);
            if (!Is(option.Label, name) && named is null && !isEssence)
                continue;
            isKnown = true;
            // Ein Lord-Omen steht manchmal im falschen Feld
            var (side, other) = (FindOmen(option.Omens, omen), FindOmen(option.Lords, omen));
            side ??= Clean(omen) is null ? items?.Select(item => FindOmen(option.Omens, item)).FirstOrDefault(found => found is not null) : null;
            var chosenLord = FindOmen(option.Lords, lord) ?? other
                ?? (Clean(lord) is null ? items?.Select(item => FindOmen(option.Lords, item)).FirstOrDefault(found => found is not null) : null);
            var power = Clean(strength) is { } wanted
                ? option.Strengths.FirstOrDefault(entry => Is(entry.Label, wanted) || Is(entry.Item, wanted)) ?? (IsPlain(option, wanted) ? option.Strengths.FirstOrDefault() : null)
                : named ?? option.Strengths.FirstOrDefault();
            // Bei Essenzen steht die Stärke schon im Namen
            if (Clean(strength) is not null && power is null && option.Strengths.Count > 0)
                problem = $"Stärke {strength} gibt es bei {option.Label} hier nicht. Möglich: {Join(option.Strengths.Select(entry => $"{entry.Label} ({entry.Item})"))}";
            else if (Clean(omen) is not null && side is null && other is null)
                problem = option.Omens.Count == 0 ? $"{option.Label} hat kein passendes Omen." : $"Omen {omen} gibt es bei {option.Label} nicht. Möglich: {Join(option.Omens.Select(entry => entry.Label))}";
            else if (Clean(lord) is not null && chosenLord is null)
                problem = $"Lord {lord} gibt es bei {option.Label} nicht.";
            else
                best ??= new StepNames(option, power, side, chosenLord, Clean(essence) ?? (isEssence ? name : null));
        }
        if (!isKnown)
            problem = $"Orb {orb} gibt es nicht. Möglich: {Join(orbs.Select(option => option.Label).Distinct())}";
        return best;
    }

    // "Greater Exalted Orb", "Greater Exalted" oder "Sanguine Iron"
    private static OrbStrength? NamedStrength(CraftingOrb orb, string name) => orb.Strengths.FirstOrDefault(strength =>
        Is(strength.Item, name) || strength.Label.Length > 0 && Is($"{strength.Label} {orb.Label}", name));

    // Orbs mit nur einer Stärke nennt Claude auch „Normal“
    private static bool IsPlain(CraftingOrb orb, string strength) => orb.Strengths.All(entry => entry.Label.Length == 0) && Is("Normal", strength);

    private static OrbOmen? FindOmen(IReadOnlyList<OrbOmen>? omens, string? name) => Clean(name) is not { } wanted ? null
        : omens?.FirstOrDefault(omen => Is(omen.Label, wanted) || Is(omen.Item, wanted) || Is(omen.Item[OmenPrefix.Length..], wanted));

    private static string? Clean(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    private static bool Is(string label, string name) => label.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Join(IEnumerable<string> names) => string.Join(", ", names);
}
