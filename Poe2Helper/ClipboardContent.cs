using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Poe2Helper;

// Zwischenablage sichern und zurücklegen, ohne dass die App selbst darauf reagiert
internal static class ClipboardContent
{
    // Das Spiel muss vorher eingefügt haben, sonst landet die alte Zwischenablage in seinem Textfeld
    private const int PasteWaitMs = 500;

    // Text, der nur wegen der App drin liegt, und was der Nutzer davor drin hatte
    private static string? _temporary;
    private static object? _previous;

    // Vor dem Überschreiben. Liegt noch Text wegen der App drin, bleibt der ältere Inhalt gemerkt.
    public static bool TrySave()
    {
        try
        {
            var current = Read();
            if (_temporary is null || current as string != _temporary)
                _previous = current;
            return true;
        }
        catch (ExternalException)
        {
            if (_temporary is null)
                _previous = null;
            return false;
        }
    }

    // Text, den die App gleich ins Spiel einfügt. Danach RestoreAsync aufrufen.
    public static bool TrySetForPaste(string text)
    {
        if (!TrySave())
            return false;
        try
        {
            Set(text);
        }
        catch (ExternalException)
        {
            return false;
        }
        MarkTemporary(text);
        return true;
    }

    public static async Task RestoreAsync(string text)
    {
        await Task.Delay(PasteWaitMs);
        try
        {
            Restore(text);
        }
        catch (ExternalException)
        {
        }
    }

    public static void MarkTemporary(string text) => _temporary = text;

    public static void Restore(string text)
    {
        if (_temporary != text)
            return;
        // Inzwischen kann schon etwas Neues kopiert sein
        if (_previous is not null && Clipboard.GetText() == text)
            Set(_previous);
        _temporary = null;
    }

    // Leeres zählt als nichts, zurücklegen lässt es sich nicht
    private static object? Read()
    {
        if (Clipboard.ContainsFileDropList())
            return Clipboard.GetFileDropList() is { Count: > 0 } files ? files : null;
        if (Clipboard.ContainsText())
            return Clipboard.GetText() is { Length: > 0 } text ? text : null;
        return Clipboard.GetImage();
    }

    // Die Markierung hält den Inhalt auch aus dem Verlauf von Win+V raus
    private static void Set(object content)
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
}
