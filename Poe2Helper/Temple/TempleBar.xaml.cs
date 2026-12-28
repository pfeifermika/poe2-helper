using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Poe2Helper.Ui;

namespace Poe2Helper.Temple;

// Ziel wählen und Hinweise zum Zug, steht oben links über den Karten.
internal sealed partial class TempleBar : SideWindow
{
    // Namen wie in web/bridge.mjs
    public const string LayoutGoal = "Layout";
    private static readonly string[] AllGoals = ["Atziri", "Smithy", "Snake", LayoutGoal];
    private const int DefaultGap = 24;

    private readonly AppSettings _settings;
    private readonly Dictionary<string, RadioButton> _buttons = [];

    public event Action? GoalChanged;
    public event Action? PasteRequested;

    protected override WindowOffset? SavedPosition
    {
        get => _settings.TemplePosition;
        set => _settings.Change(() => _settings.TemplePosition = value);
    }

    public TempleBar(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        foreach (var goal in AllGoals)
        {
            var button = new RadioButton { Content = goal, Style = (Style)FindResource("ChoiceButton") };
            button.Click += (_, _) =>
            {
                if (_settings.TempleGoal == goal)
                    return;
                _settings.Change(() => _settings.TempleGoal = goal);
                GoalChanged?.Invoke();
            };
            _buttons[goal] = button;
            Goals.Children.Add(button);
        }
        ShowGoal();
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale) =>
        new((int)(DefaultGap * scale), (int)(DefaultGap * scale));

    // „Layout“ gibt es erst, wenn ein Code eingefügt ist
    public void ShowGoal()
    {
        _buttons[LayoutGoal].Visibility = VisibleWhen(_settings.TempleLayout is not null);
        if (_buttons.TryGetValue(_settings.TempleGoal, out var button))
            button.IsChecked = true;
    }

    public void ShowStatus(string? text, bool isWarning = false)
    {
        Status.Text = text ?? "";
        Status.Foreground = Find(isWarning ? "ErrorBrush" : "MutedBrush");
        Status.Visibility = VisibleWhen(text is not null);
    }

    private void OnPasteClick(object sender, RoutedEventArgs e) => PasteRequested?.Invoke();
}
