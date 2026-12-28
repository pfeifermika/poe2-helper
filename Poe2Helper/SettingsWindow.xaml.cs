using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Poe2Helper.Assistant;
using Poe2Helper.Buffs;
using Poe2Helper.Kurse;
using Poe2Helper.Temple;

namespace Poe2Helper;

internal sealed partial class SettingsWindow : Window
{
    private static readonly Duration ProgressStep = TimeSpan.FromMilliseconds(150);

    private sealed record ModelOption(string Name, string? Value);

    private static readonly ModelOption[] Models =
        [new("Standard", null), new("Sonnet", "sonnet"), new("Opus", "opus"), new("Opus 5.6", "claude-opus-5-6"), new("Haiku", "haiku")];
    private readonly AppSettings _settings;
    private readonly RateService _rates;
    private readonly BuffTimer _buffs;
    private readonly AppUpdates _updates;
    private readonly List<HotkeyRow> _keys;
    private readonly HotkeyRow _checkRow;
    private HotkeyRow? _recording;
    private bool _isShowingLeagues;
    private bool _isOverGame;
    private ClaudeState? _claude;
    private bool _isCheckingClaude;

    public SettingsWindow(
        AppSettings settings, RateService rates, CheckKey checkKey, OnOffSetting itemCheck, OnOffSetting well, OnOffSetting expedition, TempleCheck temple,
        HotkeySetting overlayKey, OnOffSetting crafting, OnOffSetting filter, HotkeySetting rateKey, IEnumerable<HotkeySetting> hotkeys,
        BuffTimer buffs, OnOffSetting startHint, AppUpdates updates)
    {
        InitializeComponent();
        _settings = settings;
        _rates = rates;
        _buffs = buffs;
        _updates = updates;
        var hotkeyRows = hotkeys.Select(hotkey => new HotkeyRow(hotkey)).ToList();
        var buffRow = new HotkeyRow(buffs.Key) { IsSub = true };
        var rateRow = new HotkeyRow(rateKey, "Öffnen");
        _checkRow = new HotkeyRow(checkKey) { HasSwitchGap = true };
        var overlayRow = new HotkeyRow(overlayKey) { HasSwitchGap = true };
        _keys = [rateRow, _checkRow, overlayRow, .. hotkeyRows, buffRow];
        RateKey.Content = rateRow;
        CheckKeyRow.Content = _checkRow;
        Switches.ItemsSource = new[]
        {
            new SwitchRow("Preise", itemCheck, IsSub: true),
            new SwitchRow("Well of Souls", well, IsSub: true),
            new SwitchRow("Expedition", expedition, IsSub: true),
            new SwitchRow("Vaal Temple", temple.OnOff, IsSub: true),
        };
        OverlayKeyRow.Content = overlayRow;
        Pages.ItemsSource = new[]
        {
            new SwitchRow("Crafting", crafting, IsSub: true),
            new SwitchRow("Filter", filter, IsSub: true),
        };
        TempleChoices.ItemsSource = new[]
        {
            new SwitchRow("Transcendent Progress", temple.Progress),
            new SwitchRow("Alle 36 Atlaspunkte", temple.AllPoints),
        };
        Hotkeys.ItemsSource = hotkeyRows;
        BuffKey.Content = buffRow;
        BuffChoice.IsChecked = buffs.OnOff.IsOn;
        AutostartChoice.IsChecked = Autostart.IsEnabled;
        StartHint.Content = new SwitchRow("Hinweis beim Spielstart", startHint);
        VersionText.Text = $"Version {AppUpdates.Version}";
        UpdateArea.Visibility = updates.IsAvailable ? Visibility.Visible : Visibility.Collapsed;
        _updates.Changed += ShowUpdate;
        ShowUpdate();
        _rates.Changed += ShowLeagues;
        ShowLeagues();
        ClaudeModelChoice.ItemsSource = Models;
        ClaudeModelChoice.SelectedItem = Models.FirstOrDefault(option => option.Value == settings.ClaudeModel) ?? Models[0];
        ShowClaude();
        // Nach der Anmeldung im eigenen Fenster kommt man hierher zurück
        Activated += (_, _) => CheckClaude();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
                CheckClaude();
        };
        Loaded += (_, _) => KeepOnScreen();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Close, (_, _) => Close()));
    }

    // Läuft das Spiel, liegt das Fenster darüber, sonst mitten auf dem Bildschirm
    public void Open()
    {
        var game = GameWindow.Find();
        if (!IsVisible || _isOverGame != game is not null)
            CenterOver(game ?? System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea);
        _isOverGame = game is not null;
        Show();
        // Nach einem Start darf sich die App nicht immer selbst aktivieren und läge sonst hinter anderen Fenstern
        Topmost = true;
        Topmost = _isOverGame;
        Activate();
    }

    public bool IsOverGame(IntPtr window) => _isOverGame && window == new WindowInteropHelper(this).Handle;

    // Über dem Spiel verschwindet das Fenster, solange ein anderes Programm vorne ist
    public void SetInGame(bool isInGame)
    {
        if (!_isOverGame)
            return;
        if (isInGame)
            Show();
        else
            Hide();
    }

    private void CenterOver(System.Drawing.Rectangle area)
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        // Erst auf den Bildschirm setzen, damit dessen Skalierung gilt
        WindowPosition.Move(handle, area.Left, area.Top);
        LimitHeight();
        var dpi = VisualTreeHelper.GetDpi(this);
        WindowPosition.Move(
            handle,
            area.Left + (int)((area.Width - Width * dpi.DpiScaleX) / 2),
            area.Top + (int)((area.Height - Math.Min(Height, MaxHeight) * dpi.DpiScaleY) / 2));
    }

    private void ShowClaude()
    {
        ClaudeReady.Visibility = _claude == ClaudeState.Ready ? Visibility.Visible : Visibility.Collapsed;
        ClaudeAction.Visibility = _claude is ClaudeState.Missing or ClaudeState.LoggedOut ? Visibility.Visible : Visibility.Collapsed;
        ClaudeAction.Content = _claude == ClaudeState.Missing ? "Installieren" : "Anmelden";
        ClaudeOptions.Visibility = _claude is ClaudeState.Ready or ClaudeState.LoggedOut ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void CheckClaude()
    {
        if (_isCheckingClaude)
            return;
        _isCheckingClaude = true;
        try
        {
            _claude = await ClaudeCode.GetStateAsync();
            ShowClaude();
            ClaudeChatChoice.IsEnabled = false;
            ClaudeChatChoice.IsChecked = _claude != ClaudeState.Missing && await ClaudeCode.IsRegisteredAsync();
        }
        catch (Exception e) when (e is ClaudeException or IOException or Win32Exception or InvalidOperationException)
        {
            // Eine Prüfung ohne Ergebnis sagt nichts, der letzte Stand bleibt
        }
        finally
        {
            ClaudeChatChoice.IsEnabled = true;
            _isCheckingClaude = false;
        }
    }

    private void OnClaudeActionClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_claude == ClaudeState.Missing)
                Process.Start(new ProcessStartInfo(ClaudeCode.InstallUrl) { UseShellExecute = true });
            else
                ClaudeCode.Login();
        }
        catch (Win32Exception)
        {
            // Windows konnte nichts öffnen, ein neuer Klick versucht es wieder
        }
    }

    private async void OnClaudeChatClick(object sender, RoutedEventArgs e)
    {
        ClaudeChatChoice.IsEnabled = false;
        try
        {
            await ClaudeCode.SetRegisteredAsync(ClaudeChatChoice.IsChecked == true);
            ClaudeChatChoice.IsChecked = await ClaudeCode.IsRegisteredAsync();
        }
        catch (Exception error) when (error is ClaudeException or IOException or Win32Exception or InvalidOperationException)
        {
            ClaudeChatChoice.IsChecked = false;
        }
        ClaudeChatChoice.IsEnabled = true;
    }

    private void OnClaudeModelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (ClaudeModelChoice.SelectedItem is ModelOption option && option.Value != _settings.ClaudeModel)
            _settings.Change(() => _settings.ClaudeModel = option.Value);
    }

    private void ShowLeagues()
    {
        _isShowingLeagues = true;
        var leagues = _rates.Catalog.Leagues;
        LeagueChoice.ItemsSource = leagues;
        LeagueChoice.SelectedItem = leagues.FirstOrDefault(league => league.Name == _rates.League);
        LeagueRow.Visibility = leagues.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _isShowingLeagues = false;
    }

    private void OnLeagueSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_isShowingLeagues && LeagueChoice.SelectedItem is League league)
            _rates.SelectLeague(league.IsCurrent ? null : league.Name);
    }

    private void ShowUpdate()
    {
        UpdateText.Text = _updates.ActionText;
        UpdateButton.IsEnabled = !_updates.IsBusy;
        UpdateSpinner.Visibility = _updates.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgress.BeginAnimation(WidthProperty, _updates.Progress is { } percent
            ? new DoubleAnimation(UpdateButton.Width * percent / 100, ProgressStep)
            : null);
        if (_updates.IsReady)
        {
            UpdateButton.Background = (Brush)FindResource("AccentBrush");
            UpdateButton.BorderBrush = (Brush)FindResource("AccentBrush");
            UpdateButton.Foreground = (Brush)FindResource("BackgroundBrush");
        }
    }

    private async void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        if (await _updates.RunAsync() is { } message)
            VersionText.Text = message;
    }

    private void OnAutostartClick(object sender, RoutedEventArgs e) => Autostart.IsEnabled = AutostartChoice.IsChecked == true;

    private void OnBuffClick(object sender, RoutedEventArgs e)
    {
        _buffs.OnOff.Set(BuffChoice.IsChecked == true);
        SetBuffMoving(false);
    }

    private void OnBuffPositionClick(object sender, RoutedEventArgs e) => SetBuffMoving(BuffPosition.IsChecked == true);

    private void SetBuffMoving(bool isMoving)
    {
        BuffPosition.IsChecked = isMoving;
        BuffPosition.Content = isMoving ? "Fertig" : "Verschieben";
        _buffs.SetMoving(isMoving);
    }

    private void OnHotkeyClick(object sender, RoutedEventArgs e)
    {
        StopRecording();
        _recording = (HotkeyRow)((Button)sender).DataContext;
        _recording.Show(isRecording: true);
    }

    private void StopRecording()
    {
        _recording?.Show(isRecording: false);
        _recording = null;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_recording is null || key == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt)
            return;

        e.Handled = true;
        if (e.IsRepeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.DeadCharProcessed or Key.ImeProcessed or Key.None)
            return;

        var problem = key == Key.Escape ? null : Change(_recording, new KeyCombo(Keyboard.Modifiers, key));
        if (problem is null)
            StopRecording();
        else
            _recording.Show(isRecording: true, problem);
    }

    // Gibt zurück, warum die Tasten nicht gehen
    private string? Change(HotkeyRow row, KeyCombo combo)
    {
        if (row.Setting.IsGameKey)
        {
            if (combo.Modifiers != ModifierKeys.None)
                return "Bitte nur eine einzelne Taste.";
        }
        else if (combo.Modifiers is ModifierKeys.None or ModifierKeys.Shift && combo.Key is not (>= Key.F1 and <= Key.F24))
        {
            return "Bitte mit Strg oder Alt kombinieren.";
        }
        if (combo == CheckKey.GameCopy && row != _checkRow)
            return $"{combo} gehört zum Kopieren im Spiel.";
        if (_keys.Find(other => other != row && other.Setting.Combo == combo) is { } owner)
            return $"{combo} gehört schon zu {owner.Name}.";
        if (!row.Setting.TryChange(combo))
            return $"{combo} ist schon belegt.";
        return null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
            Close();
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        StopRecording();
        base.OnPreviewMouseDown(e);
    }

    // Ohne Rahmen von Windows lässt sich das Fenster an jeder freien Stelle ziehen
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!e.Handled && e.ButtonState == MouseButtonState.Pressed)
            DragMove();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        StopRecording();
    }

    // Ein geschlossenes Auswahlfeld würde beim Scrollen seine Auswahl wechseln
    private void OnChoiceWheel(object sender, MouseWheelEventArgs e)
    {
        var choice = (ComboBox)sender;
        if (choice.IsDropDownOpen)
            return;
        e.Handled = true;
        ((UIElement)choice.Parent).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    // Platz auf dem Bildschirm des Fensters, in der Einheit von Top und Height
    private (double Top, double Height) WorkArea()
    {
        var area = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).WorkingArea;
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        return (area.Top / scale, area.Height / scale);
    }

    private void LimitHeight() => MaxHeight = WorkArea().Height;

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        LimitHeight();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        LimitHeight();
    }

    private void KeepOnScreen()
    {
        var area = WorkArea();
        Top = Math.Max(area.Top, Math.Min(Top, area.Top + area.Height - ActualHeight));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        LimitHeight();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_isOverGame && IsActive)
            GameWindow.Activate();
    }

    protected override void OnClosed(EventArgs e)
    {
        _updates.Changed -= ShowUpdate;
        _rates.Changed -= ShowLeagues;
        _buffs.SetMoving(false);
        base.OnClosed(e);
    }
}

