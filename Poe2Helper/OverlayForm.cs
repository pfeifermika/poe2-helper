using System.Drawing;
using System.Windows.Forms;
using Poe2Helper.Kurse;

namespace Poe2Helper;

// Fenster über dem Spiel, das Klicks und Fokus beim Spiel lässt. Mit ShowFor verschwindet es bei jeder Eingabe.
internal abstract class OverlayForm : Form
{
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const int InputCheckMs = 30;

    // Ein zweiter Druck auf die Taste zum Prüfen bricht das Lesen nicht ab
    private static readonly HashSet<Keys> CheckKeys =
    [
        Keys.C, Keys.ControlKey, Keys.LControlKey, Keys.RControlKey, Keys.Menu, Keys.LMenu, Keys.RMenu,
        Keys.ShiftKey, Keys.LShiftKey, Keys.RShiftKey,
    ];

    protected const TextFormatFlags TextFlags =
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    protected static readonly Dictionary<ValueTier, Color> TierColors = new()
    {
        [ValueTier.Low] = Theme.Surface,
        [ValueTier.Medium] = ColorTranslator.FromHtml("#F0B464"),
        [ValueTier.High] = Color.White,
    };

    private readonly System.Windows.Forms.Timer _hideTimer = new();
    private readonly System.Windows.Forms.Timer _inputTimer = new() { Interval = InputCheckMs };
    private readonly bool[] _keysDown = new bool[255];
    private bool _isClickThrough = true;
    private bool _isReading;
    private bool _wasPressed;

    protected UnitIcons Icons { get; } = new();

    protected OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        BackColor = Theme.Background;
        // Unter 1, weil Windows Klicks nur bei Layered Windows durchlässt
        Opacity = 0.97;
        _hideTimer.Tick += (_, _) => HidePopup();
        _inputTimer.Tick += (_, _) =>
        {
            if (!HasNewPress())
                return;
            _wasPressed = true;
            HidePopup();
        };
        CreateHandle();
    }

    protected override bool ShowWithoutActivation => true;

    // Welche neu gedrückten Tasten das Fenster schließen und das Lesen abbrechen
    protected virtual bool ClosesOn(Keys key) => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            if (_isClickThrough)
                parameters.ExStyle |= WS_EX_TRANSPARENT;
            return parameters;
        }
    }

    protected void SetClickThrough(bool isClickThrough)
    {
        _isClickThrough = isClickThrough;
        UpdateStyles();
    }

    // Vor dem Lesen des Bildschirms aufrufen, danach sagt IsStillWanted, ob das Ergebnis noch erscheinen soll
    public void WatchInput()
    {
        _isReading = true;
        _wasPressed = false;
        HasNewPress();
        _inputTimer.Start();
    }

    public bool IsStillWanted()
    {
        _wasPressed |= HasNewPress();
        _inputTimer.Stop();
        return !_wasPressed;
    }

    protected void ShowFor(int durationMs)
    {
        _isReading = false;
        Invalidate();
        Show();
        _hideTimer.Interval = durationMs;
        _hideTimer.Start();

        // Der Hotkey und Lauftasten sind oft noch gedrückt und zählen nicht
        HasNewPress();
        _inputTimer.Start();
    }

    public void HidePopup()
    {
        _hideTimer.Stop();
        _inputTimer.Stop();
        Hide();
    }

    protected int Scaled(int value) => value * DeviceDpi / 96;

    protected static Size MeasureText(string text, Font font) =>
        TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFlags);

    // Ohne Icon im Block muss die Einheit im Text stehen
    protected string TextOf(UnitAmount amount) =>
        Icons.Get(amount.UnitImage) is null ? $"{amount.Number} {amount.UnitName}" : amount.Number;

    // Unique-Bilder sind oft hochkant oder quer, size gilt für die längere Seite
    protected static void DrawIcon(Graphics graphics, Bitmap icon, Rectangle area, int size)
    {
        var longest = Math.Max(icon.Width, icon.Height);
        var width = size * icon.Width / longest;
        var height = size * icon.Height / longest;
        graphics.DrawImage(icon, area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
    }

    // Außerhalb der Flächen ist das Fenster durchsichtig
    protected void ShowOnly(IEnumerable<Rectangle> areas)
    {
        var region = new Region(Rectangle.Empty);
        foreach (var area in areas)
            region.Union(area);
        Region = region;
    }

    // Fragt alle Tasten und Maustasten ab
    private bool HasNewPress()
    {
        var hasNew = false;
        for (var key = 1; key < _keysDown.Length; key++)
        {
            var (isDown, wasPressed) = KeyState.Read((Keys)key);
            hasNew |= (isDown || wasPressed) && !_keysDown[key] && ClosesOn((Keys)key)
                && !(_isReading && CheckKeys.Contains((Keys)key));
            _keysDown[key] = isDown;
        }
        return hasNew;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hideTimer.Dispose();
            _inputTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
