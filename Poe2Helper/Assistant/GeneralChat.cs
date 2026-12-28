using Poe2Helper.Affixes;
using Poe2Helper.Kurse;

namespace Poe2Helper.Assistant;

// Gespräch über alles im Spiel, geöffnet von der Seite „Kurse“. Bleibt offen, bis der Nutzer es schließt.
internal sealed class GeneralChat : IDisposable
{
    private const string FileName = "claude-gespraech.json";

    private readonly ItemNotes _notes = Storage.Load<ItemNotes>(FileName) ?? new ItemNotes();
    private readonly ChatWindow _window;
    private bool _isOpen;

    public event Action? TalkChanged;

    public TalkState State => _window.State;

    public GeneralChat(PriceCheck prices, AppSettings settings)
    {
        _window = new ChatWindow(prices, settings, () => Storage.Save(FileName, _notes), isGeneral: true);
        _window.SwitchItem(_notes);
        _window.TalkChanged += () => TalkChanged?.Invoke();
        _window.CloseRequested += () =>
        {
            _isOpen = false;
            _window.CloseTalk();
        };
    }

    public bool IsWindow(IntPtr window) => _window.IsHandle(window);

    // Beim Tippen in der Suche ist das Overlay vorne, nicht das Spiel
    public void Open()
    {
        if (GameWindow.Find() is not { } game)
            return;
        _isOpen = true;
        _window.Open(game);
    }

    public void SetInGame(bool isInGame)
    {
        if (_isOpen && isInGame && GameWindow.Find() is { } game)
            _window.ShowOver(game);
        else if (_window.IsVisible)
            _window.Hide();
    }

    public void Dispose() => _window.StopAll();
}
