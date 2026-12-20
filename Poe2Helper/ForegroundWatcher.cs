using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Poe2Helper;

// Meldet, ob das Spiel im Vordergrund ist, sobald das Fenster wechselt.
internal sealed class ForegroundWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

    private readonly IntPtr _hook;
    // Windows hält keine Referenz, ohne das Feld würde der Callback aufgeräumt
    private readonly Callback _callback;

    public event Action<bool>? Changed;

    public ForegroundWatcher()
    {
        _callback = (_, _, window, _, _, _, _) => Changed?.Invoke(GameWindow.IsGame(window));
        _hook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT);
        if (_hook == IntPtr.Zero)
            throw new Win32Exception();
    }

    public void Dispose() => UnhookWinEvent(_hook);

    private delegate void Callback(IntPtr hook, uint type, IntPtr window, int item, int child, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint first, uint last, IntPtr module, Callback callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