// IsSub: gehört zur Zeile darüber
internal sealed record SwitchRow(string Name, OnOffSetting Setting, bool IsSub = false)
{
    public bool IsOn
    {
        get => Setting.IsOn;
        set => Setting.Set(value);
    }
}

internal sealed class HotkeyRow(IKeySetting setting, string? title = null) : INotifyPropertyChanged
{
    private bool _isRecording;

    public event PropertyChangedEventHandler? PropertyChanged;

    public IKeySetting Setting => setting;
    public string Name => setting.Name;
    public string Title => title ?? Name;
    public string Text => _isRecording ? "Tasten drücken" : setting.Combo.ToString();
    public string Label => $"{Name}: {Text}";
    public string Problem { get; private set; } = "";
    public bool IsSub { get; init; }
    // Ohne Schalter, aber bündig mit den Tasten darunter
    public bool HasSwitchGap { get; init; }
    public Visibility SwitchVisibility =>
        setting.OnOff is not null ? Visibility.Visible : HasSwitchGap ? Visibility.Hidden : Visibility.Collapsed;

    public bool IsOn
    {
        get => setting.OnOff?.IsOn ?? true;
        set
        {
            setting.OnOff?.Set(value);
            // Die Tasten kann inzwischen ein anderes Programm belegt haben
            var isFree = !value || setting.TryChange(setting.Combo);
            Show(isRecording: false, isFree ? "" : $"{setting.Combo} ist schon belegt.");
        }
    }

    public void Show(bool isRecording, string problem = "")
    {
        _isRecording = isRecording;
        Problem = problem;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
