using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Poe2Helper.Hideout;

// Schickt einen Befehl über den Chat des Spiels.
internal static class Chat
{
    // Das Spiel muss vorher eingefügt haben, sonst landet die alte Zwischenablage im Chat
    private const int RestoreDelayMs = 500;

    public static async Task SendAsync(string command)
    {
        object? previous;
        try
        {
            previous = ClipboardContent.Read();
            ClipboardContent.Set(command);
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
                ClipboardContent.Set(previous);
        }
        catch (ExternalException)
        {
        }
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
