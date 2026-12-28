using System.Windows.Forms;

namespace Poe2Helper.Filters;

// Fügt einen Text in das Suchfeld des Spiels ein, Ablauf wie bei Exiled Exchange 2.
internal static class GameSearch
{
    private const int FocusWaitMs = 25;
    private const int FocusAttempts = 20;

    public static async Task<bool> PasteAsync(string text)
    {
        if (!await FocusGameAsync() || !ClipboardContent.TrySetForPaste(text))
            return false;
        new KeySequence()
            .Down(Keys.LControlKey).Tap(Keys.F).Tap(Keys.V).Up(Keys.LControlKey)
            .Tap(Keys.Enter)
            .Send();
        _ = ClipboardContent.RestoreAsync(text);
        return true;
    }

    // Nach dem Tippen im Fenster der App ist das Spiel nicht vorne
    private static async Task<bool> FocusGameAsync()
    {
        if (GameWindow.FindActive() is not null)
            return true;
        GameWindow.Activate();
        for (var attempt = 0; attempt < FocusAttempts; attempt++)
        {
            await Task.Delay(FocusWaitMs);
            if (GameWindow.FindActive() is not null)
                return true;
        }
        return false;
    }
}
