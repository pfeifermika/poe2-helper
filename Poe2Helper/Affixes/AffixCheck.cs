using Poe2Helper.Assistant;
using Poe2Helper.Kurse;

namespace Poe2Helper.Affixes;

// Zeigt nach Strg+C auf einem Rare oder Magic, welche Affixe mit welchem Orb noch kommen können.
internal sealed class AffixCheck : IDisposable
{
    private readonly OnlineCatalog<AffixCatalog> _pools = new("Affixes/pools.json", "affix-pools.json");
    private readonly AffixWindow _window;
    private readonly ChatWindow _chat;
    private readonly Func<string, bool> _isForWell;
    private bool _isInGame;
    private bool _isOpen;
    private bool _isChatOpen;
    private AffixItem? _item;

    public OnOffSetting OnOff { get; }

    public AffixCheck(PriceCheck prices, AppSettings settings, CheckKey key, Func<string, bool> isForWell)
    {
        _isForWell = isForWell;
        _window = new AffixWindow(prices, settings);
        _window.CloseRequested += () => SetOpen(false);
        _chat = new ChatWindow(prices, settings);
        _chat.CloseRequested += () => SetChatOpen(false);
        _chat.StepChosen += _window.ShowStep;
        _window.AskRequested += () => SetChatOpen(true);
        OnOff = new OnOffSetting(settings.IsAffixesOn, isOn => settings.Change(() => settings.IsAffixesOn = isOn));
        OnOff.Changed += () =>
        {
            if (!OnOff.IsOn)
                SetOpen(false);
        };
        key.Use(OnOff);
        key.Copied += Check;
        _pools.Start();
    }

    public bool IsWindow(IntPtr window) => _window.IsHandle(window);

    public bool IsChat(IntPtr window) => _chat.IsHandle(window);

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        Update();
    }

    private void Check(string? text)
    {
        if (!OnOff.IsOn || text is null || GameWindow.FindActive() is null || _isForWell(text) || AffixItem.Parse(text, _pools.Catalog) is not { } item)
            return;
        LastItem.Save(text);
        if (_item is { } old && (old.Base != item.Base || old.Name != item.Name && !old.IsMagic))
            _chat.Reset();
        else if (_item is { } same && !same.Affixes.Select(affix => affix.Identity).SequenceEqual(item.Affixes.Select(affix => affix.Identity)))
            _chat.ItemUpdated();
        _item = item;
        _window.ShowItem(item);
        SetOpen(true);
    }

    private void SetOpen(bool isOpen)
    {
        if (_isOpen == isOpen)
            return;
        _isOpen = isOpen;
        if (!isOpen)
            SetChatOpen(false);
        Update();
    }

    private void SetChatOpen(bool isOpen)
    {
        _isChatOpen = isOpen;
        if (isOpen && GameWindow.FindActive() is { } game)
            _chat.Open(game);
        else if (!isOpen)
        {
            _chat.Hide();
            _chat.StopClaude();
        }
    }

    private void Update()
    {
        if (_isOpen && _isInGame && GameWindow.FindActive() is { } game)
        {
            _window.ShowOver(game);
            if (_isChatOpen)
                _chat.ShowOver(game);
        }
        else
        {
            if (_window.IsVisible)
                _window.Hide();
            if (_chat.IsVisible)
                _chat.Hide();
        }
    }

    public void Dispose()
    {
        _pools.Dispose();
        _chat.StopClaude();
    }
}
