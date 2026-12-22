using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Poe2Helper;

internal static class KeyState
{
    public static bool IsDown(Keys key) => GetAsyncKeyState((int)key) < 0;

    // WasPressed heißt, dass die Taste seit der letzten Abfrage gedrückt wurde, auch wenn sie schon wieder oben ist
    public static (bool IsDown, bool WasPressed) Read(Keys key)
    {
        var state = GetAsyncKeyState((int)key);
        return (state < 0, (state & 1) != 0);
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
