using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Poe2Helper;

internal sealed class ClipboardWatcher : NativeWindow, IDisposable
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private static readonly IntPtr HWND_MESSAGE = new(-3);

    private bool _isActive;

    public event Action<string>? TextCopied;

    public ClipboardWatcher()
    {
        CreateHandle(new CreateParams { Parent = HWND_MESSAGE });
        if (!AddClipboardFormatListener(Handle))
            throw new Win32Exception();
    }

    public void SetActive(bool isActive) => _isActive = isActive;

    public void Dispose()
    {
        RemoveClipboardFormatListener(Handle);
        DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_CLIPBOARDUPDATE && _isActive && ReadText() is { Length: > 0 } text)
            TextCopied?.Invoke(text);
        base.WndProc(ref m);
    }

    private static string? ReadText()
    {
        try
        {
            return Clipboard.ContainsData(ClipboardFormats.Ignore) ? null : Clipboard.GetText();
        }
        catch (ExternalException)
        {
            return null;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr window);
}
