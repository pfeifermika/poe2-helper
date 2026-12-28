namespace Poe2Helper;

// Alles, was man im Spiel selbst öffnet, in einem Fenster. Es bleibt offen, bis der Nutzer es schließt.
internal sealed class HelperOverlay : IDisposable
{
    private sealed record Entry(OverlayPage Page, OnOffSetting? OnOff)
    {
        public bool IsOn => OnOff is not { IsOn: false };
    }

    private readonly AppSettings _settings;
    private readonly OverlayWindow _window;
    private readonly SortedDictionary<PageKind, Entry> _entries = [];
    private readonly List<HotkeySetting> _hotkeys;
    private PageKind _kind;
    private bool _hasKeys;
    private bool _isInGame;
    private bool _isOpen;
    private bool _hasAnswer;

    public HotkeySetting Hotkey { get; }

    // Bereich des Spiels, auch solange zum Tippen ein Fenster der App vorne ist
    public System.Drawing.Rectangle? Game { get; private set; }

    // Eine frische Antwort von Claude hat Vorrang vor Öffnen und Schließen, false wenn es keine gibt
    public Func<bool>? AnswerOpener { get; set; }

    public event Action? SettingsRequested;

    public HelperOverlay(AppSettings settings)
    {
        _settings = settings;
        _kind = settings.LastPage;
        _window = new OverlayWindow(settings);
        _window.CloseRequested += Close;
        _window.PageChosen += Open;
        _window.SettingsRequested += () => SettingsRequested?.Invoke();
        _window.IsVisibleChanged += (_, _) => UpdateKeys();
        foreach (var kind in Enum.GetValues<PageKind>())
            _window.SetPageVisible(kind, false);
        Hotkey = new HotkeySetting("Overlay", settings.OverlayHotkey, combo => settings.Change(() => settings.OverlayHotkey = combo));
        Hotkey.Pressed += Toggle;
        _hotkeys = [Hotkey];
    }

    public void Add(PageKind kind, OverlayPage page, OnOffSetting? onOff = null)
    {
        var entry = _entries[kind] = new Entry(page, onOff);
        _window.FitPage(page);
        _window.SetPageVisible(kind, entry.IsOn);
        if (onOff is null)
            return;
        onOff.Changed += () =>
        {
            _window.SetPageVisible(kind, entry.IsOn);
            if (_isOpen && _kind == kind && !entry.IsOn)
                ShowPage(FindUsable(kind));
        };
    }

    // Eine eigene Taste für eine Seite
    public void AddKey(HotkeySetting hotkey, PageKind kind)
    {
        _hotkeys.Add(hotkey);
        hotkey.Pressed += () =>
        {
            if (IsShowing(kind))
                Close();
            else if (_isOpen || GameWindow.FindActive() is not null)
                Open(kind);
        };
    }

    // Das erste Anzeigen jeder Seite dauert, deshalb alle einmal neben dem Bildschirm
    public void Prepare() => WindowPosition.Prepare(_window, () =>
    {
        foreach (var (kind, entry) in _entries.Where(pair => pair.Value.IsOn))
        {
            _window.ShowPage(kind, entry.Page);
            _window.UpdateLayout();
        }
    });

    public bool IsWindow(IntPtr window) => _window.IsHandle(window);

    public bool IsShowing(PageKind kind) => _isOpen && _kind == kind;

    // Solange das Overlay zu sehen ist, müssen die Tasten es schließen können, auch beim Tippen
    public void SetKeys(bool isInGame)
    {
        _hasKeys = isInGame;
        UpdateKeys();
    }

    private void UpdateKeys()
    {
        foreach (var hotkey in _hotkeys)
            hotkey.SetActive(_hasKeys || _window.IsVisible);
    }

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        Update();
    }

    public void ShowAnswerMark(bool hasAnswer)
    {
        _hasAnswer = hasAnswer;
        _window.ShowAnswerMark(hasAnswer && _kind != PageKind.Crafting);
    }

    private void Toggle()
    {
        if (AnswerOpener?.Invoke() == true)
            return;
        if (_isOpen)
            Close();
        else if (GameWindow.FindActive() is not null)
            Open(FindUsable(_kind));
    }

    public void Open(PageKind kind)
    {
        if (IsShowing(kind) || !_entries[kind].IsOn)
            return;
        _isOpen = true;
        var page = ShowPage(kind);
        Update();
        if (page.FirstField is { } field)
            page.TypeInto(field);
        else
            _window.ReturnToGame();
    }

    public void Close()
    {
        if (!_isOpen)
            return;
        _isOpen = false;
        _window.ReturnToGame();
        Update();
        foreach (var entry in _entries.Values)
            entry.Page.Close();
    }

    private OverlayPage ShowPage(PageKind kind)
    {
        _kind = kind;
        if (_settings.LastPage != kind)
            _settings.Change(() => _settings.LastPage = kind);
        var page = _entries[kind].Page;
        _window.ShowPage(kind, page);
        ShowAnswerMark(_hasAnswer);
        page.Open();
        return page;
    }

    // Die Kurse lassen sich nicht abschalten, eine Seite gibt es also immer
    private PageKind FindUsable(PageKind kind) => _entries[kind].IsOn ? kind : _entries.First(entry => entry.Value.IsOn).Key;

    private void Update()
    {
        Game = GameWindow.FindActive() ?? Game;
        if (_isOpen && _isInGame && Game is { } game)
        {
            _window.ShowOver(game);
        }
        else if (_window.IsVisible)
        {
            _entries[_kind].Page.EndInput();
            _window.Hide();
        }
    }

    public void Dispose()
    {
        _entries[_kind].Page.EndInput();
        foreach (var hotkey in _hotkeys)
            hotkey.Dispose();
    }
}
