using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Poe2Helper.Hideout;

// Schickt einen Befehl über den Chat des Spiels.
internal static class Chat
{
    // Das Spiel muss vorher eingefügt haben, sonst landet die alte Zwischenablage im Chat
    private const int RestoreDelayMs = 500;

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private static readonly Keys[] Modifiers =
    [
        Keys.LControlKey, Keys.RControlKey, Keys.LMenu, Keys.RMenu, Keys.LShiftKey, Keys.RShiftKey, Keys.LWin, Keys.RWin,
    ];

    public static async Task SendAsync(string command)
    {
        object? previous;
        try
        {
            previous = ReadClipboard();
            SetClipboard(command);
        }
        catch (ExternalException)
        {
            return;
        }

        SendKeys();
        await Task.Delay(RestoreDelayMs);

        try
        {
            // Inzwischen kann schon etwas Neues kopiert sein
            if (previous is not null && Clipboard.GetText() == command)
                SetClipboard(previous);
        }
        catch (ExternalException)
        {
        }
    }

    private static object? ReadClipboard()
    {
        if (Clipboard.ContainsFileDropList())
            return Clipboard.GetFileDropList();
        return Clipboard.ContainsText() ? Clipboard.GetText() : Clipboard.GetImage();
    }

    private static void SetClipboard(object content)
    {
        var data = new DataObject();
        if (content is string text)
            data.SetText(text);
        else if (content is StringCollection files)
            data.SetFileDropList(files);
        else
            data.SetData(DataFormats.Bitmap, autoConvert: true, content);
        data.SetData(ClipboardFormats.Ignore, new MemoryStream([1]));
        Clipboard.SetDataObject(data, copy: true);
    }

    private static void SendKeys()
    {
        var inputs = new List<Input>();
        foreach (var key in Modifiers.Where(KeyState.IsDown))
            inputs.Add(Create(key, isUp: true));

        Tap(Keys.Enter);
        inputs.Add(Create(Keys.LControlKey, isUp: false));
        Tap(Keys.V);
        inputs.Add(Create(Keys.LControlKey, isUp: true));
        Tap(Keys.Enter);

        // Stellt den vorigen Eintrag im Chat wieder her
        Tap(Keys.Enter);
        Tap(Keys.Up);
        Tap(Keys.Up);
        Tap(Keys.Escape);

        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Input>());

        void Tap(Keys key)
        {
            inputs.Add(Create(key, isUp: false));
            inputs.Add(Create(key, isUp: true));
        }
    }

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
