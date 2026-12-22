namespace Poe2Helper.Genesis;

internal sealed class GenesisTree : IDisposable
{
    private readonly GenesisWindow _window;
    private readonly GameLog _log = new();
    private readonly OnOffSetting _onOff;
    private bool _isInGame;
    private bool _isOpen;
    private bool _isMuted;

    public HotkeySetting Hotkey { get; }

    public GenesisTree(AppSettings settings)
    {
        _window = new GenesisWindow(GenesisPlan.LoadAll(), settings);
        _onOff = new OnOffSetting(settings.IsGenesisOn, isOn => settings.Change(() => settings.IsGenesisOn = isOn));
        _onOff.Changed += () =>
        {
            if (_onOff.IsOn)
            {
                _log.SetInGame(_isInGame);
                return;
            }
            _log.Forget();
            SetOpen(false);
        };
        Hotkey = new HotkeySetting("Genesis Tree", settings.GenesisHotkey,
            combo => settings.Change(() => settings.GenesisHotkey = combo), _onOff);
        Hotkey.Pressed += Toggle;
        _window.CloseRequested += Toggle;
        _log.TreeOpened += () =>
        {
            if (!_isMuted)
                SetOpen(true);
        };
        _log.AreaChanged += () => _isMuted = false;
    }

    public bool IsWindow(IntPtr window) => _window.IsHandle(window);

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        Hotkey.SetActive(isInGame);
        _log.SetInGame(isInGame && _onOff.IsOn);
        Update();
    }

    // Wer selbst schließt, will das Fenster in diesem Gebiet nicht gleich wieder sehen
    private void Toggle()
    {
        _isMuted = _isOpen;
        SetOpen(!_isOpen);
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
        _log.Dispose();
        Hotkey.Dispose();
    }
}
