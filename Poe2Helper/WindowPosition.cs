using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Poe2Helper;

internal static class WindowPosition
{
    private const int HiddenDistance = 2000;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    // In Pixeln, ohne das Fenster nach vorne zu holen
    public static void Move(IntPtr window, int x, int y) =>
        SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    // Das erste Anzeigen eines Fensters dauert bis zu einer halben Sekunde, jedes weitere rund 50 ms (gemessen).
    // Deshalb kurz nach dem Start der App einmal neben dem Bildschirm.
    public static void Prepare(Window window, Action whileShown)
    {
        var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
        if (window.IsVisible)
            return;
        Move(new WindowInteropHelper(window).EnsureHandle(), screen.Right + HiddenDistance, screen.Top);
        window.Show();
        whileShown();
        window.Hide();
    }

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
