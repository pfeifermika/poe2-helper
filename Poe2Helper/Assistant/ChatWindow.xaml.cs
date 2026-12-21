using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Poe2Helper.Kurse;

namespace Poe2Helper.Assistant;

// Gespräch mit Claude Code über das Item im Affix-Fenster.
internal sealed partial class ChatWindow : SideWindow
{
    private const string GoalLabel = "Weg zum Ziel";
    private const string ImproveLabel = "Verbessern";
    private const double FullWidth = 460;
    private const double FullHeight = 820;
    private const double SmallestWidth = 360;
    private const double SmallestHeight = 400;
    private const double ScreenMargin = 48;
    private const double IconColumn = 58;

    private readonly AppSettings _settings;
    private readonly PriceCheck _prices;
    private readonly IconStore _icons = new();
    private ClaudeSession? _session;
    private CancellationTokenSource? _running;
    private bool _itemChanged;
    private double _maxWidth = FullWidth;
    private double _maxHeight = FullHeight;

    public event Action<CraftStep>? StepChosen;

    protected override WindowOffset? SavedPosition
    {
        get => _settings.ClaudePosition;
        set => _settings.Change(() => _settings.ClaudePosition = value);
    }

    protected override bool TakesFocus => true;

    public ChatWindow(PriceCheck prices, AppSettings settings)
    {
        InitializeComponent();
        _prices = prices;
        _settings = settings;
        ShowStart();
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

    // Nach einem Orb auf demselben Item geht das Gespräch weiter
    public void ItemUpdated() => _itemChanged = true;

    // Ein anderes Item beginnt ein neues Gespräch
    public void Reset()
    {
        _itemChanged = false;
        _running?.Cancel();
        _session?.Dispose();
        _session = null;
        ShowStart();
    }

    // Beim Schließen läuft Claude Code nicht weiter
    public void StopClaude()
    {
        _running?.Cancel();
        _session?.Stop();
    }

    public void Open(System.Drawing.Rectangle game)
    {
        ShowOver(game);
        Activate();
        Input.Focus();
    }

    private void ShowStart()
    {
        Messages.Children.Clear();
        var start = new StackPanel { Margin = new Thickness(0, 40, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        start.Children.Add(CreateButton(GoalLabel, () => Ask(GoalLabel, CraftingPrompts.GoalAsk), 220));
        var improve = CreateButton(ImproveLabel, () => Ask(ImproveLabel, CraftingPrompts.ImproveAsk), 220);
        improve.Margin = new Thickness(0, 10, 0, 0);
        start.Children.Add(improve);
        Messages.Children.Add(start);
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e) =>
        Placeholder.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        Send();
    }

    private void OnSendClick(object sender, RoutedEventArgs e) => Send();

    private void Send()
    {
        var question = Input.Text.Trim();
        if (question.Length == 0 || _running is not null)
            return;
        Input.Clear();
        Ask(question, question);
    }

    private async void Ask(string label, string question)
    {
        if (_running is not null)
            return;
        if (_session is null)
            Messages.Children.Clear();
        Messages.Children.Add(CreateQuestion(label));

        var work = new Work(this);
        Messages.Children.Add(work.Panel);
        Scroller.ScrollToBottom();
        using var running = _running = new CancellationTokenSource();
        try
        {
            var state = await ClaudeCode.GetStateAsync(running.Token);
            if (state != ClaudeState.Ready)
            {
                work.Remove();
                ShowProblem(label, question, state == ClaudeState.Missing ? "Claude Code ist nicht installiert." : "Claude Code ist nicht angemeldet.",
                    state == ClaudeState.LoggedOut);
                return;
            }
            var asked = _session is not null && _itemChanged ? $"{CraftingPrompts.ItemChanged}\n{question}" : question;
            _session ??= new ClaudeSession(CraftingPrompts.ChatInstructions, ClaudeAnswer.Schema);
            var answer = await _session.AskAsync<ClaudeAnswer>(
                asked, _settings.ClaudeModel, (tool, input) => Dispatcher.Invoke(() => work.Step(tool, input)), running.Token);
            _itemChanged = false;
            work.Remove();
            ShowAnswer(answer);
        }
        catch (OperationCanceledException)
        {
            work.Remove();
            Messages.Children.Add(CreateText("Abgebrochen.", "MutedBrush"));
        }
        catch (Exception exception) when (exception is ClaudeException or IOException or Win32Exception or JsonException or InvalidOperationException)
        {
            work.Remove();
            ShowProblem(label, question, exception.Message, false);
        }
        finally
        {
            _running = null;
            Scroller.ScrollToBottom();
        }
    }

    private void ShowAnswer(ClaudeAnswer answer)
    {
        if (!string.IsNullOrWhiteSpace(answer.Text))
            Messages.Children.Add(CreateText(answer.Text.Trim(), "TextBrush"));
        var steps = answer.Steps ?? [];
        if (steps.Count == 0)
            return;

        var plan = new StackPanel { Margin = new Thickness(-10, 10, -10, 0) };
        var group = Guid.NewGuid().ToString();
        foreach (var step in steps)
            plan.Children.Add(CreateStep(step, group));
        if (!string.IsNullOrWhiteSpace(answer.Total))
        {
            var total = new Grid { Margin = new Thickness(10, 4, 10, 0) };
            total.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            total.ColumnDefinitions.Add(new ColumnDefinition());
            total.Children.Add(new TextBlock { Text = "Zusammen etwa", Foreground = (Brush)FindResource("MutedBrush") });
            var value = new TextBlock
            {
                Text = answer.Total, FontFamily = (FontFamily)FindResource("NumberFont"), TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Right, Margin = new Thickness(12, 0, 0, 0),
            };
            Grid.SetColumn(value, 1);
            total.Children.Add(value);
            plan.Children.Add(new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = (Brush)FindResource("LineBrush"),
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
        Messages.Children.Add(plan);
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
            var image = new Image { Width = 34, Height = 34, Source = _icons.Get(_prices.FindImage(item)), Margin = new Thickness(i == 0 ? 0 : -10, 0, 0, 0) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            icons.Children.Add(image);
        }
        grid.Children.Add(icons);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = step.Title, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrWhiteSpace(step.Detail))
            text.Children.Add(new TextBlock { Text = step.Detail, FontSize = 14, Foreground = (Brush)FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var numbers = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        if (step.Chance is { } chance)
        {
            numbers.Children.Add(new TextBlock
            {
                Text = $"{(chance >= 10 ? Math.Round(chance) : Math.Round(chance, 1))} %", FontSize = 21,
                FontFamily = (FontFamily)FindResource("NumberFont"), HorizontalAlignment = HorizontalAlignment.Right,
            });
        }
        if (!string.IsNullOrWhiteSpace(step.Cost))
        {
            numbers.Children.Add(new TextBlock
            {
                Text = step.Cost, FontSize = 14, Foreground = (Brush)FindResource("MutedBrush"),
                FontFamily = (FontFamily)FindResource("NumberFont"), HorizontalAlignment = HorizontalAlignment.Right,
            });
        }
        Grid.SetColumn(numbers, 2);
        grid.Children.Add(numbers);

        var button = new RadioButton { Content = grid, GroupName = group, Style = (Style)FindResource("StepButton"), IsEnabled = step.Orb is not null };
        button.Checked += (_, _) => StepChosen?.Invoke(step);
        return button;
    }

    private void ShowProblem(string label, string question, string message, bool needsLogin)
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
        buttons.Children.Add(CreateButton("Erneut versuchen", () =>
        {
            Messages.Children.Remove(panel);
            if (Messages.Children.Count > 0)
                Messages.Children.RemoveAt(Messages.Children.Count - 1);
            Ask(label, question);
        }));
        panel.Children.Add(buttons);
        Messages.Children.Add(panel);
    }

    private Border CreateQuestion(string text) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 340, Margin = new Thickness(0, 14, 0, 0),
        Padding = new Thickness(12, 7, 12, 7), CornerRadius = new CornerRadius(10, 10, 2, 10),
        Background = (Brush)FindResource("SurfaceBrush"),
        Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
    };

    private TextBlock CreateText(string text, string brush) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, LineHeight = 23, Margin = new Thickness(0, 12, 0, 0),
        Foreground = (Brush)FindResource(brush),
    };

    private Button CreateButton(string text, Action click, double width = double.NaN)
    {
        var button = new Button { Content = text, Width = width, Style = (Style)FindResource("ActionButton") };
        button.Click += (_, _) => click();
        return button;
    }

    private void OnStopClick() => _running?.Cancel();

    // Zeigt, was Claude gerade tut: erledigte Schritte, den laufenden mit Kreisel und Zeit
    private sealed class Work
    {
        private readonly ChatWindow _window;
        private readonly StackPanel _done = new();
        private readonly TextBlock _current;
        private readonly TextBlock _time;
        private readonly DispatcherTimer _timer;
        private readonly DateTime _start = DateTime.Now;
        private string? _doneText;

        public StackPanel Panel { get; } = new() { Margin = new Thickness(0, 12, 0, 0) };

        public Work(ChatWindow window)
        {
            _window = window;
            var muted = (Brush)window.FindResource("MutedBrush");
            Panel.Children.Add(_done);

            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            var stop = new TextBlock { Text = "Abbrechen", Foreground = muted, FontSize = 15, Cursor = Cursors.Hand, TextDecorations = TextDecorations.Underline, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            stop.MouseLeftButtonUp += (_, _) => window.OnStopClick();
            DockPanel.SetDock(stop, Dock.Right);
            row.Children.Add(stop);
            _time = new TextBlock { Text = "0:00", Foreground = muted, FontSize = 15, FontFamily = (FontFamily)window.FindResource("NumberFont"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(_time, Dock.Right);
            row.Children.Add(_time);
            var spinner = CreateSpinner(window);
            DockPanel.SetDock(spinner, Dock.Left);
            row.Children.Add(spinner);
            _current = new TextBlock { Text = "Startet Claude Code", Foreground = muted, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 0, 0, 0) };
            row.Children.Add(_current);
            Panel.Children.Add(row);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, _) =>
            {
                var elapsed = DateTime.Now - _start;
                _time.Text = $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}";
            };
            _timer.Start();
        }

        public void Step(string tool, JsonElement input)
        {
            if (_doneText is not null)
                AddDone(_doneText);
            (_current.Text, _doneText) = ClaudeAnswer.Describe(tool, input);
        }

        private void AddDone(string text)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            line.Children.Add(new TextBlock { Text = "✓", Width = 16, TextAlignment = TextAlignment.Center, FontSize = 15, Foreground = (Brush)_window.FindResource("AccentBrush") });
            line.Children.Add(new TextBlock { Text = text, FontSize = 15, Margin = new Thickness(10, 0, 0, 0), Foreground = (Brush)_window.FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap });
            _done.Children.Add(line);
            _window.Scroller.ScrollToBottom();
        }

        public void Remove()
        {
            _timer.Stop();
            _window.Messages.Children.Remove(Panel);
        }

        private static FrameworkElement CreateSpinner(ChatWindow window)
        {
            var ring = new Grid
            {
                Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0),
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(),
            };
            ring.Children.Add(new Ellipse { StrokeThickness = 2, Stroke = (Brush)window.FindResource("LineBrush") });
            ring.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M8,1 A7,7 0 0 1 15,8"), StrokeThickness = 2,
                Stroke = (Brush)window.FindResource("AccentBrush"), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            });
            if (SystemParameters.ClientAreaAnimation)
            {
                var turn = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.8)) { RepeatBehavior = RepeatBehavior.Forever };
                ring.RenderTransform.BeginAnimation(RotateTransform.AngleProperty, turn);
            }
            return ring;
        }
    }
}
