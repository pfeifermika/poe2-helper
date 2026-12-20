using Poe2Helper.Kurse;

namespace Poe2Helper.ItemCheck;

internal sealed class ItemChecker : IDisposable
{
    private readonly ResultPopup _popup = new();
    private readonly ClipboardWatcher _clipboard = new();
    private readonly PriceCheck _prices;

    public OnOffSetting OnOff { get; }

    public ItemChecker(PriceCheck prices, AppSettings settings)
    {
        _prices = prices;
        OnOff = new OnOffSetting(settings.IsItemCheckOn, isOn => settings.Change(() => settings.IsItemCheckOn = isOn));
        OnOff.Changed += () => _clipboard.SetActive(OnOff.IsOn);
        _clipboard.SetActive(OnOff.IsOn);
        _clipboard.TextCopied += Check;
    }

    private void Check(string text)
    {
        if (GameWindow.FindActive() is null || Item.Parse(text) is not { } item)
            return;

        if (item.Rarity == "Unique" && item.Identified)
            ShowPrice(_prices.FindUnique(item.Name, item.BaseType));
        else if (item.Rarity == "Unique")
            ShowOptions(_prices.FindUnidentified(item.BaseType));
        else if (_prices.FindOnExchange(item.Name, item.Stack) is { } price)
            ShowPrice(price);
        else if (item.Rarity is "Currency" or "Gem")
            ShowPrice(null);
    }

    private void ShowPrice(ItemPrice? price)
    {
        if (price is null)
            _popup.ShowNote("Kein Preis");
        else
            _popup.ShowPrice(price);
    }

    private void ShowOptions(IReadOnlyList<UniqueOption> options)
    {
        if (options.Count == 0)
            _popup.ShowNote("Kein Preis");
        else
            _popup.ShowOptions(options);
    }

    public void Dispose()
    {
        _clipboard.Dispose();
        _popup.Dispose();
    }
}
