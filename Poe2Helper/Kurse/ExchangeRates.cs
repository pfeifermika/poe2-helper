using System.Windows.Forms;
using Poe2Helper.Assistant;

namespace Poe2Helper.Kurse;

internal sealed class ExchangeRates : IDisposable
{
    private readonly RatePage _page;
    private readonly GeneralChat _chat;

    public ToolStripMenuItem MenuItem { get; }
    public RateService Service { get; }
    public PriceCheck Prices { get; }
    public HotkeySetting Hotkey { get; }

    public ExchangeRates(AppSettings settings, HelperOverlay overlay)
    {
        Service = new RateService(settings);
        Prices = new PriceCheck(Service);
        _page = new RatePage(Service, settings);
        _chat = new GeneralChat(Prices, settings);
        _chat.TalkChanged += () => _page.ShowTalk(_chat.State);
        _page.AskRequested += _chat.Open;
        _page.ShowTalk(_chat.State);

        Hotkey = new HotkeySetting("Kurse", settings.Hotkey, combo => settings.Change(() => settings.Hotkey = combo));
        overlay.Add(PageKind.Rates, _page);
        overlay.AddKey(Hotkey, PageKind.Rates);
        MenuItem = new ToolStripMenuItem("Kurse aktualisieren", null, (_, _) => Service.Refresh());
    }

    public void Start() => Service.Start();

    public bool IsChat(IntPtr window) => _chat.IsWindow(window);

    public void ShowChat(bool isInGame) => _chat.SetInGame(isInGame);

    public void Dispose()
    {
        _chat.Dispose();
        Service.Dispose();
    }
}
