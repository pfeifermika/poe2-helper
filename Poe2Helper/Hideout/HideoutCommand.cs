namespace Poe2Helper.Hideout;

internal sealed class HideoutCommand : IDisposable
{
    private const string Command = "/hideout";

    private bool _isSending;

    public HotkeySetting Hotkey { get; }

    public HideoutCommand(AppSettings settings)
    {
        Hotkey = new HotkeySetting("Hideout", settings.HideoutHotkey,
            combo => settings.Change(() => settings.HideoutHotkey = combo),
            new OnOffSetting(settings.IsHideoutOn, isOn => settings.Change(() => settings.IsHideoutOn = isOn)));
        Hotkey.Pressed += Send;
    }

    private async void Send()
    {
        if (_isSending || GameWindow.FindActive() is null)
            return;

        _isSending = true;
        try
        {
            await Chat.SendAsync(Command);
        }
        finally
        {
            _isSending = false;
        }
    }

    public void Dispose() => Hotkey.Dispose();
}
