using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Poe2Helper.Buffs;
using Poe2Helper.Kurse;

namespace Poe2Helper;

internal sealed partial class SettingsWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    private static readonly Duration ProgressStep = TimeSpan.FromMilliseconds(150);
    private readonly RateService _rates;
    private readonly BuffTimer _buffs;
    private readonly AppUpdates _updates;
    private readonly List<HotkeyRow> _keys;
    private readonly HotkeyRow _checkRow;
    private readonly OnOffSetting[] _checks;
    private HotkeyRow? _recording;
    private bool _isShowingLeagues;

    public SettingsWindow(
        RateService rates, CheckKey checkKey, OnOffSetting itemCheck, OnOffSetting affixes, OnOffSetting well, OnOffSetting expedition,
        HotkeySetting rateKey, IEnumerable<HotkeySetting> hotkeys, BuffTimer buffs, AppUpdates updates)
    {
        InitializeComponent();
        _rates = rates;
        _buffs = buffs;
        _updates = updates;
        _checks = [itemCheck, affixes, well, expedition];
        var hotkeyRows = hotkeys.Select(hotkey => new HotkeyRow(hotkey)).ToList();
        var buffRow = new HotkeyRow(buffs.Key);
        var rateRow = new HotkeyRow(rateKey, "Öffnen");
        _checkRow = new HotkeyRow(checkKey);
        _keys = [rateRow, _checkRow, .. hotkeyRows, buffRow];
        RateKey.Content = rateRow;
        CheckKeyRow.Content = _checkRow;
        ShowSwitches();
        Hotkeys.ItemsSource = hotkeyRows;
        BuffKey.Content = buffRow;
        BuffChoice.IsChecked = buffs.OnOff.IsOn;
        AutostartChoice.IsChecked = Autostart.IsEnabled;
        VersionText.Text = $"Version {AppUpdates.Version}";
        UpdateArea.Visibility = updates.IsAvailable ? Visibility.Visible : Visibility.Collapsed;
        _updates.Changed += ShowUpdate;
        ShowUpdate();
        _rates.Changed += ShowLeagues;
        ShowLeagues();
    }

    private void ShowSwitches()
    {
        var key = _checkRow.Setting.Combo.ToString();
        Switches.ItemsSource = new[]
        {
            new SwitchRow("Item-Check", key, _checks[0]),
            new SwitchRow("Affixe", key, _checks[1]),
            new SwitchRow("Well of Souls", key, _checks[2]),
            new SwitchRow("Expedition", key, _checks[3]),
        };
    }

    private void ShowLeagues()
    {
        _isShowingLeagues = true;
        var leagues = _rates.Catalog.Leagues;
        LeagueChoice.ItemsSource = leagues;
        LeagueChoice.SelectedItem = leagues.FirstOrDefault(league => league.Name == _rates.League);
        LeagueChoice.IsEnabled = leagues.Count > 0;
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

    public void ShowMessage(string message) => VersionText.Text = message;

    private async void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        if (await _updates.RunAsync() is { } message)
            ShowMessage(message);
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
        if (row == _checkRow)
            ShowSwitches();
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

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        StopRecording();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var isDark = 1;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref isDark, sizeof(int));
    }

    protected override void OnClosed(EventArgs e)
    {
        _updates.Changed -= ShowUpdate;
        _rates.Changed -= ShowLeagues;
        _buffs.SetMoving(false);
        base.OnClosed(e);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}

// Ein Helfer mit fester Taste
internal sealed record SwitchRow(string Name, string Key, OnOffSetting Setting)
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
    public Visibility SwitchVisibility => setting.OnOff is null ? Visibility.Collapsed : Visibility.Visible;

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
