using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Poe2Helper.Affixes;
using Poe2Helper.Kurse;
using static Poe2Helper.Ui;

namespace Poe2Helper.Assistant;

internal enum TalkState
{
    None,
    Open,
    Working,
    Answered,
}

internal static class TalkStates
{
    public static string Label(this TalkState state) => state switch
    {
        TalkState.Working => "Claude arbeitet",
        TalkState.Answered => "Antwort öffnen",
        TalkState.Open => "Gespräch öffnen",
        _ => "Claude fragen",
    };

    public static bool HasMark(this TalkState state) => state is TalkState.Open or TalkState.Answered;
}

// Gespräch mit Claude Code über das Item auf der Seite „Crafting“. Andere Items arbeiten im Hintergrund weiter.
// isGeneral: das eine Gespräch ohne Item von der Seite „Kurse“.
internal sealed partial class ChatWindow : SideWindow
{
    private const double FullWidth = 460;
    private const double FullHeight = 820;
    private const double SmallestWidth = 360;
    private const double SmallestHeight = 400;
    private const double ScreenMargin = 48;
    private const double IconColumn = 58;
    private const int MostRunning = 2;

    // Gilt für alle Gespräche zusammen
    private static readonly SemaphoreSlim Slots = new(MostRunning);

    private readonly AppSettings _settings;
    private readonly PriceCheck _prices;
    private readonly IconStore _icons = new();
    private readonly Action _saveTalks;
    private readonly bool _isGeneral;
    private readonly Dictionary<ItemNotes, Talk> _talks = [];
    private Talk _talk = new(new ItemNotes());
    private bool _isOpen;
    private double _maxWidth = FullWidth;
    private double _maxHeight = FullHeight;

    public event Action<CraftStep>? StepChosen;

    // Der Stand eines Gesprächs hat sich geändert oder ein anderes ist vorne
    public event Action? TalkChanged;

    public event Action<AskProgress>? AskStarted;

    public TalkState State => StateOf(_talk);

    // Items, zu denen eine neue Antwort da ist
    public IEnumerable<ItemNotes> AnsweredItems => _talks.Values.Where(talk => talk.IsUnread).Select(talk => talk.Notes);

    // Das Gespräch zu einem Item mit eigener Sitzung, eigenem Verlauf und eigener Eingabe
    private sealed class Talk(ItemNotes notes)
    {
        public ItemNotes Notes { get; } = notes;
        public StackPanel Panel { get; } = new() { Margin = new Thickness(16, 8, 12, 16) };
        public List<Button> Retries { get; } = [];
        public ClaudeSession? Session { get; set; }
        public CancellationTokenSource? Running { get; set; }
        public bool IsUnread { get; set; }
        public string Draft { get; set; } = "";
        public AffixItem? Item { get; set; }
        public List<(RadioButton Button, CraftStep Step)> Steps { get; } = [];

        // Nach dem Craften gehen andere Schritte als vorher
        public void UpdateSteps()
        {
            foreach (var (button, step) in Steps)
                button.IsEnabled = Item is not null && StepNames.Find(Item, step) is not null;
        }
    }

    protected override WindowOffset? SavedPosition
    {
        get => _isGeneral ? _settings.GeneralClaudePosition : _settings.ClaudePosition;
        set => _settings.Change(() =>
        {
            if (_isGeneral)
                _settings.GeneralClaudePosition = value;
            else
                _settings.ClaudePosition = value;
        });
    }

    protected override bool TakesFocus => true;

    public ChatWindow(PriceCheck prices, AppSettings settings, Action saveTalks, bool isGeneral = false)
    {
        InitializeComponent();
        _prices = prices;
        _settings = settings;
        _saveTalks = saveTalks;
        _isGeneral = isGeneral;
        if (isGeneral)
        {
            ItemActions.Visibility = Visibility.Collapsed;
            Placeholder.Text = "Frage zu Crafting, Preisen, Builds …";
            AutomationProperties.SetName(Input, "Frage an Claude");
        }
        // Erst jetzt ist eine Antwort gelesen, die verborgen ankam
        IsVisibleChanged += (_, _) =>
        {
            if (IsSeen && _talk.IsUnread)
                UpdateTalk();
        };
        ClaudeSession.DeleteLeftovers();
        Show(_talk);
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale) => new(game.Width, game.Height / 10);

