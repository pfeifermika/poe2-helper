using System.Windows.Forms;
using System.Windows.Input;

namespace Poe2Helper.Buffs;

// Hört auf eine Taste, ohne sie dem Spiel wegzunehmen.
internal sealed class GameKey : IKeySetting, IDisposable
{
    private readonly RawKeyboard _keyboard;
    private readonly Action<KeyCombo> _save;
    private bool _isActive;

    public string Name { get; }
    public KeyCombo Combo { get; private set; }
    public bool IsGameKey => true;
    public OnOffSetting? OnOff => null;

    public event Action? Pressed;

    public GameKey(string name, KeyCombo combo, RawKeyboard keyboard, Action<KeyCombo> save)
    {
        Name = name;
        Combo = combo;
        _keyboard = keyboard;
        _save = save;
    }

    public void SetActive(bool isActive)
    {
        if (_isActive == isActive)
            return;
        _isActive = isActive;
        if (isActive)
            _keyboard.Pressed += Check;
        else
            _keyboard.Pressed -= Check;
    }

    public bool TryChange(KeyCombo combo)
    {
        Combo = combo;
        _save(combo);
        return true;
    }

    private void Check(Keys key)
    {
        if (key == (Keys)KeyInterop.VirtualKeyFromKey(Combo.Key))
            Pressed?.Invoke();
    }

    public void Dispose() => SetActive(false);
}
