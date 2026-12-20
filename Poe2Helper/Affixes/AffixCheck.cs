using Poe2Helper.Kurse;

namespace Poe2Helper.Affixes;

// Zeigt nach Strg+C auf einem Rare oder Magic, welche Affixe mit welchem Orb noch kommen können.
internal sealed class AffixCheck : IDisposable
{
    private readonly ClipboardWatcher _clipboard = new();
    private readonly OnlineCatalog<AffixCatalog> _pools = new("Affixes/pools.json", "affix-pools.json");
    private readonly AffixWindow _window;
    private readonly Func<string, bool> _isForWell;
    private bool _isInGame;
    private bool _isOpen;

    public OnOffSetting OnOff { get; }

    public AffixCheck(PriceCheck prices, AppSettings settings, Func<string, bool> isForWell)
    {
        _isForWell = isForWell;
        _window = new AffixWindow(prices, settings);
        _window.CloseRequested += () => SetOpen(false);
        OnOff = new OnOffSetting(settings.IsAffixesOn, isOn => settings.Change(() => settings.IsAffixesOn = isOn));
        OnOff.Changed += () =>
        {
            _clipboard.SetActive(OnOff.IsOn);
            if (!OnOff.IsOn)
                SetOpen(false);
        };
        _clipboard.SetActive(OnOff.IsOn);
        _clipboard.TextCopied += Check;
        _pools.Start();
    }

    public bool IsWindow(IntPtr window) => _window.IsHandle(window);

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        Update();
    }

    private void Check(string text)
    {
        if (GameWindow.FindActive() is null || _isForWell(text) || AffixItem.Parse(text, _pools.Catalog) is not { } item)
            return;
        _window.ShowItem(item);
        SetOpen(true);
    }

    private void SetOpen(bool isOpen)
    {
        if (_isOpen == isOpen)
            return;
        _isOpen = isOpen;
        Update();
    }

    private void Update()
    {
        if (_isOpen && _isInGame && GameWindow.FindActive() is { } game)
            _window.ShowOver(game);
        else if (_window.IsVisible)
            _window.Hide();
    }

    public void Dispose()
    {
        _clipboard.Dispose();
        _pools.Dispose();
    }
}
