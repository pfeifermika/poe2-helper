using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Input;
using Windows.ApplicationModel.DataTransfer;
using History = Windows.ApplicationModel.DataTransfer.Clipboard;

namespace Poe2Helper;

// Die Taste für Item-Check, Affixe, Well of Souls und Expedition.
// Bei Strg+C kopiert das Spiel selbst. Mit eigener Taste schickt die App Strg+C, normales Kopieren bleibt dann unberührt.
internal sealed class CheckKey : IKeySetting, IDisposable
{
    public static readonly KeyCombo GameCopy = new(ModifierKeys.Control, Key.C);

    // So lange bekommt das Spiel, um ein Item zu kopieren
    private const int CopyWaitMs = 200;
    // Später kopierter Text gehört nicht mehr zum Tastendruck
    private const int LateCopyMs = 1000;
    // Hing die App kurz, kommt der Text vor der Taste an
    private const int LateKeyMs = 50;
    // Windows trägt den Text erst kurz nach der Zwischenablage in den Verlauf ein
    private const int HistoryWaitMs = 500;
    private const int NewestEntries = 3;
    private const string ItemStart = "Item Class:";

    private readonly RawKeyboard _keyboard;
    private readonly KeyCatcher _catcher = new();
    private readonly ClipboardWatcher _clipboard = new();
    private readonly List<OnOffSetting> _users = [];
    private readonly Action<KeyCombo> _save;
    private bool _isInGame;
    private bool _isActive;
    private bool _isListening;
    private DateTime _pressedAt = DateTime.MinValue;
    private int _press;
    private bool _hasItem;
    private bool _isScreenUsed;

    public string Name => "Item prüfen";
    public KeyCombo Combo { get; private set; }
    public bool IsGameKey => false;
    public OnOffSetting? OnOff => null;
    public bool IsUsed => _users.Any(user => user.IsOn);

    private bool IsGameCopy => Combo == GameCopy;

    private bool IsPressed => DateTime.UtcNow - _pressedAt < TimeSpan.FromMilliseconds(LateCopyMs);

    // Text eines Items, null wenn nach dem Tastendruck keins kopiert wurde (Runeshape-Fenster)
    public event Action<string?>? Copied;

    public CheckKey(KeyCombo combo, RawKeyboard keyboard, Action<KeyCombo> save)
    {
        Combo = combo;
        _keyboard = keyboard;
        _save = save;
        _catcher.Pressed += SendCopy;
        _clipboard.TextCopied += OnText;
    }

    // Ohne eingeschalteten Helfer liest die App weder Tasten noch Zwischenablage
    public void Use(OnOffSetting onOff)
    {
        _users.Add(onOff);
        onOff.Changed += Apply;
        Apply();
    }

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        Apply();
    }

    public bool TryChange(KeyCombo combo)
    {
        Combo = combo;
        _save(combo);
        _catcher.Stop();
        Apply();
        return true;
    }

    private void Apply()
    {
        _isActive = _isInGame && IsUsed;
        _clipboard.SetActive(_isActive);

        var isListening = _isActive && IsGameCopy;
        if (isListening != _isListening)
        {
            _isListening = isListening;
            if (isListening)
                _keyboard.Pressed += OnKey;
            else
                _keyboard.Pressed -= OnKey;
        }

        if (_isActive && !IsGameCopy)
            _catcher.Start(Combo);
        else
            _catcher.Stop();
    }

    private void OnKey(Keys key)
    {
        // Exiled Exchange schickt bei seiner Taste selbst Strg+C.
        // Wer Strg schon vor dem Wechsel ins Spiel hält, den kennt _keyboard nicht.
        if (key == Keys.C && !_keyboard.IsSent && (_keyboard.IsDown(Keys.ControlKey) || KeyState.IsDown(Keys.ControlKey)))
            WaitForCopy();
    }

    private void SendCopy()
    {
        if (!_isActive || GameWindow.FindActive() is null)
            return;
        ClipboardContent.TrySave();
        // Ein losgelassenes Strg gilt bis zum nächsten echten Druck als oben, auch wenn der Finger noch drauf ist
        if (KeyCatcher.HeldModifiers() == ModifierKeys.Control)
            new KeySequence(keepHeld: true).Tap(Keys.C).Send();
        else
            new KeySequence().Down(Keys.LControlKey).Tap(Keys.C).Up(Keys.LControlKey).Send();
        WaitForCopy();
    }

    private async void WaitForCopy()
    {
        var press = ++_press;
        _pressedAt = DateTime.UtcNow;
        _hasItem = false;
        _isScreenUsed = false;
        await Task.Delay(CopyWaitMs);
        if (press == _press && !_hasItem && _isActive)
            Copied?.Invoke(null);
    }

    // GGG erlaubt nur einen Blick auf den Bildschirm pro Tastendruck, auch wenn das Item erst verspätet kommt
    public bool TryUseScreen()
    {
        if (_isScreenUsed)
            return false;
        return _isScreenUsed = true;
    }

    private async void OnText(string text)
    {
        if (IsGameCopy && !IsPressed)
            await Task.Delay(LateKeyMs);
        // Alles andere hat der Nutzer für sich oder ein anderes Programm kopiert
        if (!IsPressed || !_isActive)
            return;

        if (text.StartsWith(ItemStart, StringComparison.Ordinal))
        {
            _hasItem = true;
            Copied?.Invoke(text);
        }

        if (!IsGameCopy)
        {
            _pressedAt = DateTime.MinValue;
            ClipboardContent.MarkTemporary(text);
            CleanUp(text);
        }
        // Bei Strg+C bleiben Items im Verlauf, Currency und Co. nicht
        else if (text.StartsWith(ItemStart, StringComparison.Ordinal) && text.Contains("\nStack Size:", StringComparison.Ordinal))
        {
            CleanUp(text);
        }
    }

    private static async void CleanUp(string text)
    {
        try
        {
            await Task.Delay(HistoryWaitMs);
            ClipboardContent.Restore(text);

            var history = await History.GetHistoryItemsAsync();
            if (history.Status != ClipboardHistoryItemsResultStatus.Success)
                return;
            foreach (var item in history.Items.Take(NewestEntries).ToList())
            {
                if (item.Content.Contains(StandardDataFormats.Text) && await item.Content.GetTextAsync() == text)
                    History.DeleteItemFromHistory(item);
            }
        }
        catch (ExternalException)
        {
            // Zwischenablage oder Verlauf gerade nicht erreichbar, der Eintrag bleibt dann eben
        }
    }

    public void Dispose()
    {
        if (_isListening)
            _keyboard.Pressed -= OnKey;
        _catcher.Dispose();
        _clipboard.Dispose();
    }
}
