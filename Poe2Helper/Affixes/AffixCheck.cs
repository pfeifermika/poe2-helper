using Poe2Helper.Assistant;
using Poe2Helper.Kurse;

namespace Poe2Helper.Affixes;

// Zeigt nach Strg+C auf einem normalen Item, Magic oder Rare, welche Affixe mit welchem Orb noch kommen können.
internal sealed class AffixCheck : IDisposable
{
    private readonly OnlineCatalog<AffixCatalog> _pools = new("Affixes/pools.json", "affix-pools.json");
    private readonly AffixWindow _window;
    private readonly ChatWindow _chat;
    private readonly Func<string, bool> _isForWell;
    private bool _isInGame;
    private bool _isOpen;
    private bool _isChatOpen;
    private LastItem? _last;
    private readonly ItemMemory _memory = new();
    private ItemNotes? _notes;
    private System.Drawing.Rectangle? _game;

    public event Action? SettingsRequested;

    public OnOffSetting OnOff { get; }

    public AffixCheck(PriceCheck prices, AppSettings settings, CheckKey key, Func<string, bool> isForWell)
    {
        _isForWell = isForWell;
        _window = new AffixWindow(prices, settings);
        _window.CloseRequested += () => SetOpen(false);
        _chat = new ChatWindow(prices, settings, _memory.Save);
        _chat.CloseRequested += () => SetChatOpen(false);
        _chat.StepChosen += _window.ShowStep;
        _window.SettingsRequested += () => SettingsRequested?.Invoke();
        _chat.TalkChanged += () => _window.ShowTalk(_chat.State, _chat.AnsweredItem is not null);
        _window.AskRequested += () => SetChatOpen(true);
        _window.AnswerRequested += OpenAnswer;
        _window.WishesChanged += SaveItem;
        OnOff = new OnOffSetting(settings.IsAffixesOn, isOn => settings.Change(() => settings.IsAffixesOn = isOn));
        OnOff.Changed += () =>
        {
            if (OnOff.IsOn)
                return;
            SetOpen(false);
            _chat.StopAll();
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
        // Ein gecraftetes Item hat unter seinem neuen Namen noch keine Notizen
        var known = _memory.Find(item.TalkKey);
        var isSame = _window.ShowItem(item, known?.Unwanted ?? [], known is not null && known != _notes);
        if (isSame && _notes is not null)
            _notes.Key = item.TalkKey;
        else
            _notes = _memory.Use(item.TalkKey);
        ShowNotes(new LastItem(text, DateTimeOffset.UtcNow));
    }

    // Holt das Item zurück, zu dem Claude im Hintergrund fertig geworden ist
    private void OpenAnswer()
    {
        if (_chat.AnsweredItem is not { Item: { } last } notes || AffixItem.Parse(last.Text, _pools.Catalog) is not { } item)
            return;
        _window.ShowItem(item, notes.Unwanted, true);
        _notes = _memory.Use(notes);
        ShowNotes(last);
        SetChatOpen(true);
    }

    private void ShowNotes(LastItem last)
    {
        _last = last;
        SaveItem();
        _chat.SwitchItem(_notes!);
        SetOpen(true);
    }

    private void SaveItem()
    {
        _last = _last! with { Unwanted = _window.Unwanted };
        _last.Save();
        _notes!.Unwanted = _window.Unwanted;
        _notes.Item = _last;
        _memory.Save();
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
        // Nach dem Tippen in der Suche ist das Spiel nicht vorne
        if (isOpen && (GameWindow.FindActive() ?? _game) is { } game)
            _chat.Open(game);
        else if (!isOpen)
            _chat.CloseTalk();
    }

    private void Update()
    {
        if (_isOpen && _isInGame && GameWindow.FindActive() is { } game)
        {
            _game = game;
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
        _chat.StopAll();
    }
}
