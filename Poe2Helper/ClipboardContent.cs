using System.Collections.Specialized;
using System.IO;
using System.Windows.Forms;

namespace Poe2Helper;

// Zwischenablage sichern und zurücklegen, ohne dass die App selbst darauf reagiert
internal static class ClipboardContent
{
    public static object? Read()
    {
        if (Clipboard.ContainsFileDropList())
            return Clipboard.GetFileDropList();
        return Clipboard.ContainsText() ? Clipboard.GetText() : Clipboard.GetImage();
    }

    // Die Markierung hält den Inhalt auch aus dem Verlauf von Win+V raus
    public static void Set(object content)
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
