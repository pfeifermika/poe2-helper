namespace Poe2Helper;

// Eine Taste, die sich in den Einstellungen ändern lässt.
internal interface IKeySetting
{
    string Name { get; }
    KeyCombo Combo { get; }

    // Eine Taste aus dem Spiel, die App hört nur mit
    bool IsGameKey { get; }

    // null, wenn es keinen Schalter neben der Taste gibt
    OnOffSetting? OnOff { get; }

    bool TryChange(KeyCombo combo);
}
