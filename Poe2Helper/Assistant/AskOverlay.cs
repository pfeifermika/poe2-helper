using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Poe2Helper.Affixes;
using Poe2Helper.Kurse;

namespace Poe2Helper.Assistant;

// Zeigt oben im Spiel, wie weit Claude mit seinen Antworten ist. Klicks gehen durch ans Spiel.
internal sealed class AskOverlay : SideWindow
{
    // Unter dem Lebensbalken des Bosses, geschätzt
    private const double TopPart = 0.07;
    // Platz über den Kreisen zum Hereinrutschen
    private const double RowTop = 14;
    private const double CatchUp = 0.25;

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(10);
    // So lange bleibt eine Antwort offen, bevor die nächste drankommt
    private static readonly TimeSpan TurnTime = TimeSpan.FromSeconds(3);

    private readonly Func<ItemNotes, bool> _isInChat;
    private readonly IconStore _icons = new();
    private readonly List<AskBadge> _badges = [];
    private readonly StackPanel _row = new()
    {
        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, RowTop, 0, 0),
    };
    private readonly DispatcherTimer _timer = new() { Interval = Interval };
    private System.Drawing.Rectangle? _game;
    private bool _isShown;
    private AskBadge? _open;
    private DateTime _openedAt;
    private DateTime? _leftAt;
    // null, solange die Anzeige noch keinen Platz hat
    private double? _top;

    // Das Item, dessen Antwort gerade aufgeklappt ist
    public ItemNotes? Finished => _isShown && _open is { IsShown: true, Progress.IsFinished: true } ? _open.Progress.Notes : null;

    protected override WindowOffset? SavedPosition
    {
        get => null;
        set { }
    }

    protected override bool IsClickThrough => true;

    // isInChat: ob das Claude-Fenster diese Frage schon zeigt
    public AskOverlay(Func<ItemNotes, bool> isInChat)
    {
        _isInChat = isInChat;
        Title = "Claude";
        Width = 820;
        Height = 90;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        FontFamily = (FontFamily)FindResource("TextFont");
        FontSize = 18;
        Foreground = (Brush)FindResource("TextBrush");
        Content = _row;
        _timer.Tick += (_, _) => Update();
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale) =>
        new((int)(game.Width - Width * scale) / 2, (int)(game.Height * TopPart));

    // key: die Taste, die die Antwort öffnet
    public void Add(AskProgress progress, string name, string? picture, string key)
    {
        foreach (var old in _badges.Where(badge => badge.Progress.Notes == progress.Notes && !badge.IsLeaving))
            old.Leave(() => Remove(old));
        var badge = new AskBadge(progress, name, _icons.Get(picture), key);
        _badges.Add(badge);
        _row.Children.Add(badge);
        Update();
        _timer.Start();
    }

    // null, wenn das Spiel nicht vorne ist
    public void SetGame(System.Drawing.Rectangle? game)
    {
        if (_game == game)
            return;
        if (game is null)
            _leftAt = DateTime.UtcNow;
        else if (_leftAt is { } left)
            Postpone(DateTime.UtcNow - left);
        _game = game;
        _isShown = false;
        Update();
    }

    // Außerhalb des Spiels läuft keine Antwort ab
    private void Postpone(TimeSpan away)
    {
        _leftAt = null;
        _openedAt += away;
        foreach (var badge in _badges)
            badge.EndsAt += away;
    }

    private void Update()
    {
        if (_game is null)
        {
            SetShown(false);
            return;
        }
        // Erst das Fenster, sonst fehlt der Anfang der ersten Bewegung
        SetShown(_badges.Count > 0);
        if (_badges.Count == 0)
        {
            _timer.Stop();
            return;
        }

        MoveAway(_game.Value);

        var now = DateTime.UtcNow;
        foreach (var badge in _badges.Where(badge => !badge.IsLeaving))
        {
            var isInChat = _isInChat(badge.Progress.Notes);
            if (badge.Progress.State == AskState.Stopped || badge.Progress.IsFinished && isInChat || now > badge.EndsAt)
                badge.Leave(() => Remove(badge));
            else
                badge.SetShown(!isInChat);
        }

        _open = FindOpen(now);
        if (_open is { Progress.IsFinished: true, EndsAt: null })
        {
            _open.EndsAt = now + AnswerTime;
            _openedAt = now;
        }
        foreach (var badge in _badges)
            badge.Refresh(badge == _open);
    }

    // Nur die Reihe, der Rest des Fensters ist leer
    protected override System.Drawing.Rectangle ScreenArea()
    {
        var window = base.ScreenArea();
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var width = (int)(_row.ActualWidth * scale);
        return new System.Drawing.Rectangle(
            window.Left + (window.Width - width) / 2, window.Top + (int)(RowTop * scale), width, (int)(_row.ActualHeight * scale));
    }

    // Liegt dort ein Fenster der App, rückt die Anzeige darüber
    private void MoveAway(System.Drawing.Rectangle game)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var usual = game.Top + (int)(game.Height * TopPart);
        var area = ScreenArea();
        area.Y = usual + (int)(RowTop * scale);
        var covered = AreasOver(area, this);
        var wanted = covered.Count == 0 ? usual : Math.Max(game.Top, covered.Min(window => window.Top) - (int)(Height * scale));
        if (_top is { } top && Math.Abs(wanted - top) < 1)
            return;
        _top = _top + (wanted - _top) * CatchUp ?? wanted;
        Place(game.Left + (int)(game.Width - Width * scale) / 2, (int)Math.Round(_top.Value));
    }

    // Antworten kommen der Reihe nach dran. Ohne Antwort bleibt eine laufende Frage offen, bis sie weg ist.
    private AskBadge? FindOpen(DateTime now)
    {
        var shown = _badges.Where(badge => badge.IsShown).ToList();
        var current = _open is { IsShown: true } ? _open : null;
        if (current is { Progress.IsFinished: true, EndsAt: not null } && now - _openedAt < TurnTime)
            return current;
        return shown.Where(badge => badge is { Progress.IsFinished: true, EndsAt: null }).MinBy(badge => badge.Progress.FinishedAt)
            ?? current
            ?? shown.Where(badge => badge.Progress.IsFinished).MaxBy(badge => badge.EndsAt)
            ?? shown.FirstOrDefault();
    }

    // Nur bei einer Änderung, sonst käme das Fenster zurück, während die App den Bildschirm liest
    private void SetShown(bool isShown)
    {
        if (_isShown == isShown && (isShown || !IsVisible))
            return;
        _isShown = isShown;
        if (isShown && _game is { } game)
        {
            ShowOver(game);
            _top = null;
        }
        else
        {
            Hide();
        }
    }

    private void Remove(AskBadge badge)
    {
        _badges.Remove(badge);
        _row.Children.Remove(badge);
    }
}
