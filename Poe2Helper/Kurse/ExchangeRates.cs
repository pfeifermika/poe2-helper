using System.Windows.Forms;

namespace Poe2Helper.Kurse;

internal sealed class ExchangeRates : IDisposable
{
    private readonly RateWindow _window;
    private readonly ToolStripMenuItem _openItem;
    private bool _isInGame;

    public ToolStripItem[] MenuItems { get; }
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

        _openItem = new ToolStripMenuItem("Kurse öffnen", null, (_, _) => _window.Toggle())
        {
            ShortcutKeyDisplayString = settings.Hotkey.ToString(),
        };
        Hotkey = new HotkeySetting("Kurse", settings.Hotkey, combo =>
        {
            settings.Change(() => settings.Hotkey = combo);
            _openItem.ShortcutKeyDisplayString = combo.ToString();
        });
        Hotkey.Pressed += _window.Toggle;
        _window.IsVisibleChanged += (_, _) => UpdateHotkey();
        MenuItems =
        [
            _openItem,
            new ToolStripMenuItem("Kurse aktualisieren", null, (_, _) => Service.Refresh()),
        ];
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
