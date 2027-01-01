using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static Poe2Helper.Ui;

namespace Poe2Helper;

// Ein Fenster für Crafting, Filter, Kurse und Baum. Kopfzeile, Platz, Größe und Tastatur gehören ihm, der Rest den Seiten.
internal sealed partial class OverlayWindow : SideWindow
{
    private const double FullWidth = 560;
    private const double FullHeight = 860;
    // Darunter passen die Seiten oben nicht nebeneinander
    private const double SmallestWidth = 520;
    // Darunter hat die Liste auf Crafting keinen Platz mehr
    private const double SmallestHeight = 720;
    // Auf kleinen Bildschirmen zählt, dass das Fenster ganz zu sehen ist
    private const double SmallScreenHeight = 420;
    private const double ScreenMargin = 40;
    // Links und rechts je 1 Pixel Rahmen
    private const double Frame = 2;

    private readonly AppSettings _settings;
    private readonly Dictionary<PageKind, RadioButton> _buttons;
    private OverlayPage? _page;
    private double _maxWidth = double.PositiveInfinity;
    private double _minHeight = SmallestHeight;
    private double _maxHeight = double.PositiveInfinity;

    public event Action<PageKind>? PageChosen;

    public event Action? SettingsRequested;

    protected override WindowOffset? SavedPosition
    {
        get => _settings.OverlayPosition;
        set => _settings.Change(() => _settings.OverlayPosition = value);
    }

    public OverlayWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        _buttons = new()
        {
            [PageKind.Crafting] = CraftingButton, [PageKind.Filter] = FilterButton, [PageKind.Rates] = RatesButton,
            [PageKind.Tree] = TreeButton,
        };
        FitSize();
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale) =>
        new((int)(game.Width - Width * scale) / 2, (int)(game.Height - Height * scale) / 2);

    protected override void Fit(System.Drawing.Rectangle game, double scale)
    {
        _maxWidth = Math.Max(SmallestWidth, game.Width / scale - ScreenMargin);
        var height = game.Height / scale - ScreenMargin;
        _minHeight = Math.Clamp(height, SmallScreenHeight, SmallestHeight);
        _maxHeight = Math.Max(_minHeight, height);
        FitSize();
    }

    private void FitSize() => Resize(_settings.OverlaySize?.Width ?? FullWidth, _settings.OverlaySize?.Height ?? FullHeight);

    protected override bool CanResize(bool vertical) => true;

    protected override Size Resize(double width, double height)
    {
        Width = Math.Clamp(width, SmallestWidth, _maxWidth);
        Height = Math.Clamp(height, _minHeight, _maxHeight);
        if (_page is not null)
            FitPage(_page);
        return new Size(Width, Height);
    }

    protected override void SaveSize() => _settings.Change(() => _settings.OverlaySize = new WindowSize(Width, Height));

    // Seiten bauen sich auch auf, bevor sie das erste Mal zu sehen sind
    public void FitPage(OverlayPage page) => page.SetPageWidth(Width - Frame);

    public void SetPageVisible(PageKind kind, bool isVisible) =>
        _buttons[kind].Visibility = VisibleWhen(isVisible);

    public void ShowAnswerMark(bool isShown) => AnswerMark.Visibility = VisibleWhen(isShown);

    public void ShowPage(PageKind kind, OverlayPage page)
    {
        _buttons[kind].IsChecked = true;
        if (_page == page)
            return;
        if (_page is not null)
        {
            _page.EndInput();
            _page.SubHeaderChanged -= ShowSubHeader;
        }
        _page = page;
        FitPage(page);
        page.SubHeaderChanged += ShowSubHeader;
        PageArea.Child = page;
        ShowSubHeader();
    }

    private void ShowSubHeader()
    {
        SubArea.Child = _page?.SubHeader;
        SubArea.Visibility = VisibleWhen(SubArea.Child is not null);
    }

    public void ReturnToGame()
    {
        Keyboard.ClearFocus();
        if (IsActive)
            GameWindow.Activate();
    }

    private void OnPageClick(object sender, RoutedEventArgs e) => PageChosen?.Invoke(_buttons.First(entry => entry.Value == sender).Key);

    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _page?.OnWindowClick();
        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        SuppressAltMenu(e);
        if (e.Handled)
            return;
        if (_page?.HandleKey(e.Key) == true)
        {
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ReturnToGame();
            e.Handled = true;
        }
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        SuppressAltMenu(e);
        base.OnPreviewKeyUp(e);
    }

    // Sonst schluckt das Fenstermenü nach einem Hotkey mit Alt die nächste Taste
    private static void SuppressAltMenu(KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt)
            e.Handled = true;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        // Sonst holt WPF beim nächsten Klick zuerst das alte Feld zurück, und die Mod-Auswahl springt auf
        Keyboard.ClearFocus();
        _page?.EndInput();
    }
}
