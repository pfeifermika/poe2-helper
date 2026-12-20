using System.Windows.Forms;

namespace Poe2Helper.Kurse;

internal sealed class ExchangeRates : IDisposable
{
    private readonly RateWindow _window;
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

        Hotkey = new HotkeySetting("Kurse", settings.Hotkey, combo => settings.Change(() => settings.Hotkey = combo));
        Hotkey.Pressed += _window.Toggle;
        _window.IsVisibleChanged += (_, _) => UpdateHotkey();
        MenuItem = new ToolStripMenuItem("Kurse aktualisieren", null, (_, _) => Service.Refresh());
    }

    public void Start() => Service.Start();

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        UpdateHotkey();
    }

    // Bei offenem Fenster ist das Spiel nicht vorne, der Hotkey muss es aber schließen können
    private void UpdateHotkey() => Hotkey.SetActive(_isInGame || _window.IsVisible);

    public void Dispose()
    {
        Hotkey.Dispose();
        Service.Dispose();
    }
}
