using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Poe2Helper.Assistant;

// Grundwerte einer Basis. AttackTime in Millisekunden, Crit in Hundertstel Prozent.
internal sealed record BaseValues(int Min = 0, int Max = 0, int AttackTime = 0, int Crit = 0, int Armour = 0, int Evasion = 0, int EnergyShield = 0, int Ward = 0)
{
    [JsonIgnore]
    public bool IsWeapon => AttackTime > 0;

    [JsonIgnore]
    public bool IsArmour => Armour + Evasion + EnergyShield + Ward > 0;
}

// Schaden oder Defences eines Items, so gerundet wie im Spiel. Nur was auf dem Item selbst steht, ohne Charakter und Crits.
internal sealed partial class ItemValues
{
    public const string Dps = "dps";

    private static readonly string[] Elements = ["Fire", "Cold", "Lightning"];
    private static readonly string[] DamageTypes = ["Physical", .. Elements, "Chaos"];
    private static readonly string[] Defences = ["Armour", "Evasion", "EnergyShield", "Ward"];

    private readonly Dictionary<string, (double Min, double Max)> _damage = [];
    private readonly Dictionary<string, double> _defences = [];
    private double _attacks;
    private double _crit;

    // Zusammengezählte Zeilen, die nur auf dieses Item wirken
    private sealed class Local
    {
        public double Physical;
        public double Speed;
        public double Crit;
        public double CritFlat;
        public Dictionary<string, (double Min, double Max)> Added { get; } = [];
        public double[] Increased { get; } = new double[4];
        public double[] Flat { get; } = new double[4];
    }

    public static bool Fits(string? text) => text is not null && ValuePattern().IsMatch(text);

    // Werte wie im kopierten Text
    public static ItemValues Read(IEnumerable<string> properties)
    {
        var values = new ItemValues();
        foreach (var line in properties)
        {
            if (DamagePattern().Match(line) is { Success: true } damage)
            {
                foreach (Match part in PartPattern().Matches(damage.Groups["parts"].Value))
                {
                    var type = damage.Groups["type"].Value == "Elemental" ? part.Groups["type"].Value : damage.Groups["type"].Value;
                    values._damage[char.ToUpperInvariant(type[0]) + type[1..]] = (Whole(part.Groups["min"].Value), Whole(part.Groups["max"].Value));
                }
            }
            else if (DefencePattern().Match(line) is { Success: true } defence)
            {
                values._defences[defence.Groups["name"].Value switch
                {
                    "Evasion Rating" => "Evasion",
                    "Energy Shield" => "EnergyShield",
                    "Runic Ward" => "Ward",
                    var name => name,
                }] = Whole(defence.Groups["value"].Value);
            }
            else if (SpeedPattern().Match(line) is { Success: true } speed)
            {
                values._attacks = Number(speed.Groups["value"].Value);
            }
            else if (CritPattern().Match(line) is { Success: true } crit)
            {
                values._crit = Number(crit.Groups["value"].Value);
            }
        }
        return values;
    }

    public static int QualityOf(IEnumerable<string> properties) =>
        properties.Select(line => QualityPattern().Match(line)).FirstOrDefault(match => match.Success) is { } quality ? int.Parse(quality.Groups["value"].Value) : 0;

    // Bei Mods mit einem Bereich zählt der kleinste oder der größte Wert
    public static ItemValues Calculate(BaseValues known, IReadOnlyDictionary<string, (double Min, double Max)> extra, IEnumerable<string> lines, int quality, bool isHigh)
    {
        var local = Sum(lines, known.IsWeapon, isHigh);
        var values = new ItemValues();
        var more = 1 + quality / 100.0;
        if (known.IsWeapon)
        {
            foreach (var type in DamageTypes)
            {
                var (min, max) = local.Added.GetValueOrDefault(type);
                var (extraMin, extraMax) = extra.GetValueOrDefault(type);
                var isPhysical = type == "Physical";
                var factor = isPhysical ? (1 + local.Physical / 100) * more : 1;
                var total = (Min: Round((min + extraMin + (isPhysical ? known.Min : 0)) * factor), Max: Round((max + extraMax + (isPhysical ? known.Max : 0)) * factor));
                if (total.Max > 0)
                    values._damage[type] = total;
            }
            // Ganze Millisekunden je Angriff, sonst käme eine Siege Crossbow auf 2,06 statt der 2,07 im Spiel
            var time = Math.Floor(known.AttackTime / (1 + local.Speed / 100) + 1e-6);
            values._attacks = Round(1000 / time, 2);
            values._crit = Round((known.Crit / 100.0 + local.CritFlat) * (1 + local.Crit / 100), 2);
        }
        for (var i = 0; i < Defences.Length && !known.IsWeapon; i++)
        {
            var flat = DefenceOf(known, i);
            if (flat + local.Flat[i] > 0)
                values._defences[Defences[i]] = Round((flat + local.Flat[i]) * (1 + local.Increased[i] / 100) * more);
        }
        return values;
    }

