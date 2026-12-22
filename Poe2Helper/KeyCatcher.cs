using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Threading;

namespace Poe2Helper;

// Fängt eine Tastenkombination ab, bevor das Spiel sie sieht. Nur ein frischer Druck zählt:
// Wer mit WASD schon D hält und dann Strg drückt, läuft weiter.
// Läuft in einem eigenen Thread: Hängt die App, würde sonst jede Taste im System warten.
internal sealed class KeyCatcher : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const uint LLKHF_INJECTED = 0x10;

    private readonly HookProc _callback;
    private readonly Dispatcher _thread = StartThread();
    private IntPtr _hook;
    private SynchronizationContext? _context;
    private uint _key;
    private ModifierKeys _modifiers;
    private bool _isDown;
    private bool _isCaught;

    public event Action? Pressed;

    public KeyCatcher() => _callback = OnKey;

    public void Start(KeyCombo combo)
    {
        var context = SynchronizationContext.Current;
        _thread.BeginInvoke(() => Install(combo, context));
    }

    public void Stop() => _thread.BeginInvoke(Uninstall);

    private static Dispatcher StartThread()
    {
        var started = new TaskCompletionSource<Dispatcher>();
        new Thread(() =>
        {
            started.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }) { IsBackground = true, Name = nameof(KeyCatcher) }.Start();
        return started.Task.Result;
    }

    private void Install(KeyCombo combo, SynchronizationContext? context)
    {
        _key = (uint)KeyInterop.VirtualKeyFromKey(combo.Key);
        _modifiers = combo.Modifiers;
        if (_hook != IntPtr.Zero)
            return;
        _context = context;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _callback, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            // Hier geworfen würde der Fehler die App beenden
            var error = new Win32Exception();
            _context?.Post(_ => throw error, null);
        }
    }

    private void Uninstall()
    {
        if (_hook == IntPtr.Zero)
            return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _isDown = false;
        _isCaught = false;
    }

    // Läuft bei jeder Taste im ganzen System, muss also schnell sein
    private IntPtr OnKey(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0)
        {
            var info = Marshal.PtrToStructure<KeyInfo>(data);
            if (info.Key == _key && (info.Flags & LLKHF_INJECTED) == 0)
            {
                if ((int)message is WM_KEYDOWN or WM_SYSKEYDOWN)
                {
                    var isFresh = !_isDown;
                    _isDown = true;
                    if (isFresh && HeldModifiers() == _modifiers)
                    {
                        _isCaught = true;
                        _context?.Post(_ => Pressed?.Invoke(), null);
                    }
                    if (_isCaught)
                        return 1;
                }
                else
                {
                    _isDown = false;
                    // Das Spiel hat das Drücken nie gesehen, also auch kein Loslassen
                    if (_isCaught)
                    {
                        _isCaught = false;
                        return 1;
                    }
                }
            }
        }
        return CallNextHookEx(_hook, code, message, data);
    }

    public static ModifierKeys HeldModifiers()
    {
        var held = ModifierKeys.None;
        if (KeyState.IsDown(Keys.ControlKey))
            held |= ModifierKeys.Control;
        if (KeyState.IsDown(Keys.Menu))
            held |= ModifierKeys.Alt;
        if (KeyState.IsDown(Keys.ShiftKey))
            held |= ModifierKeys.Shift;
        if (KeyState.IsDown(Keys.LWin) || KeyState.IsDown(Keys.RWin))
            held |= ModifierKeys.Windows;
        return held;
    }

    public void Dispose()
    {
        Stop();
        _thread.BeginInvokeShutdown(DispatcherPriority.Normal);
    }

    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInfo
    {
        public uint Key;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int type, HookProc callback, IntPtr module, uint thread);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string? name);
}
