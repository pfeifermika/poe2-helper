using Poe2Helper.Assistant;
using Poe2Helper.Kurse;

namespace Poe2Helper.Affixes;

// Lädt nach Strg+C normale Items, Magics und Rares in Tabs und zeigt, welche Affixe mit welchem Orb noch kommen können.
internal sealed class AffixCheck : IDisposable
{
    private const int MostTabs = 5;

    private readonly OnlineCatalog<AffixCatalog> _pools = new("Affixes/pools.json", "affix-pools.json");
    private readonly AffixWindow _window;
    private readonly ChatWindow _chat;
    private readonly AskOverlay _progress;
    private readonly PriceCheck _prices;
    private readonly Func<string, bool> _isForWell;
    private readonly OnOffSetting _onOff;
    private readonly ItemMemory _memory = new();
    private readonly List<ItemTab> _tabs = [];
    private ItemTab? _tab;
    private bool _isInGame;
    private bool _isOpen;
    private bool _isChatOpen;
    private System.Drawing.Rectangle? _game;

    public event Action? SettingsRequested;

    public HotkeySetting Hotkey { get; }

    public AffixCheck(PriceCheck prices, AppSettings settings, CheckKey key, Func<string, bool> isForWell)
    {
        _isForWell = isForWell;
        _prices = prices;
        _window = new AffixWindow(prices, settings, key);
        _window.CloseRequested += () => SetOpen(false);
        _window.TabChosen += tab => Choose(tab);
        _window.TabClosed += CloseTab;
        _chat = new ChatWindow(prices, settings, _memory.Save);
        _progress = new AskOverlay(_chat.IsShowing);
        _chat.AskStarted += ShowProgress;
        _chat.CloseRequested += () => SetChatOpen(false);
        _chat.StepChosen += _window.ShowStep;
        _window.SettingsRequested += () => SettingsRequested?.Invoke();
        _chat.TalkChanged += ShowTalks;
        _window.AskRequested += () => SetChatOpen(true);
        _window.AnswerRequested += () =>
        {
            if (FindAnswer() is { } notes)
                OpenAnswer(notes);
        };
        _window.WishesChanged += SaveItem;
        _onOff = new OnOffSetting(settings.IsAffixesOn, isOn => settings.Change(() => settings.IsAffixesOn = isOn));
        _onOff.Changed += () =>
        {
            if (_onOff.IsOn)
                return;
            SetOpen(false);
            _chat.StopAll();
        };
        Hotkey = new HotkeySetting("Affixe", settings.AffixHotkey, combo => settings.Change(() => settings.AffixHotkey = combo), _onOff);
        Hotkey.Pressed += Toggle;
        key.Use(_onOff);
        key.Copied += Check;
        RestoreTabs();
        _pools.Start();
    }

    public void Prepare()
    {
        if (!_onOff.IsOn)
            return;
        ShowTabs();
        WindowPosition.Prepare(_window);
    }

    public bool IsWindow(IntPtr window) => _window.IsHandle(window);