    protected override void Fit(System.Drawing.Rectangle game, double scale)
    {
        _maxWidth = Math.Max(SmallestWidth, game.Width / scale - ScreenMargin);
        _maxHeight = Math.Max(SmallestHeight, game.Height / scale - ScreenMargin);
        Width = Math.Clamp(_settings.ClaudeSize?.Width ?? FullWidth, SmallestWidth, _maxWidth);
        Height = Math.Clamp(_settings.ClaudeSize?.Height ?? Math.Min(FullHeight, game.Height * 0.8 / scale), SmallestHeight, _maxHeight);
    }

    protected override bool CanResize(bool vertical) => true;

    protected override Size Resize(double width, double height)
    {
        Width = Math.Clamp(width, SmallestWidth, _maxWidth);
        Height = Math.Clamp(height, SmallestHeight, _maxHeight);
        return new Size(Width, Height);
    }

    protected override void SaveSize() => _settings.Change(() => _settings.ClaudeSize = new WindowSize(Width, Height));

    // Auf den anderen Seiten des Overlays und nach Alt+Tab ist ein offenes Gespräch nur verborgen
    private bool IsSeen => _isOpen && IsVisible;

    public bool IsShowing(ItemNotes notes) => IsSeen && _talk.Notes == notes;

    public TalkState StateOf(ItemNotes notes) =>
        _talks.TryGetValue(notes, out var talk) ? StateOf(talk) : notes.Talk.Count > 0 ? TalkState.Open : TalkState.None;

    private static TalkState StateOf(Talk talk) =>
        talk.Running is not null ? TalkState.Working
        : talk.IsUnread ? TalkState.Answered
        : talk.Panel.Children.Count > 0 ? TalkState.Open
        : TalkState.None;

    // Ein anderes Item hat sein eigenes Gespräch, das bisherige arbeitet weiter
    public void SwitchItem(ItemNotes notes, AffixItem? item = null)
    {
        if (notes != _talk.Notes)
        {
            Rest(_talk);
            Show(_talks.TryGetValue(notes, out var known) ? known : Restore(notes));
        }
        _talk.Item = item;
        _talk.UpdateSteps();
    }

    private Talk Restore(ItemNotes notes)
    {
        var talk = _talks[notes] = new Talk(notes);
        if (notes.SessionId is { } session)
            talk.Session = CreateSession(session);
        foreach (var entry in notes.Talk)
        {
            talk.Panel.Children.Add(CreateQuestion(entry.Question));
            if (entry.Answer is { } answer)
                ShowAnswer(talk, talk.Panel, answer);
            else
                talk.Panel.Children.Add(CreateText("Abgebrochen.", "MutedBrush"));
        }
        return talk;
    }

    // Ohne laufende Frage muss Claude Code nicht offen bleiben
    private static void Rest(Talk talk)
    {
        if (talk.Running is null)
            talk.Session?.Stop();
    }

    private ClaudeSession CreateSession(string? sessionId) => _isGeneral
        ? new($"{CraftingPrompts.GeneralInstructions}\n\n{CraftingTools.ReadRules()}", ClaudeAnswer.GeneralSchema, sessionId, isGeneral: true)
        : new($"{CraftingPrompts.ChatInstructions}\n\n{CraftingTools.ReadRules()}", ClaudeAnswer.Schema, sessionId);

    private void Show(Talk talk)
    {
        _talk.Draft = Input.Text;
        _talk = talk;
        Input.Text = talk.Draft;
        Scroller.Content = talk.Panel;
        Scroller.ScrollToBottom();
        UpdateTalk();
    }

