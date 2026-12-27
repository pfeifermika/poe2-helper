using System.Windows.Forms;
using Poe2Helper.Assistant;

namespace Poe2Helper.Kurse;

internal sealed class ExchangeRates : IDisposable
{
    private readonly RateWindow _window;
    private readonly GeneralChat _chat;
    private bool _isInGame;

    public ToolStripMenuItem MenuItem { get; }
    public RateService Service { get; }
    public PriceCheck Prices { get; }
    public HotkeySetting Hotkey { get; }

    public event Action? SettingsRequested;

    public ExchangeRates(AppSettings settings)
    {
        Service = new RateService(settings);
        Prices = new PriceCheck(Service);
        _window = new RateWindow(Service, settings);
        _window.SettingsRequested += () => SettingsRequested?.Invoke();
        _chat = new GeneralChat(Prices, settings);
        _chat.TalkChanged += () => _window.ShowTalk(_chat.State);
        _window.AskRequested += _chat.Open;
        _window.ShowTalk(_chat.State);

        Hotkey = new HotkeySetting("Kurse", settings.Hotkey, combo => settings.Change(() => settings.Hotkey = combo));
        Hotkey.Pressed += _window.Toggle;
        _window.IsVisibleChanged += (_, _) => UpdateHotkey();
        MenuItem = new ToolStripMenuItem("Kurse aktualisieren", null, (_, _) => Service.Refresh());
    }

    public void Start() => Service.Start();

    public void Prepare() => WindowPosition.Prepare(_window);

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        UpdateHotkey();
    }

    public bool IsChat(IntPtr window) => _chat.IsWindow(window);

    public void ShowChat(bool isInGame) => _chat.SetInGame(isInGame);

    // Bei offenem Fenster ist das Spiel nicht vorne, der Hotkey muss es aber schließen können
    private void UpdateHotkey() => Hotkey.SetActive(_isInGame || _window.IsVisible);

    public void Dispose()
    {
        Hotkey.Dispose();
        _chat.Dispose();
        Service.Dispose();
    }
}