    // Grundwerte, mit denen genau die Werte aus dem Text herauskommen. Hat ein Patch die Basis geändert, kommen sie aus dem Text. null heißt, es geht nicht auf.
    public static (BaseValues Base, Dictionary<string, (double Min, double Max)> Extra)? Solve(ItemValues shown, BaseValues? known, IReadOnlyList<string> lines, int quality)
    {
        var isWeapon = shown._attacks > 0;
        var local = Sum(lines, isWeapon, false);
        var more = 1 + quality / 100.0;
        // Fire, Cold oder Lightning, das die Basis selbst mitbringt
        var extra = shown._damage.Where(damage => damage.Key != "Physical" && isWeapon)
            .Select(damage => (damage.Key, Min: damage.Value.Min - local.Added.GetValueOrDefault(damage.Key).Min, Max: damage.Value.Max - local.Added.GetValueOrDefault(damage.Key).Max))
            .Where(damage => damage.Min != 0 || damage.Max != 0).ToDictionary(damage => damage.Key, damage => (damage.Min, damage.Max));
        if (known is not null && IsSame(Calculate(known, extra, lines, quality, false), shown))
            return (known, extra);

        BaseValues solved;
        if (isWeapon)
        {
            var physical = shown._damage.GetValueOrDefault("Physical");
            var factor = (1 + local.Physical / 100) * more;
            var added = local.Added.GetValueOrDefault("Physical");
            solved = new BaseValues(
                (int)Round(physical.Min / factor - added.Min), (int)Round(physical.Max / factor - added.Max),
                FindTime(shown._attacks, local.Speed, known?.AttackTime), (int)Round((shown._crit / (1 + local.Crit / 100) - local.CritFlat) * 100));
        }
        else
        {
            int Flat(int i) => (int)Round(shown._defences.GetValueOrDefault(Defences[i]) / (1 + local.Increased[i] / 100) / more - local.Flat[i]);
            solved = new BaseValues(Armour: Flat(0), Evasion: Flat(1), EnergyShield: Flat(2), Ward: Flat(3));
        }
        return IsSame(Calculate(solved, extra, lines, quality, false), shown) ? (solved, extra) : null;
    }

    // Zeilen, die an Schaden oder Defences dieses Items nichts ändern
    public static IEnumerable<string> Ignored(IEnumerable<string> lines, bool isWeapon) => lines.Where(line => !Apply(new Local(), line, isWeapon, false));

    public Dictionary<string, double> ToTable()
    {
        double Of(IEnumerable<string> types) => types.Sum(type => _damage.TryGetValue(type, out var damage) ? (damage.Min + damage.Max) / 2 * _attacks : 0);
        var table = new Dictionary<string, double>();
        if (_attacks > 0)
        {
            table[Dps] = Round(Of(DamageTypes), 1);
            foreach (var (name, types) in new[] { ("physicalDps", new[] { "Physical" }), ("elementalDps", Elements), ("chaosDps", new[] { "Chaos" }) })
            {
                if (Of(types) is > 0 and var part)
                    table[name] = Round(part, 1);
            }
            table["attacksPerSecond"] = _attacks;
            table["critChance"] = _crit;
        }
        foreach (var name in Defences.Where(_defences.ContainsKey))
            table[char.ToLowerInvariant(name[0]) + name[1..]] = _defences[name];
        return table;
    }

    private static int DefenceOf(BaseValues known, int index) => index switch
    {
        0 => known.Armour,
        1 => known.Evasion,
        2 => known.EnergyShield,
        _ => known.Ward,
    };

    private static bool IsSame(ItemValues one, ItemValues other) => one.ToTable().Count == other.ToTable().Count
        && one._damage.Count == other._damage.Count && one._damage.All(damage => other._damage.TryGetValue(damage.Key, out var value) && value == damage.Value)
        && one._defences.Count == other._defences.Count && one._defences.All(defence => other._defences.TryGetValue(defence.Key, out var value) && value == defence.Value)
        && Math.Abs(one._attacks - other._attacks) < 0.001 && Math.Abs(one._crit - other._crit) < 0.001;

    // Aus zwei Nachkommastellen lassen sich die Millisekunden nur auf rund 0,5 % genau bestimmen
    private static int FindTime(double attacks, double speed, int? known)
    {
        bool Matches(int time) => Math.Abs(Round(1000 / Math.Floor(time / (1 + speed / 100) + 1e-6), 2) - attacks) < 0.001;
        if (known is { } time && Matches(time))
            return time;
        var middle = (int)Math.Round(1000 / attacks * (1 + speed / 100));
        return Enumerable.Range(0, 40).SelectMany(step => new[] { middle + step, middle - step }).FirstOrDefault(option => option > 0 && Matches(option), middle);
    }

    private static Local Sum(IEnumerable<string> lines, bool isWeapon, bool isHigh)
    {
        var local = new Local();
        foreach (var line in lines)
            Apply(local, line, isWeapon, isHigh);
        return local;
    }