    private void UpdateTalk()
    {
        if (IsSeen)
            _talk.IsUnread = false;
        NewButton.Visibility = VisibleWhen(_talk.Panel.Children.Count > 0);
        PlanButton.IsEnabled = IdeasButton.IsEnabled = _talk.Running is null;
        // Hidden statt Collapsed, damit nichts verrutscht
        foreach (var button in _talk.Retries.Append(SendButton))
            button.Visibility = _talk.Running is null ? Visibility.Visible : Visibility.Hidden;
        TalkChanged?.Invoke();
    }

    private void OnNewClick(object sender, RoutedEventArgs e)
    {
        var notes = _talk.Notes;
        Stop(_talk);
        notes.Talk.Clear();
        notes.SessionId = null;
        notes.Asked = null;
        _saveTalks();
        Show(_talks[notes] = new Talk(notes) { Item = _talk.Item });
        Input.Focus();
    }

    private static void Stop(Talk talk)
    {
        talk.Running?.Cancel();
        talk.Session?.Stop();
    }

    public void StopAll()
    {
        foreach (var talk in _talks.Values)
            Stop(talk);
    }

    public void Open(System.Drawing.Rectangle game)
    {
        _isOpen = true;
        UpdateTalk();
        ShowOver(game);
        Activate();
        Input.Focus();
    }

    // Eine laufende Frage arbeitet weiter
    public void CloseTalk()
    {
        _isOpen = false;
        Hide();
        Rest(_talk);
    }

    private void OnPlanClick(object sender, RoutedEventArgs e) => Ask("Markiertes umsetzen", CraftingPrompts.PlanAsk);

    private void OnIdeasClick(object sender, RoutedEventArgs e) => Ask("Verbessern", CraftingPrompts.IdeasAsk);

