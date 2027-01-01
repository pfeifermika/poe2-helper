using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Poe2Helper;

// Reihenfolge wie oben im Overlay
[JsonConverter(typeof(JsonStringEnumConverter<PageKind>))]
internal enum PageKind { Crafting, Filter, Rates, Tree }

// Eine Seite im gemeinsamen Overlay.
internal abstract class OverlayPage : UserControl
{
    // Zweite Zeile unter der Kopfzeile, null wenn die Seite gerade keine braucht
    public FrameworkElement? SubHeader { get; private set; }

    // Schon vor dem ersten Layout bekannt
    public double PageWidth { get; private set; }

    // Dieses Feld bekommt beim Öffnen die Tastatur
    public virtual TextBox? FirstField => null;

    public event Action? SubHeaderChanged;

    // Geöffnet oder hierher umgeschaltet, nicht nach Alt+Tab
    public event Action? Opened;

    // Das ganze Overlay ist zu, egal auf welcher Seite
    public event Action? Closed;

    public void Open()
    {
        OnOpened();
        Opened?.Invoke();
    }

    public void Close() => Closed?.Invoke();

    public void SetPageWidth(double width)
    {
        if (PageWidth == width)
            return;
        PageWidth = width;
        OnPageWidthChanged();
    }

    // true, wenn die Seite die Taste selbst braucht
    public virtual bool HandleKey(Key key) => false;

    // Ein Klick irgendwo im Fenster, auch in der Kopfzeile
    public virtual void OnWindowClick()
    {
    }

    // Die Tastatur gehört wieder dem Spiel, oder eine andere Seite ist dran
    public virtual void EndInput()
    {
    }

    protected virtual void OnOpened()
    {
    }

    protected virtual void OnPageWidthChanged()
    {
    }

    protected void SetSubHeader(FrameworkElement? header)
    {
        if (SubHeader == header)
            return;
        SubHeader = header;
        SubHeaderChanged?.Invoke();
    }

    // Nur zum Tippen nimmt das Overlay dem Spiel die Tastatur
    public void TypeInto(TextBox field)
    {
        Window.GetWindow(this)?.Activate();
        field.Focus();
    }

    protected void ReturnToGame() => (Window.GetWindow(this) as OverlayWindow)?.ReturnToGame();
}
