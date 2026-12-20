namespace Poe2Helper;

// Ein Helfer, der sich in den Einstellungen abschalten lässt.
internal sealed class OnOffSetting(bool isOn, Action<bool> save)
{
    public bool IsOn { get; private set; } = isOn;

    public event Action? Changed;

    public void Set(bool isOn)
    {
        if (IsOn == isOn)
            return;
        IsOn = isOn;
        save(isOn);
        Changed?.Invoke();
    }
}
