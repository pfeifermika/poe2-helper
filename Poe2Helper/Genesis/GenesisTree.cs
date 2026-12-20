using System.Windows.Forms;
using System.Windows.Threading;

namespace Poe2Helper.Genesis;

internal sealed class GenesisTree : IDisposable
{
    private const int EscapeCheckMs = 30;

    private readonly GenesisWindow _window;
    private readonly GameLog _log = new();
    private readonly OnOffSetting _onOff;
    private readonly DispatcherTimer _escapeTimer = new() { Interval = TimeSpan.FromMilliseconds(EscapeCheckMs) };
    private bool _isInGame;
    private bool _isOpen;
    private bool _isMuted;
    private bool _wasEscapeDown;

    public HotkeySetting Hotkey { get; }

    public GenesisTree(AppSettings settings)
    {
        _window = new GenesisWindow(GenesisPlan.LoadAll(), settings);
        _onOff = new OnOffSetting(settings.IsGenesisOn, isOn => settings.Change(() => settings.IsGenesisOn = isOn));
        _onOff.Changed += () =>
        {
            _log.SetInGame(_isInGame && _onOff.IsOn);
            if (!_onOff.IsOn)
                SetOpen(false);
        };
        Hotkey = new HotkeySetting("Genesis Tree", settings.GenesisHotkey,
            combo => settings.Change(() => settings.GenesisHotkey = combo), _onOff);
        Hotkey.Pressed += Toggle;
        _escapeTimer.Tick += (_, _) => CheckEscape();
        _log.TreeOpened += () =>
        {
            if (!_isMuted)
                SetOpen(true);
        };
        _log.AreaChanged += () =>
        {
            _isMuted = false;
            SetOpen(false);
        };
    }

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
        {
            _window.ShowOver(game);
            _wasEscapeDown = IsEscapeDown();
            _escapeTimer.Start();
        }
        else
        {
            _escapeTimer.Stop();
            if (_window.IsVisible)
                _window.Hide();
        }
    }

    // Esc schließt im Spiel den Baum, das Fenster geht mit zu
    private void CheckEscape()
    {
        var isDown = IsEscapeDown();
        if (isDown && !_wasEscapeDown)
            SetOpen(false);
        _wasEscapeDown = isDown;
    }

    private static bool IsEscapeDown() => KeyState.IsDown(Keys.Escape);

    public void Dispose()
    {
        _escapeTimer.Stop();
        _log.Dispose();
        Hotkey.Dispose();
    }
}