    private void OnInputChanged(object sender, TextChangedEventArgs e) =>
        Placeholder.Visibility = VisibleWhen(Input.Text.Length == 0);

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        // Umschalt+Enter macht eine neue Zeile
        if (e.Key != Key.Enter || Keyboard.Modifiers == ModifierKeys.Shift)
            return;
        e.Handled = true;
        Send();
    }

    private void OnSendClick(object sender, RoutedEventArgs e) => Send();

    private void Send()
    {
        var question = Input.Text.Trim();
        if (question.Length == 0 || _talk.Running is not null)
            return;
        Input.Clear();
        Ask(question, question);
    }

    private async void Ask(string label, string question)
    {
        var talk = _talk;
        var notes = talk.Notes;
        if (talk.Running is not null || !_isGeneral && notes.Item is null)
            return;
        // Fester Stand für diese Frage, auch wenn sich Item oder Wünsche währenddessen ändern
        var item = notes.Item;
        var entry = new TalkEntry { Question = label };
        notes.Talk.Add(entry);
        var asked = CreateQuestion(label);
        talk.Panel.Children.Add(asked);

        using var running = talk.Running = new CancellationTokenSource();
        var work = new Work(this, talk);
        // Bei eigenen Fragen ist die Beschriftung die Frage selbst
        var progress = new AskProgress(notes, _isGeneral ? AskTimes.General : label == question ? AskTimes.Question : label);
        AskStarted?.Invoke(progress);
        UpdateTalk();
        Scroller.ScrollToBottom();
        var hasSlot = false;
        var isStopped = false;
        try
        {
            if (Slots.CurrentCount == 0)
                work.Wait();
            await Slots.WaitAsync(running.Token);
            hasSlot = true;
            work.Start();
            progress.Start();
            var state = await ClaudeCode.GetStateAsync(running.Token);
            if (state != ClaudeState.Ready)
            {
                notes.Talk.Remove(entry);
                work.Remove();
                var reason = state == ClaudeState.Missing ? "Claude Code ist nicht installiert." : "Claude Code ist nicht angemeldet.";
                progress.Fail(reason);
                ShowProblem(talk, asked, label, question, reason, state == ClaudeState.LoggedOut);
                return;
            }
            var isChanged = item is not null && talk.Session is not null && notes.Asked?.IsSameAs(item) != true;
            var message = isChanged ? $"{CraftingPrompts.ItemChanged}\n{question}"
                : _isGeneral ? $"Heute ist der {DateTime.Today:dd.MM.yyyy}.\n{question}"
                : question;
            talk.Session ??= CreateSession(null);
            var answer = await talk.Session.AskAsync<ClaudeAnswer>(
                message, item, _settings.ClaudeModel,
                (tool, input) => Dispatcher.Invoke(() =>
                {
                    work.Step(tool, input);
                    progress.Step(tool, ClaudeAnswer.Describe(tool, input).Running);
                }), running.Token);
            entry.Answer = answer;
            progress.Finish();
            work.Remove();
            ShowAnswer(talk, talk.Panel, answer);
            if (item is not null && notes.Item is { } now && !now.IsSameItem(item))
                talk.Panel.Children.Add(CreateText("Das Item hat sich inzwischen geändert.", "MutedBrush"));
        }
        catch (OperationCanceledException)
        {
            isStopped = true;
            progress.Stop();
            work.Remove();
            talk.Panel.Children.Add(CreateText("Abgebrochen.", "MutedBrush"));
        }
        catch (Exception exception) when (exception is ClaudeException or IOException or Win32Exception or JsonException or InvalidOperationException)
        {
            notes.Talk.Remove(entry);
            work.Remove();
            var problem = exception switch
            {
                ClaudeException => exception.Message,
                Win32Exception => "Claude Code lässt sich nicht starten.",
                _ => "Die Verbindung zu Claude Code ist abgebrochen.",
            };
            progress.Fail(problem);
            ShowProblem(talk, asked, label, question, problem, exception is ClaudeException { NeedsLogin: true });
        }
        finally
        {
            if (hasSlot)
                Slots.Release();
            talk.Running = null;
            // Nach "Neu anfangen" gehört die Antwort nicht mehr dazu
            if (notes.Talk.Contains(entry))
            {
                notes.SessionId = talk.Session?.SessionId;
                if (entry.Answer is not null)
                    notes.Asked = item;
            }
            _saveTalks();
            if (talk != _talk || !IsSeen)
                talk.IsUnread = !isStopped;
            if (talk != _talk || !_isOpen)
                Rest(talk);
            UpdateTalk();
            if (talk == _talk)
                Scroller.ScrollToBottom();
        }
    }

    private void ShowAnswer(Talk talk, StackPanel messages, ClaudeAnswer answer)
    {
        if (!string.IsNullOrWhiteSpace(answer.Text))
            messages.Children.Add(CreateText(answer.Text.Trim(), "TextBrush"));
        if (answer.Steps is { Count: > 0 } steps)
            ShowSteps(talk, messages, steps, answer);
        if (!string.IsNullOrWhiteSpace(answer.Idea))
            messages.Children.Add(CreateText($"Auch interessant: {answer.Idea.Trim()}", "TextBrush"));
    }

    private void ShowSteps(Talk talk, StackPanel messages, IReadOnlyList<CraftStep> steps, ClaudeAnswer answer)
    {
        var plan = new StackPanel { Margin = new Thickness(-10, 10, -10, 0) };
        var group = Guid.NewGuid().ToString();
        foreach (var step in steps)
        {
            var button = CreateStep(step, group);
            talk.Steps.Add((button, step));
            plan.Children.Add(button);
        }
        talk.UpdateSteps();
        if (!string.IsNullOrWhiteSpace(answer.Total))
        {
            var total = new Grid { Margin = new Thickness(10, 4, 10, 0) };
            total.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            total.ColumnDefinitions.Add(new ColumnDefinition());
            total.Children.Add(new TextBlock { Text = "Zusammen etwa", Foreground = Find("MutedBrush") });
            var value = CreatePrice(answer.Total, 16);
            value.TextWrapping = TextWrapping.Wrap;
            value.TextAlignment = TextAlignment.Right;
            value.VerticalAlignment = VerticalAlignment.Top;
            value.Margin = new Thickness(12, 0, 0, 0);
            Grid.SetColumn(value, 1);
            total.Children.Add(value);
            plan.Children.Add(new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Find("LineBrush"),
                Padding = new Thickness(0, 9, 0, 0), Margin = new Thickness(0, 2, 0, 0), Child = total,
            });
        }
        if (!string.IsNullOrWhiteSpace(answer.Note))
        {
            var note = CreateText(answer.Note.Trim(), "MutedBrush");
            note.FontSize = 15;
            note.Margin = new Thickness(10, 8, 10, 0);
            plan.Children.Add(note);
        }
        messages.Children.Add(plan);
    }

    private RadioButton CreateStep(CraftStep step, string group)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Width = IconColumn, Margin = new Thickness(0, 0, 12, 0) };
        foreach (var (item, i) in (step.Items ?? []).Take(2).Select((item, i) => (item, i)))
        {
            var image = CreateImage(_icons.Get(_prices.FindImage(item)), 34, 34);
            image.Margin = new Thickness(i == 0 ? 0 : -10, 0, 0, 0);
            icons.Children.Add(image);
        }
        grid.Children.Add(icons);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = step.Title, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(step.Detail))
            text.Children.Add(new TextBlock { Text = step.Detail, FontSize = 14, Foreground = Find("MutedBrush"), TextWrapping = TextWrapping.Wrap });
        if (step.MarkedMod is null && step.Risk is > 0 and var risk)
            text.Children.Add(new TextBlock { Text = $"Zu {Percent(risk)} geht ein guter Mod verloren", FontSize = 14, Foreground = Find("DangerBrush"), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var numbers = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        if (step.Chance is { } chance)
        {
            numbers.Children.Add(new TextBlock
            {
                Text = Percent(chance), FontSize = 21,
                FontFamily = (FontFamily)FindResource("NumberFont"), HorizontalAlignment = HorizontalAlignment.Right,
            });
        }
        if (!string.IsNullOrWhiteSpace(step.Cost))
        {
            var cost = CreatePrice(step.Cost, 14);
            cost.Foreground = Find("MutedBrush");
            cost.HorizontalAlignment = HorizontalAlignment.Right;
            numbers.Children.Add(cost);
        }
        Grid.SetColumn(numbers, 2);
        grid.Children.Add(numbers);

        var button = new RadioButton { Content = grid, GroupName = group, Style = (Style)FindResource("StepButton") };
        button.Click += (_, _) => StepChosen?.Invoke(step);
        return button;
    }

    // Claude schreibt Preise als Text. Einheiten werden zu Icons, alles andere bleibt stehen.
    private InlineNumber CreatePrice(string text, double size)
    {
        var price = new InlineNumber("", size, size);
        var start = 0;
        foreach (Match match in UnitPattern().Matches(text))
        {
            var unit = $"{match.Groups["unit"].Value} Orb";
            if (_icons.Get(_prices.FindImage(unit)) is not { } source)
                continue;
            AddText(match.Index);
            var icon = CreateImage(source, size + 4, size + 4);
            icon.ToolTip = unit;
            icon.Margin = new Thickness(4, 0, 0, 0);
            price.Inlines.Add(new InlineUIContainer(icon) { BaselineAlignment = BaselineAlignment.Center });
            start = match.Index + match.Length;
        }
        AddText(text.Length);
        return price;

        void AddText(int end) =>
            price.Inlines.Add(new Run(text[start..end]) { FontFamily = (FontFamily)FindResource("NumberFont"), FontSize = size });
    }

    [GeneratedRegex(@"(?<=\d)\s*(?<unit>Divine|Chaos|Exalted)( Orbs?)?\b")]
    private static partial Regex UnitPattern();

    // Wie auf der Seite „Crafting“
    private static string Percent(double chance) => chance switch
    {
        >= 9.95 => $"{Math.Round(chance)} %",
        >= 0.1 => $"{chance.ToString("0.0", NumberText.German)} %",
        _ => "<0,1 %",
    };

    private void ShowProblem(Talk talk, UIElement asked, string label, string question, string message, bool needsLogin)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        panel.Children.Add(CreateText(message, "ErrorBrush"));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        if (needsLogin)
        {
            var login = CreateButton("Anmelden", ClaudeCode.Login);
            login.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(login);
        }
        var retry = CreateButton("Erneut versuchen", () =>
        {
            talk.Panel.Children.Remove(panel);
            talk.Panel.Children.Remove(asked);
            Ask(label, question);
        });
        talk.Retries.Add(retry);
        buttons.Children.Add(retry);
        panel.Children.Add(buttons);
        talk.Panel.Children.Add(panel);
    }

    private Border CreateQuestion(string text) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 340, Margin = new Thickness(0, 14, 0, 0),
        Padding = new Thickness(12, 7, 12, 7), CornerRadius = new CornerRadius(10, 10, 2, 10),
        Background = Find("SurfaceBrush"),
        Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
    };

    private TextBlock CreateText(string text, string brush) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 23, Margin = new Thickness(0, 12, 0, 0),
        Foreground = Find(brush),
    };

    private Button CreateButton(string text, Action click)
    {
        var button = new Button { Content = text, Style = (Style)FindResource("ActionButton") };
        button.Click += (_, _) => click();
        return button;
    }

    // Zeigt, was Claude gerade tut: erledigte Schritte, den laufenden mit Kreisel und Zeit
    private sealed class Work
    {
        private readonly ChatWindow _window;
        private readonly Talk _talk;
        private readonly StackPanel _done = new();
        private readonly TextBlock _current;
        private readonly InlineNumber _time;
        private readonly DispatcherTimer _timer;
        private readonly DateTime _start = DateTime.Now;
        private string? _doneText;

        public StackPanel Panel { get; } = new() { Margin = new Thickness(0, 12, 0, 0) };

        public Work(ChatWindow window, Talk talk)
        {
            _window = window;
            _talk = talk;
            talk.Panel.Children.Add(Panel);
            var muted = Find("MutedBrush");
            Panel.Children.Add(_done);

            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var stop = new Button { Content = "Abbrechen", Style = (Style)window.FindResource("LinkButton"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            stop.Click += (_, _) => talk.Running?.Cancel();
            DockPanel.SetDock(stop, Dock.Right);
            row.Children.Add(stop);
            _time = new InlineNumber("0:00", 15, 15) { Foreground = muted, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(_time, Dock.Right);
            row.Children.Add(_time);
            var spinner = new Spinner { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
            DockPanel.SetDock(spinner, Dock.Left);
            row.Children.Add(spinner);
            _current = new TextBlock { Text = "Startet Claude Code", Foreground = muted, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 0, 0) };
            row.Children.Add(_current);
            Panel.Children.Add(row);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, _) =>
            {
                var elapsed = DateTime.Now - _start;
                _time.Number = $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}";
            };
            _timer.Start();
        }

        public void Wait() => _current.Text = "Wartet, bis eine andere Frage fertig ist";

        public void Start() => _current.Text = "Startet Claude Code";

        public void Step(string tool, JsonElement input)
        {
            if (_doneText is not null)
                AddDone(_doneText);
            (_current.Text, _doneText) = ClaudeAnswer.Describe(tool, input);
        }

        private void AddDone(string text)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            line.Children.Add(new TextBlock { Text = "✓", Width = 16, TextAlignment = TextAlignment.Center, FontSize = 15, Foreground = Find("AccentBrush") });
            line.Children.Add(new TextBlock { Text = text, FontSize = 15, Margin = new Thickness(10, 0, 0, 0), Foreground = Find("MutedBrush"), TextWrapping = TextWrapping.Wrap });
            _done.Children.Add(line);
            if (_window._talk == _talk)
                _window.Scroller.ScrollToBottom();
        }

        public void Remove()
        {
            _timer.Stop();
            _talk.Panel.Children.Remove(Panel);
        }
    }
}
