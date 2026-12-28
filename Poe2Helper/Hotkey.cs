using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Input;

namespace Poe2Helper;

internal sealed record KeyCombo(ModifierKeys Modifiers, Key Key)
{
    public static readonly KeyCombo Default = new(ModifierKeys.Alt, Key.Y);
    public static readonly KeyCombo OverlayDefault = new(ModifierKeys.Alt, Key.X);
    public static readonly KeyCombo HideoutDefault = new(ModifierKeys.None, Key.F5);
    public static readonly KeyCombo GenesisDefault = new(ModifierKeys.None, Key.F6);
    public static readonly KeyCombo ManaFlaskDefault = new(ModifierKeys.None, Key.D2);

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ModifierKeys.Control))
            parts.Add("Strg");
        if (Modifiers.HasFlag(ModifierKeys.Alt))
            parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift))
            parts.Add("Umschalt");
        if (Modifiers.HasFlag(ModifierKeys.Windows))
            parts.Add("Win");
        parts.Add(KeyName());
        return string.Join("+", parts);
    }

    private string KeyName()
    {
        if (Key == Key.Space)
            return "Leertaste";
        if (Key is >= Key.NumPad0 and <= Key.NumPad9)
            return $"Num {Key - Key.NumPad0}";
        var character = (char)(MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(Key), MAPVK_VK_TO_CHAR) & 0x7FFF);
        return character > ' ' ? character.ToString() : Key.ToString();
    }

    private const uint MAPVK_VK_TO_CHAR = 2;

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}

internal sealed class Hotkey : NativeWindow, IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;
    private const int Id = 1;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    public event Action? Pressed;

    public Hotkey() => CreateHandle(new CreateParams { Parent = HWND_MESSAGE });

    public bool Register(KeyCombo combo)
    {
        Unregister();
        return RegisterHotKey(Handle, Id, (uint)combo.Modifiers | MOD_NOREPEAT, (uint)KeyInterop.VirtualKeyFromKey(combo.Key));
    }

    public void Unregister() => UnregisterHotKey(Handle, Id);

    public void Dispose()
    {
        Unregister();
        DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
            Pressed?.Invoke();
        base.WndProc(ref m);
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
