namespace Poe2Helper.Tree;

// Vergleicht den geskillten Passive Tree mit einem Build aus dem Spiel.
internal sealed class TreeTool : IDisposable
{
    private readonly TreeState _state;
    private bool _isInGame;

    public OnOffSetting OnOff { get; }

    public TreeTool(AppSettings settings, HelperOverlay overlay)
    {
        // Der Baum hat rund 5.000 Punkte, gelesen wird er erst, wenn ihn jemand braucht
        var tree = new Lazy<SkillTree>(() => new SkillTree());
        _state = new TreeState(tree);
        OnOff = new OnOffSetting(settings.IsTreeOn, isOn => settings.Change(() => settings.IsTreeOn = isOn));
        OnOff.Changed += Update;
        overlay.Add(PageKind.Tree, new TreePage(tree, _state, settings), OnOff);
    }

    public void SetInGame(bool isInGame)
    {
        _isInGame = isInGame;
        Update();
    }

    private void Update() => _state.SetReading(_isInGame && OnOff.IsOn);

    public void Dispose() => _state.Dispose();
}
