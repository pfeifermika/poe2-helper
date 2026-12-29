using Poe2Helper.Assistant;
using Poe2Helper.Kurse;

namespace Poe2Helper.Affixes;

// Lädt nach Strg+C normale Items, Magics und Rares in Tabs und zeigt, welche Affixe mit welchem Orb noch kommen können.
internal sealed class AffixCheck : IDisposable
{
    private const int MostTabs = 5;

    private readonly OnlineCatalog<AffixCatalog> _pools = new("Affixes/pools.json", "affix-pools.json");
    private readonly HelperOverlay _overlay;
    private readonly AffixPage _page;
    private readonly ChatWindow _chat;
    private readonly AskOverlay _progress;
    private readonly PriceCheck _prices;
    private readonly Func<string, bool> _isForWell;
    private readonly OnOffSetting _onOff;
    private readonly ItemMemory _memory = new();
    private readonly List<ItemTab> _tabs = [];
    private ItemTab? _tab;
    private bool _isChatOpen;

    public OnOffSetting OnOff => _onOff;

    public AffixCheck(PriceCheck prices, AppSettings settings, CheckKey key, HelperOverlay overlay, Func<string, bool> isForWell)
    {
        _overlay = overlay;
        _isForWell = isForWell;
        _prices = prices;
        _page = new AffixPage(prices, settings, key);
        _page.Opened += () =>
        {
            ShowTabs();
            if (_tab is not null)
                SaveItem();
        };
        _page.Closed += () => SetChatOpen(false);
        // Auf den anderen Seiten ist das Gespräch zum Item nur verborgen
        _page.IsVisibleChanged += (_, _) => UpdateChat();
        _page.TabChosen += tab => Choose(tab);
        _page.TabClosed += CloseTab;
        _chat = new ChatWindow(prices, settings, _memory.Save);
        _progress = new AskOverlay(_chat.IsShowing);
        _chat.AskStarted += ShowProgress;
        _chat.CloseRequested += () => SetChatOpen(false);
        _chat.StepChosen += _page.ShowStep;
        _chat.TalkChanged += ShowTalks;
        _page.AskRequested += () => SetChatOpen(true);
        _page.AnswerRequested += () =>
        {
            if (FindAnswer() is { } notes)
                OpenAnswer(notes);
        };
        _page.WishesChanged += SaveItem;
        _onOff = new OnOffSetting(settings.IsAffixesOn, isOn => settings.Change(() => settings.IsAffixesOn = isOn));
        _onOff.Changed += () =>
        {
            if (_onOff.IsOn)
                return;
            SetChatOpen(false);
            _chat.StopAll();
        };
        key.Use(_onOff);
        key.Copied += Check;
        RestoreTabs();
        overlay.Add(PageKind.Crafting, _page, _onOff);
        overlay.AnswerOpener = OpenFinished;
        _pools.Start();
    }

    // Damit das Overlay die Seite schon vor dem ersten Öffnen aufbauen kann
    public void Prepare() => ShowTabs();

    public bool IsChat(IntPtr window) => _chat.IsHandle(window);

    public void SetInGame(bool isInGame) => _progress.SetGame(isInGame ? _overlay.Game : null);

    private bool OpenFinished()
    {
        if (!_onOff.IsOn || _progress.Finished is not { } notes)
            return false;
        OpenAnswer(notes);
        return true;
    }

    private void Check(string? text)
    {
        if (!_onOff.IsOn || text is null || GameWindow.FindActive() is null || _isForWell(text) || AffixItem.Parse(text, _pools.Catalog) is not { } item)
            return;
        var tab = FindTab(item) ?? AddTab(_memory.Find(item.TalkKey) ?? _chat.AnsweredItems.FirstOrDefault(notes => notes.Key == item.TalkKey) ?? new ItemNotes());
        tab.Notes.Key = item.TalkKey;
        tab.Notes.Item = new LastItem(text, DateTimeOffset.UtcNow);
        tab.Read(item);
        Choose(tab, isRead: true);
        _overlay.Open(PageKind.Crafting);
    }

    // Ein gecraftetes Magic hat unter seinem neuen Namen noch keine Notizen
    private ItemTab? FindTab(AffixItem item)
    {
        if (_tabs.Find(tab => tab.Notes.Key == item.TalkKey) is { } same)
            return same;
        if (_memory.Find(item.TalkKey) is not null)
            return null;
        if (_overlay.IsShowing(PageKind.Crafting) && _tab?.Item?.CanBecome(item) == true)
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
            _chat.SwitchItem(_tab.Notes, _tab.Item);
    }

    private ItemTab AddTab(ItemNotes notes)
    {
        if (_tabs.Count >= MostTabs)
        {
            var oldest = _tabs.OrderBy(other => other.Talk == TalkState.Working).ThenByDescending(other => _memory.RankOf(other.Notes)).First();
            RemoveTab(oldest);
            _page.ShowNote($"{oldest.Item!.Name} geschlossen");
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
        _chat.SwitchItem(tab.Notes, tab.Item);
        ShowTabs(isRead);
    }

    private void ShowTabs(bool isRead = false)
    {
        _page.ShowTabs(_tabs, _tab, isRead);
        ShowTalks();
    }

    private void ShowTalks()
    {
        foreach (var tab in _tabs)
            tab.Talk = _chat.StateOf(tab.Notes);
        var hasOther = FindAnswer() is not null;
        _page.ShowTalks(hasOther);
        _overlay.ShowAnswerMark(hasOther || _tabs.Exists(tab => tab.Talk == TalkState.Answered));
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
        _overlay.Open(PageKind.Crafting);
        SetChatOpen(true);
    }

    private void ShowProgress(AskProgress progress)
    {
        if (progress.Notes.Item is { } last && AffixItem.Parse(last.Text, _pools.Catalog) is { } item)
            _progress.Add(progress, item.Name, _prices.FindPicture(item.Base), _overlay.Hotkey.Combo.ToString());
    }

    private void SaveItem()
    {
        var notes = _tab!.Notes;
        notes.Unwanted = _tab.UnwantedKeys;
        notes.Item = notes.Item! with { Unwanted = notes.Unwanted, Wanted = new Dictionary<string, int>(notes.Wanted) };
        notes.Item.Save();
        _memory.Save();
    }

    private void SetChatOpen(bool isOpen)
    {
        _isChatOpen = isOpen;
        // Nach dem Tippen in der Suche ist das Spiel nicht vorne
        if (isOpen && _overlay.Game is { } game)
            _chat.Open(game);
        else if (!isOpen)
            _chat.CloseTalk();
    }

    private void UpdateChat()
    {
        if (_isChatOpen && _page.IsVisible && _overlay.Game is { } game)
            _chat.ShowOver(game);
        else if (_chat.IsVisible)
            _chat.Hide();
    }

    public void Dispose()
    {
        _pools.Dispose();
        _chat.StopAll();
    }
}
