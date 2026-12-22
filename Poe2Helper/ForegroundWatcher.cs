using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Poe2Helper;

// Meldet das Fenster im Vordergrund, nach jedem Wechsel und dazu regelmäßig.
// Zählt nur, was wirklich vorne ist: Nach Alt+Tab meldet Windows die Fensterauswahl manchmal erst nach dem Ziel.
internal sealed class ForegroundWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const int CheckMs = 100;

    private readonly IntPtr _hook;
    // Windows hält keine Referenz, ohne das Feld würde der Callback aufgeräumt
    private readonly Callback _callback;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(CheckMs) };

    public event Action<IntPtr>? Checked;

    public ForegroundWatcher()
    {
        _callback = (_, _, _, _, _, _, _) => Check();
        _hook = SetWinEventHook(
            EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _callback, 0, 0, WINEVENT_OUTOFCONTEXT);
        if (_hook == IntPtr.Zero)
            throw new Win32Exception();
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    // Mitten im Wechsel ist kurz kein Fenster vorne
    private void Check()
    {
        var window = GetForegroundWindow();
        if (window != IntPtr.Zero)
            Checked?.Invoke(window);
    }

    public void Dispose()
    {
        _timer.Stop();
        UnhookWinEvent(_hook);
    }

    private delegate void Callback(IntPtr hook, uint type, IntPtr window, int item, int child, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint first, uint last, IntPtr module, Callback callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
}
