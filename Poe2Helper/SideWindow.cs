using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Poe2Helper;

// Verschiebbares Fenster über dem Spiel, das offen bleibt und dem Spiel nie den Fokus wegnimmt.
internal abstract class SideWindow : Window
{
    private const int Gap = 24;
    private const int SmallestVisible = 200;
    private const double EdgeSize = 6;

    [Flags]
    private enum Edge { None = 0, Left = 1, Right = 2, Bottom = 4 }

    private static readonly List<SideWindow> All = [];

    private System.Drawing.Rectangle _game;
    private System.Drawing.Point _position;
    private System.Drawing.Size? _grab;
    private Edge _resizing;
    private System.Drawing.Point _resizeStart;
    private System.Drawing.Point _startPosition;
    private Size _startSize;

    public event Action? CloseRequested;

    protected abstract WindowOffset? SavedPosition { get; set; }

    protected abstract WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale);

    protected virtual void Fit(System.Drawing.Rectangle game, double scale)
    {
    }

    protected virtual bool CanResize(bool vertical) => false;

    // Fenster mit Eingabefeld brauchen die Tastatur und nehmen dem Spiel den Fokus
    protected virtual bool TakesFocus => false;

    protected virtual bool IsClickThrough => false;

    // Gibt die Größe zurück, die das Fenster tatsächlich bekommen hat
    protected virtual Size Resize(double width, double height) => new(ActualWidth, ActualHeight);

    protected virtual void SaveSize()
    {
    }

    protected SideWindow() => All.Add(this);

    // Damit ein Bild vom Spiel nichts von der App enthält. Die Fenster danach wieder mit ShowAgain zeigen.
    public static List<SideWindow> HideOver(System.Drawing.Rectangle area)
    {
        var covering = All.Where(window => window.IsVisible && window.ScreenArea().IntersectsWith(area)).ToList();
        foreach (var window in covering)
            window.Hide();
        return covering;
    }

    // Ist das Spiel nicht mehr vorne, kommen sie erst mit ihm zurück
    public static void ShowAgain(List<SideWindow> covering)
    {
        if (GameWindow.FindActive() is null)
            return;
        foreach (var window in covering)
            window.Show();
    }

    public static List<System.Drawing.Rectangle> AreasOver(System.Drawing.Rectangle area, SideWindow? except = null) => All
        .Where(window => window.IsVisible && window != except)
        .Select(window => window.ScreenArea())
        .Where(window => window.IntersectsWith(area))
        .ToList();

    protected virtual System.Drawing.Rectangle ScreenArea()
    {
        GetWindowRect(new WindowInteropHelper(this).Handle, out var area);
        return System.Drawing.Rectangle.FromLTRB(area.Left, area.Top, area.Right, area.Bottom);
    }

    public bool IsHandle(IntPtr window) => window != IntPtr.Zero && window == new WindowInteropHelper(this).Handle;

    public void ShowOver(System.Drawing.Rectangle game)
    {
        // Schon an seinem Platz, neu setzen würde flackern
        if (IsVisible && _game == game)
            return;
        _game = game;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        // Erst auf den Bildschirm setzen, damit dessen Skalierung gilt
        WindowPosition.Move(handle, game.Left, game.Top);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Fit(game, scale);
        var offset = SavedPosition ?? GetDefaultPosition(game, scale);
        Place(game.Left + offset.X, game.Top + offset.Y);
        Show();
    }

    protected void Place(int x, int y)
    {
        var width = (int)(Width * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var right = Math.Max(_game.Left, _game.Right - width - Gap);
        var bottom = Math.Max(_game.Top, _game.Bottom - SmallestVisible);
        x = Math.Clamp(x, _game.Left, right);
        y = Math.Clamp(y, _game.Top, bottom);
        WindowPosition.Move(new WindowInteropHelper(this).Handle, x, y);
        _position = new System.Drawing.Point(x, y);
    }

    protected void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    // Auch Klicks aus einem Popup laufen durch das Fenster, das darunter wäre dann alles Rand
    private bool IsFromHere(RoutedEventArgs e) =>
        e.OriginalSource is DependencyObject source && PresentationSource.FromDependencyObject(source) == PresentationSource.FromVisual(this);

    private Edge EdgeAt(MouseEventArgs e)
    {
        var edge = Edge.None;
        if (!IsFromHere(e))
            return edge;
        var point = e.GetPosition(this);
        if (CanResize(false) && point.X < EdgeSize)
            edge |= Edge.Left;
        if (CanResize(false) && point.X > ActualWidth - EdgeSize)
            edge |= Edge.Right;
        if (CanResize(true) && point.Y > ActualHeight - EdgeSize)
            edge |= Edge.Bottom;
        return edge;
    }

    private static Cursor? CursorFor(Edge edge) => edge switch
    {
        Edge.Left or Edge.Right => Cursors.SizeWE,
        Edge.Bottom => Cursors.SizeNS,
        Edge.Bottom | Edge.Right => Cursors.SizeNWSE,
        Edge.Bottom | Edge.Left => Cursors.SizeNESW,
        _ => null,
    };

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_grab is null && _resizing == Edge.None)
            Cursor = CursorFor(EdgeAt(e));
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        var edge = EdgeAt(e);
        if (edge == Edge.None)
            return;
        _resizing = edge;
        _resizeStart = System.Windows.Forms.Cursor.Position;
        _startPosition = _position;
        _startSize = new Size(ActualWidth, ActualHeight);
        e.Handled = true;
        CaptureMouse();
    }

    private void ResizeTo(System.Drawing.Point cursor)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var x = (cursor.X - _resizeStart.X) / scale;
        var y = (cursor.Y - _resizeStart.Y) / scale;
        var width = _startSize.Width + (_resizing.HasFlag(Edge.Right) ? x : _resizing.HasFlag(Edge.Left) ? -x : 0);
        var height = _startSize.Height + (_resizing.HasFlag(Edge.Bottom) ? y : 0);
        var size = Resize(width, height);
        if (_resizing.HasFlag(Edge.Left))
            Place(_startPosition.X + (int)Math.Round((_startSize.Width - size.Width) * scale), _startPosition.Y);
    }

    // DragMove zeigt die Bewegung bei Fenstern ohne Fokus erst nach dem Loslassen
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _grab = new System.Drawing.Size(System.Windows.Forms.Cursor.Position) - new System.Drawing.Size(_position);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_resizing != Edge.None)
        {
            ResizeTo(System.Windows.Forms.Cursor.Position);
            return;
        }
        if (_grab is not { } grab)
            return;
        var target = System.Windows.Forms.Cursor.Position - grab;
        Place(target.X, target.Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_resizing != Edge.None)
        {
            _resizing = Edge.None;
            SaveSize();
            SavedPosition = new WindowOffset(_position.X - _game.Left, _position.Y - _game.Top);
            return;
        }
        if (_grab is null)
            return;
        _grab = null;
        SavedPosition = new WindowOffset(_position.X - _game.Left, _position.Y - _game.Top);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        var style = TakesFocus ? WS_EX_TOOLWINDOW : WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        if (IsClickThrough)
            style |= WS_EX_TRANSPARENT;
        SetWindowLong(handle, GWL_EXSTYLE, GetWindowLong(handle, GWL_EXSTYLE) | style);
        if (!TakesFocus)
            HwndSource.FromHwnd(handle)!.AddHook(KeepGameActive);
    }

    private static IntPtr KeepGameActive(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WM_MOUSEACTIVATE)
            return IntPtr.Zero;
        handled = true;
        return MA_NOACTIVATE;
    }

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private static readonly IntPtr MA_NOACTIVATE = new(3);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out NativeRect area);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr window, int index, int value);
}
