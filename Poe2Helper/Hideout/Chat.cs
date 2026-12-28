using System.Windows.Forms;

namespace Poe2Helper.Hideout;

// Schickt einen Befehl über den Chat des Spiels.
internal static class Chat
{
    public static async Task SendAsync(string command)
    {
        if (!ClipboardContent.TrySetForPaste(command))
            return;
        SendKeys();
        await ClipboardContent.RestoreAsync(command);
    }

    private static void SendKeys() => new KeySequence()
        .Tap(Keys.Enter)
        .Down(Keys.LControlKey).Tap(Keys.V).Up(Keys.LControlKey)
        .Tap(Keys.Enter)
        // Stellt den vorigen Eintrag im Chat wieder her
        .Tap(Keys.Enter)
        .Tap(Keys.Up)
        .Tap(Keys.Up)
        .Tap(Keys.Escape)
        .Send();
}
