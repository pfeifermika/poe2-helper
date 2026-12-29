namespace Poe2Helper.Assistant;

// Runen nennen ihre Plätze teils genau ("Boots"), teils als Gruppe ("Armour", "Wand or Staff")
internal static class AugmentSlots
{
    private static readonly string[] Armour = ["Body Armour", "Helmet", "Gloves", "Boots", "Focus", "Shield", "Buckler", "Targe"];
    private static readonly string[] Caster = ["Wand", "Staff", "Sceptre"];
    private static readonly string[] Others = ["Ring", "Amulet", "Belt", "Quiver", "Jewel"];
    private static readonly string[] Shields = ["Shield", "Buckler", "Targe"];

    public static bool Fits(string slot, string itemClass)
    {
        var wanted = Normalize(itemClass);
        if (slot.Equals(itemClass.Trim(), StringComparison.OrdinalIgnoreCase) || slot == "All Equipment")
            return true;
        var isArmour = Armour.Contains(wanted);
        var isWeapon = !isArmour && !Others.Contains(wanted);
        var isCaster = Caster.Contains(wanted);
        return slot switch
        {
            "Armour" => isArmour,
            "Weapon" => isWeapon,
            "Martial Weapon" => isWeapon && !isCaster,
            "Caster Weapon" => isCaster,
            "Shields" => Shields.Contains(wanted),
            "Parrying Shields" => wanted is "Buckler" or "Targe",
            "Other Shields" => wanted == "Shield",
            "Martial Weapon, Wand or Staff" => isWeapon && wanted != "Sceptre",
            _ => slot.Split([", ", " or "], StringSplitOptions.None).Any(name => Normalize(name) == wanted
                || name == "Sword" && wanted is "One Hand Sword" or "Two Hand Sword"),
        };
    }

    // Klassen heißen in den Daten anders als bei den Runen: "Warstaff" ist ein Quarterstaff, "CrestShield" ein Schild
    private static string Normalize(string name) => name.Trim().ToLowerInvariant() switch
    {
        "foci" or "focus" => "Focus",
        "staves" or "staff" => "Staff",
        "quarterstaves" or "quarterstaff" or "warstaff" => "Quarterstaff",
        "gloves" => "Gloves",
        "boots" => "Boots",
        "crestshield" or "crest shield" or "towershield" or "tower shield" or "shield" or "shields" => "Shield",
        "traptool" or "trap" or "traps" => "Trap",
        var other => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(other.TrimEnd('s')),
    };
}
