using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Poe2Helper;

// Zeigt einmal je Spielstart kurz, dass die App da ist.
internal sealed class StartOverlay : MirrorOverlay
{
    private const double TopPart = 0.05;

    // Geschätzt, direkt nach dem Öffnen ändert das Spiel sein Fenster vielleicht noch
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ShownTime = TimeSpan.FromSeconds(1.9);
    private static readonly TimeSpan KeysTime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TakenTime = TimeSpan.FromSeconds(3);

    private readonly AppSettings _settings;
    private readonly Func<IEnumerable<IKeySetting>> _findKeys;
    private readonly Func<IReadOnlyList<KeyCombo>> _findTaken;
    private readonly DispatcherTimer _start = new() { Interval = StartDelay };
    private readonly DispatcherTimer _end = new();
    private uint? _greeted;
    private bool _hasKeys;

    public OnOffSetting OnOff { get; }

    // Bis der Mirror vom Start der App weg ist
    public bool IsPaused { get; set; } = true;

    // findKeys: was beim allerersten Mal dabeisteht, findTaken: Tasten, die ein anderes Programm hat
    public StartOverlay(AppSettings settings, Func<IEnumerable<IKeySetting>> findKeys, Func<IReadOnlyList<KeyCombo>> findTaken)
    {
        _settings = settings;
        _findKeys = findKeys;
        _findTaken = findTaken;
        OnOff = new OnOffSetting(settings.IsStartHintOn, isOn => settings.Change(() => settings.IsStartHintOn = isOn));
        _start.Tick += (_, _) => Greet();
        _end.Tick += (_, _) => Leave();
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale) =>
        new((int)(game.Width - Width * scale) / 2, (int)(game.Height * TopPart - MirrorBody.ShadeY * scale));

    public void SetInGame(bool isInGame)
    {
        if (!isInGame)
            Stop();
        else if (GameWindow.FindProcess() is { } process && process != _greeted)
            _start.Start();
    }

    private void Greet()
    {
        if (IsPaused || GameWindow.FindActive() is not { } game || GameWindow.FindProcess() is not { } process)
            return;
        _start.Stop();
        _greeted = process;

        var taken = _findTaken();
        // Eine belegte Taste erfährt man sonst nirgends
        if (!OnOff.IsOn && taken.Count == 0)
            return;
        _hasKeys = OnOff.IsOn && !_settings.HasSeenKeys;
        Content = CreateBody(_hasKeys ? _findKeys().Where(key => !taken.Contains(key.Combo)) : [], taken);
        ShowOver(game);
        _end.Interval = ShownTime + (_hasKeys ? KeysTime : TimeSpan.Zero) + (taken.Count > 0 ? TakenTime : TimeSpan.Zero);
        _end.Start();
    }

    private void Leave()
    {
        _end.Stop();
        Vanish(() =>
        {
            if (_hasKeys)
                _settings.Change(() => _settings.HasSeenKeys = true);
        });
    }

    protected override void Stop()
    {
        _start.Stop();
        _end.Stop();
        base.Stop();
    }

    private MirrorBody CreateBody(IEnumerable<IKeySetting> keys, IReadOnlyList<KeyCombo> taken)
    {
        var body = new MirrorBody();
        body.Shine(0.45);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var key in keys)
            row.Children.Add(CreateKey(key));
        if (row.Children.Count > 0)
            body.Add(row, 0.9);
        if (taken.Count > 0)
        {
            body.Add(new TextBlock
            {
                Text = $"{string.Join(" und ", taken)} {(taken.Count == 1 ? "ist" : "sind")} belegt",
                Foreground = (Brush)FindResource("ErrorBrush"), Margin = new Thickness(0, 6, 0, 0),
            }, 0.9);
        }
        return body;
    }

    private StackPanel CreateKey(IKeySetting key) => new()
    {
        Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 14, 0),
        Children =
        {
            new Border
            {
                Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 9, 0), CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1), BorderBrush = Foreground, VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(0x99, 0x14, 0x16, 0x18)),
                Child = new TextBlock { Text = key.Combo.ToString(), FontSize = 16, FontFamily = (FontFamily)FindResource("NumberFont") },
            },
            new TextBlock { Text = key.Name, VerticalAlignment = VerticalAlignment.Center },
        },
    };
}
