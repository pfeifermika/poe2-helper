using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Poe2Helper;

// Tasten fürs Spiel, in einem Rutsch gesendet. Gedrückte Modifier lässt sie vorher los, außer mit keepHeld.
internal sealed class KeySequence
{
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private static readonly Keys[] Modifiers =
    [
        Keys.LControlKey, Keys.RControlKey, Keys.LMenu, Keys.RMenu, Keys.LShiftKey, Keys.RShiftKey, Keys.LWin, Keys.RWin,
    ];

    private readonly List<Input> _inputs = [];

    public KeySequence(bool keepHeld = false)
    {
        if (keepHeld)
            return;
        foreach (var key in Modifiers.Where(KeyState.IsDown))
            Up(key);
    }

    public KeySequence Down(Keys key)
    {
        _inputs.Add(Create(key, isUp: false));
        return this;
    }

    public KeySequence Up(Keys key)
    {
        _inputs.Add(Create(key, isUp: true));
        return this;
    }

    public KeySequence Tap(Keys key) => Down(key).Up(key);

    public void Send() => SendInput((uint)_inputs.Count, _inputs.ToArray(), Marshal.SizeOf<Input>());

    private static Input Create(Keys key, bool isUp) => new()
    {
        Type = INPUT_KEYBOARD,
        VirtualKey = (ushort)key,
        ScanCode = (ushort)MapVirtualKey((uint)key, 0),
        Flags = (isUp ? KEYEVENTF_KEYUP : 0)
            | ((key is Keys.Up or Keys.RControlKey or Keys.RMenu or Keys.LWin or Keys.RWin) ? KEYEVENTF_EXTENDEDKEY : 0),
    };

    // INPUT unter 64 Bit, nur mit den Feldern für die Tastatur
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort VirtualKey;
        [FieldOffset(10)] public ushort ScanCode;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}