    public bool IsChat(IntPtr window) => _chat.IsHandle(window);

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        Hotkey.SetActive(isInGame);
        Update();
    }

    private void Toggle()
    {
        if (_progress.Finished is { } notes)
        {
            OpenAnswer(notes);
            return;
        }
        // Beim Tippen im Gespräch aus dem Kurs-Fenster ist das Spiel nicht vorne
        if (_isOpen || GameWindow.FindActive() is not null)
            SetOpen(!_isOpen);
    }

    private void Check(string? text)
    {
        if (!_onOff.IsOn || text is null || GameWindow.FindActive() is null || _isForWell(text) || AffixItem.Parse(text, _pools.Catalog) is not { } item)
            return;
        var last = new LastItem(text, DateTimeOffset.UtcNow);
        var tab = FindTab(item);
        if (tab is null && !_isOpen)
        {
            // Bei geschlossenem Fenster kommt kein Tab dazu. Das allgemeine Gespräch und Claude Code lesen das Item trotzdem.
            (last with { Unwanted = _memory.Find(item.TalkKey)?.Unwanted }).Save();
            return;
        }
        tab ??= AddTab(_memory.Find(item.TalkKey) ?? _chat.AnsweredItems.FirstOrDefault(notes => notes.Key == item.TalkKey) ?? new ItemNotes());
        tab.Notes.Key = item.TalkKey;
        tab.Notes.Item = last;
        tab.Read(item);
        Choose(tab, isRead: true);
    }

    // Ein gecraftetes Magic hat unter seinem neuen Namen noch keine Notizen
    private ItemTab? FindTab(AffixItem item)
    {
        if (_tabs.Find(tab => tab.Notes.Key == item.TalkKey) is { } same)
            return same;
        if (_memory.Find(item.TalkKey) is not null)
            return null;
        if (_isOpen && _tab?.Item?.CanBecome(item) == true)
            return _tab;
        // Ein normales Item hat keinen Mod zum Wiedererkennen, das fremde Magic nähme ihm sonst Tab und Gespräch weg
        return _tabs.Where(tab => !tab.Item!.IsNormal && tab.Item.CanBecome(item)).ToList() is [var only] ? only : null;
    }

    private void RestoreTabs()
    {
        foreach (var notes in _memory.FindOpen().OrderBy(notes => notes.OpenedAt))
        {
            if (notes.Item is not { } last || AffixItem.Parse(last.Text, _pools.Catalog) is not { } item)
            {
                notes.OpenedAt = null;
                continue;
            }
            var tab = new ItemTab { Notes = notes };
            tab.Read(item);
            _tabs.Add(tab);
        }
        _tab = _tabs.MinBy(tab => _memory.RankOf(tab.Notes));
        if (_tab is not null)
            _chat.SwitchItem(_tab.Notes);
    }

    private ItemTab AddTab(ItemNotes notes)
    {
        if (_tabs.Count >= MostTabs)
        {
            var oldest = _tabs.OrderBy(other => other.Talk == TalkState.Working).ThenByDescending(other => _memory.RankOf(other.Notes)).First();
            RemoveTab(oldest);
            _window.ShowNote($"{oldest.Item!.Name} geschlossen");
        }
        notes.OpenedAt = DateTimeOffset.UtcNow;
        var tab = new ItemTab { Notes = notes };
        _tabs.Add(tab);
        return tab;
    }

    private void RemoveTab(ItemTab tab)
    {
        _tabs.Remove(tab);
        tab.Notes.OpenedAt = null;
    }

    private void CloseTab(ItemTab tab)
    {
        var index = _tabs.IndexOf(tab);
        RemoveTab(tab);
        if (tab == _tab && _tabs.Count > 0)
        {
            Choose(_tabs[Math.Min(index, _tabs.Count - 1)]);
            return;
        }
        if (tab == _tab)
        {
            _tab = null;
            SetChatOpen(false);
        }
        _memory.Save();
        ShowTabs();
    }

    private void Choose(ItemTab tab, bool isRead = false)
    {
        _tab = tab;
        _memory.Use(tab.Notes);
        SaveItem();
        _chat.SwitchItem(tab.Notes);
        ShowTabs(isRead);
    }

    private void ShowTabs(bool isRead = false)
    {
        _window.ShowTabs(_tabs, _tab, isRead);
        ShowTalks();
    }

    private void ShowTalks()
    {
        foreach (var tab in _tabs)
            tab.Talk = _chat.StateOf(tab.Notes);
        _window.ShowTalks(FindAnswer() is not null);
    }

    // Eine neue Antwort zu einem Item, dessen Tab schon zu ist
    private ItemNotes? FindAnswer() => _chat.AnsweredItems.FirstOrDefault(notes => _tabs.All(tab => tab.Notes != notes));

    private void OpenAnswer(ItemNotes notes)
    {
        if (_tabs.Find(tab => tab.Notes == notes) is not { } answered)
        {
            if (notes.Item is not { } last || AffixItem.Parse(last.Text, _pools.Catalog) is not { } item)
                return;
            answered = AddTab(notes);
            answered.Read(item);
        }
        Choose(answered);
        SetOpen(true);
        SetChatOpen(true);
    }

    private void ShowProgress(AskProgress progress)
    {
        if (progress.Notes.Item is { } last && AffixItem.Parse(last.Text, _pools.Catalog) is { } item)
            _progress.Add(progress, item.Name, _prices.FindPicture(item.Base), Hotkey.Combo.ToString());
    }

    private void SaveItem()
    {
        var notes = _tab!.Notes;
        notes.Unwanted = _tab.UnwantedKeys;
        notes.Item = notes.Item! with { Unwanted = notes.Unwanted };
        notes.Item.Save();
        _memory.Save();
    }

    private void SetOpen(bool isOpen)
    {
        if (_isOpen == isOpen)
            return;
        _isOpen = isOpen;
        if (isOpen)
        {
            ShowTabs();
            if (_tab is not null)
                SaveItem();
        }
        else
        {
            SetChatOpen(false);
        }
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
        // Beim Tippen im Gespräch ist das Spiel nicht vorne, die Fenster bleiben aber
        _game = GameWindow.FindActive() ?? _game;
        _progress.SetGame(_isInGame ? _game : null);
        if (_isOpen && _isInGame && _game is { } game)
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
        Hotkey.Dispose();
        _pools.Dispose();
        _chat.StopAll();
    }
}
