using System.Windows;
using System.Windows.Media;

namespace Poe2Helper.Kurse;

internal sealed record FavoriteView(Favorite Favorite, string Name, AmountView From, AmountView To);

// Ohne Bild steht der Name da
internal sealed record AmountView(string Number, string Name, ImageSource? Icon, bool HasPlus = false)
{
    public Visibility PlusVisibility => HasPlus ? Visibility.Visible : Visibility.Collapsed;
    public string Unit => Icon is null ? $"  {Name}" : "";
    public Visibility NameVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;
}

// Mit Gegenwert ist es ein Tauschverhältnis, sonst nur ein Betrag
internal sealed record OtherValueView(AmountView Value, AmountView? Counter = null)
{
    public Visibility CounterVisibility => Counter is null ? Visibility.Collapsed : Visibility.Visible;
}

internal sealed record HeadingRow(string Title);

internal sealed class PriceRow(ExchangeItem item, string name, string detail, string price, ExchangeItem unit, IconStore icons)
{
    public ExchangeItem Item { get; } = item;
    public string Name { get; } = name;
    public string Detail { get; } = detail;
    public string Price { get; } = price;
    public string UnitName => unit.Name;
    public string Unit => UnitIcon is null ? $"  {unit.Name}" : "";
    public ImageSource? Icon => icons.Get(Item.Image);
    public ImageSource? UnitIcon => icons.Get(unit.Image);
}
