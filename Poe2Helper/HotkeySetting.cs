namespace Poe2Helper;

// Ein Hotkey, der sich ändern und abschalten lässt.
internal sealed class HotkeySetting : IKeySetting, IDisposable
{
    private readonly Hotkey _hotkey = new();
    private readonly Action<KeyCombo> _save;
    private bool _isActive;

    public string Name { get; }
    public KeyCombo Combo { get; private set; }
    public bool IsGameKey => false;
    public OnOffSetting? OnOff { get; }

    public event Action? Pressed;

    public HotkeySetting(string name, KeyCombo combo, Action<KeyCombo> save, OnOffSetting? onOff = null)
    {
        Name = name;
        Combo = combo;
        _save = save;
        OnOff = onOff;
        if (onOff is not null)
            onOff.Changed += Apply;
        _hotkey.Pressed += () => Pressed?.Invoke();
    }

    // Gibt die Warnung zurück, wenn die Tasten schon belegt sind
    public string? Register()
    {
        if (OnOff is { IsOn: false })
            return null;
        var isFree = _hotkey.Register(Combo);
        Apply();
        return isFree ? null : $"{Combo} für {Name} ist schon belegt. In den Einstellungen ändern.";
    }

    // Inaktiv gehören die Tasten wieder anderen Programmen
    public void SetActive(bool isActive)
    {
        if (_isActive == isActive)
            return;
        _isActive = isActive;
        Apply();
    }

    public bool TryChange(KeyCombo combo)
    {
        var isFree = _hotkey.Register(combo);
        if (isFree)
        {
            Combo = combo;
            _save(combo);
        }
        Apply();
        return isFree;
    }

    private void Apply()
    {
        if (_isActive && OnOff is not { IsOn: false })
            _hotkey.Register(Combo);
        else
            _hotkey.Unregister();
    }

    public void Dispose() => _hotkey.Dispose();
}
