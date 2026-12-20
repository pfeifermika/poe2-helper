using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Poe2Helper;

internal static class KeyState
{
    public static bool IsDown(Keys key) => GetAsyncKeyState((int)key) < 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