    // Genau diese Zeilen sind in den Spieldaten lokal (Stats mit "local_"), auf Waffen andere als auf Rüstung
    private static bool Apply(Local local, string line, bool isWeapon, bool isHigh)
    {
        double Value(Match match, string name) => Number(match.Groups[$"{name}High"] is { Success: true } high && match.Groups[name] is { Success: false }
            ? isHigh ? high.Value : match.Groups[$"{name}Low"].Value : match.Groups[name].Value);

        if (IncreasedPattern().Match(line) is { Success: true } increased)
        {
            var value = Value(increased, "value") * (increased.Groups["way"].Value == "reduced" ? -1 : 1);
            var what = increased.Groups["what"].Value;
            if (isWeapon)
            {
                switch (what)
                {
                    case "Physical Damage":
                        local.Physical += value;
                        return true;
                    case "Attack Speed":
                        local.Speed += value;
                        return true;
                    case "Critical Hit Chance":
                        local.Crit += value;
                        return true;
                }
                return false;
            }
            var names = what.Split([", ", " and "], StringSplitOptions.None).Select(DefenceIndex).ToList();
            if (names.Contains(-1))
                return false;
            foreach (var index in names)
                local.Increased[index] += value;
            return true;
        }
        if (isWeapon && AddedPattern().Match(line) is { Success: true } added)
        {
            var type = char.ToUpperInvariant(added.Groups["type"].Value[0]) + added.Groups["type"].Value[1..].ToLowerInvariant();
            var (min, max) = local.Added.GetValueOrDefault(type);
            local.Added[type] = (min + Value(added, "min"), max + Value(added, "max"));
            return true;
        }
        if (isWeapon && FlatCritPattern().Match(line) is { Success: true } crit)
        {
            local.CritFlat += Value(crit, "value");
            return true;
        }
        if (!isWeapon && FlatPattern().Match(line) is { Success: true } flat && DefenceIndex(flat.Groups["what"].Value) is >= 0 and var place)
        {
            local.Flat[place] += Value(flat, "value");
            return true;
        }
        return false;
    }

    private static int DefenceIndex(string name) => name switch
    {
        "Armour" => 0,
        "Evasion" or "Evasion Rating" => 1,
        "Energy Shield" or "maximum Energy Shield" => 2,
        "Runic Ward" or "maximum Runic Ward" => 3,
        _ => -1,
    };

    // Kleine Fehler der Kommazahlen dürfen eine 0,5 nicht nach unten ziehen
    private static double Round(double value, int digits = 0) => Math.Round(value + 1e-9, digits, MidpointRounding.AwayFromZero);

    private static double Whole(string text) => double.Parse(string.Concat(text.Where(char.IsAsciiDigit)), CultureInfo.InvariantCulture);

    private static double Number(string text) => double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(Attacks per Second|Armour|Evasion Rating|Energy Shield|Runic Ward): ", RegexOptions.Multiline)]
    private static partial Regex ValuePattern();

    [GeneratedRegex("^(?<type>Physical|Elemental|Fire|Cold|Lightning|Chaos) Damage: (?<parts>.+)$")]
    private static partial Regex DamagePattern();

    [GeneratedRegex(@"(?<min>\d[\d.,]*)[-–](?<max>\d[\d.,]*)(?: \((?<type>fire|cold|lightning)\))?")]
    private static partial Regex PartPattern();

    [GeneratedRegex(@"^(?<name>Armour|Evasion Rating|Energy Shield|Runic Ward): (?<value>\d[\d.,]*)")]
    private static partial Regex DefencePattern();

    [GeneratedRegex(@"^Attacks per Second: (?<value>[\d.,]+)")]
    private static partial Regex SpeedPattern();

    [GeneratedRegex(@"^Critical Hit Chance: (?<value>[\d.,]+)%")]
    private static partial Regex CritPattern();

    [GeneratedRegex(@"^Quality: \+(?<value>\d+)%")]
    private static partial Regex QualityPattern();

    // Im Item "92(87-100)%", in den Daten "(87-100)%"
    [GeneratedRegex(@"^(?<value>[\d.]+)?(?:\((?<valueLow>[\d.]+)-(?<valueHigh>[\d.]+)\))?% (?<way>increased|reduced) (?<what>.+)$")]
    private static partial Regex IncreasedPattern();

    [GeneratedRegex(@"^Adds (?<min>[\d.]+)?(?:\((?<minLow>[\d.]+)-(?<minHigh>[\d.]+)\))? to (?<max>[\d.]+)?(?:\((?<maxLow>[\d.]+)-(?<maxHigh>[\d.]+)\))? (?<type>Physical|Fire|Cold|Lightning|Chaos) Damage$", RegexOptions.IgnoreCase)]
    private static partial Regex AddedPattern();

    [GeneratedRegex(@"^\+(?<value>[\d.]+)?(?:\((?<valueLow>[\d.]+)-(?<valueHigh>[\d.]+)\))?% to Critical Hit Chance$")]
    private static partial Regex FlatCritPattern();

    [GeneratedRegex(@"^\+(?<value>[\d.]+)?(?:\((?<valueLow>[\d.]+)-(?<valueHigh>[\d.]+)\))? to (?<what>.+)$")]
    private static partial Regex FlatPattern();
}
