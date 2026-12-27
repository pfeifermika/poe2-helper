namespace Poe2Helper.Kurse;

internal sealed record UnitAmount(string Number, string UnitName, string? UnitImage);

// Einzelpreis unter 1 Chaos, ab 1 Chaos, ab 1 Divine
internal enum ValueTier { Low, Medium, High }

// Total nur bei Stapeln, Listings nur bei Uniques
internal sealed record ItemPrice(ValueTier Tier, UnitAmount Each, int Stack = 1, UnitAmount? Total = null, int? Listings = null);

// Wert einer ganzen Belohnung, Exalted zum Vergleichen, unsicher bei wenigen Verkäufen
internal sealed record Reward(ValueTier Tier, double Exalted, UnitAmount Worth, bool IsUncertain);

// Warum eine Belohnung keinen Preis hat
internal enum MissingPrice { Unread, Untraded, DependsOnLevel }

internal sealed record UniqueOption(string Name, string? Image, ItemPrice Price);

internal sealed class PriceCheck(RateService service)
{
    // Weniger verkaufte Stück in einer Stunde machen einen Preis unsicher
    private const int FewSales = 10;
    private const string LevelStart = " (Level ";

    public bool HasRates => service.Rates is not null;

    public ItemPrice? FindOnExchange(string name, int stack)
    {
        if (service.Rates is not { } rates || new ItemList(rates, service.Catalog).FindByName(name) is not { } item)
            return null;

        return new ItemPrice(TierOf(rates.UnitFor(item.Price.Exalted)), Worth(1), stack, stack > 1 ? Worth(stack) : null);

        UnitAmount Worth(int amount)
        {
            var unit = rates.UnitFor(item.Id, item.Price.Exalted * amount);
            return Amount(amount * rates.Rate(item.Id, unit), unit);
        }
    }

    // Der Name kommt aus der Texterkennung und kann kleine Fehler haben
    public Reward? FindReward(string name, int count)
    {
        if (service.Rates is not { } rates || count < 1)
            return null;

        var list = new ItemList(rates, service.Catalog);
        var isKnownName = service.Catalog.Names.Values.Contains(name, StringComparer.OrdinalIgnoreCase);
        if ((isKnownName ? list.FindByName(name) : list.FindSimilar(name)) is not { } item)
            return null;

        var exalted = item.Price.Exalted * count;
        var unit = rates.UnitFor(exalted);
        return new Reward(TierOf(unit), exalted, Amount(exalted / rates.Prices[unit].Exalted, unit),
            item.Price.Traded / item.Price.Exalted < FewSales);
    }

    // Für Namen, zu denen FindReward nichts findet
    public MissingPrice WhyMissing(string name)
    {
        if (service.Rates is not { } rates)
            return MissingPrice.Unread;

        var hasLevel = name.Contains(LevelStart, StringComparison.OrdinalIgnoreCase);
        var closest = service.Catalog.Names.Values
            .Select(known => (Name: known, Distance: ItemList.DistanceTo(name, hasLevel ? known : known.Split(LevelStart)[0])))
            .Where(match => match.Distance is not null)
            .GroupBy(match => match.Distance, match => match.Name)
            .MinBy(group => group.Key);
        if (closest is null)
            return MissingPrice.Unread;
        if (!hasLevel && closest.Any(known => known.Contains(LevelStart)))
            return MissingPrice.DependsOnLevel;

        // Mit Preis passen hier mehrere Namen gleich gut
        var list = new ItemList(rates, service.Catalog);
        return closest.Any(known => list.FindByName(known) is not null) ? MissingPrice.Unread : MissingPrice.Untraded;
    }

    // Preis je Liste zusammen, null wenn davon einer fehlt
    public IReadOnlyList<UnitAmount?> FindTotals(IEnumerable<IReadOnlyList<string>> lists)
    {
        if (service.Rates is not { } rates)
            return lists.Select(_ => (UnitAmount?)null).ToList();

        var all = new ItemList(rates, service.Catalog);
        return lists.Select(Total).ToList();

        UnitAmount? Total(IReadOnlyList<string> names)
        {
            var items = names.Select(all.FindByName).OfType<ExchangeItem>().ToList();
            if (items.Count < names.Count)
                return null;
            var exalted = items.Sum(item => item.Price.Exalted);
            var unit = rates.UnitFor(exalted);
            return Amount(exalted / rates.Prices[unit].Exalted, unit);
        }
    }

    // Zum Vergleichen und Zusammenzählen über Einheiten hinweg
    public double? FindExalted(string name) =>
        service.Rates is { } rates && new ItemList(rates, service.Catalog).FindByName(name) is { } item ? item.Price.Exalted : null;

    // Namen ohne Preis fehlen
    public IReadOnlyDictionary<string, double> FindAllExalted(IEnumerable<string> names)
    {
        if (service.Rates is not { } rates)
            return new Dictionary<string, double>();
        var all = new ItemList(rates, service.Catalog);
        return names.Select(name => (Name: name, Item: all.FindByName(name))).Where(entry => entry.Item is not null)
            .ToDictionary(entry => entry.Name, entry => entry.Item!.Price.Exalted);
    }

    public string? FindImage(string name) => service.Catalog.FindImage(name);

    public string? FindPicture(string baseType) => service.Catalog.FindPicture(baseType);

    private static ValueTier TierOf(string unit) => unit switch
    {
        Orbs.Divine => ValueTier.High,
        Orbs.Chaos => ValueTier.Medium,
        _ => ValueTier.Low,
    };

    public ItemPrice? FindUnique(string name, string baseType) =>
        service.Uniques?.Prices.FirstOrDefault(u => u.Name == name && u.BaseType == baseType) is { } unique
            ? Describe(unique)
            : null;

    // Unidentifiziert steht nur der Basistyp im Text, mehrere Uniques können passen
    public IReadOnlyList<UniqueOption> FindUnidentified(string baseType) =>
        service.Uniques?.Prices
            .Where(u => u.BaseType == baseType)
            .OrderByDescending(u => u.Divine)
            .Select(u => new UniqueOption(u.Name, u.Image, Describe(u)))
            .ToList() ?? [];

    private ItemPrice Describe(UniquePrice unique)
    {
        if (unique.Divine >= 1 || service.Rates is not { } rates)
            return Create(unique.Divine >= 1 ? ValueTier.High : ValueTier.Low, unique.Divine, Orbs.Divine);

        var chaos = unique.Divine * rates.Rate(Orbs.Divine, Orbs.Chaos);
        return chaos >= 1
            ? Create(ValueTier.Medium, chaos, Orbs.Chaos)
            : Create(ValueTier.Low, unique.Divine * rates.Rate(Orbs.Divine, Orbs.Exalted), Orbs.Exalted);

        ItemPrice Create(ValueTier tier, double value, string unit) =>
            new(tier, Amount(value, unit), Listings: unique.Listings);
    }

    private UnitAmount Amount(double value, string unit)
    {
        var name = service.Catalog.Names.GetValueOrDefault(unit, "");
        return new UnitAmount(NumberText.Rate(value), name, service.Catalog.FindImage(name));
    }
}
