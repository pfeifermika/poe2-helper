using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Poe2Helper.Assistant;

namespace Poe2Helper.Kurse;

internal sealed partial class RateWindow : Window
{
    private const double FullHeight = 840;
    private const double RowHeight = 46;
    private const double ScrollBarWidth = 10;
    private const double MaxRowsHeight = 460;
    // Alles außer der Liste
    private const double FixedHeight = 320;
    private const double SmallestOther = 0.1;
    private const double DragDistance = 6;
    private const int HiddenDistance = 2000;

    private readonly RateService _service;
    private readonly AppSettings _settings;
    private readonly IconStore _icons = new();
    private readonly ObservableCollection<FavoriteView> _favorites = [];

    private ItemList? _items;
    private Query? _query;
    private ObservableCollection<object> _rows = [];
    private ExchangeItem? _selected;
    private Favorite? _starred;
    private double _maxRowsHeight = MaxRowsHeight;
    private int _firstVisible;
    private bool _showAll;
    private IntPtr _previousWindow;
    private FavoriteView? _pressed;
    private Point _pressedAt;
    private bool _dragging;

    public event Action? SettingsRequested;
    public event Action? AskRequested;

    public RateWindow(RateService service, AppSettings settings)
    {
        InitializeComponent();
        _service = service;
        _settings = settings;
        Favorites.ItemsSource = _favorites;
        _service.Changed += Reload;
        Reload();
    }

    // Das erste Anzeigen dauert rund eine halbe Sekunde, jedes weitere 20 ms (gemessen)
    public void Prepare()
    {
        var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
        WindowPosition.Move(new WindowInteropHelper(this).EnsureHandle(), screen.Right + HiddenDistance, screen.Top);
        Show();
        Hide();
    }

    public void Toggle()
    {
        if (IsVisible)
            CloseOverlay();
        else
            OpenOverlay();
    }

    private void OpenOverlay()
    {
        _previousWindow = GetForegroundWindow();
        _selected = null;
        _showAll = false;
        Input.Clear();
        AskButton.Visibility = VisibleIf(ClaudeCode.Find() is not null);
        CenterOnScreenOf(_previousWindow);
        ShowItems(scrollToTop: true);
        Show();
        Activate();
        Input.Focus();
    }

    public void ShowTalk(TalkState state)
    {
        TalkMark.Visibility = VisibleIf(state.HasMark());
        AskLabel.Text = state.Label();
    }

    private void CloseOverlay()
    {
        var wasActive = IsActive;
        Hide();
        if (wasActive && _previousWindow != IntPtr.Zero)
            SetForegroundWindow(_previousWindow);
    }

    private void CenterOnScreenOf(IntPtr window)
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        var screen = System.Windows.Forms.Screen.FromHandle(window).Bounds;

        // Erst auf den Bildschirm setzen, damit dessen Skalierung gilt
        MoveTo(screen.Left, screen.Top);
        var dpi = VisualTreeHelper.GetDpi(this);
        var height = Math.Min(FullHeight, screen.Height / dpi.DpiScaleY);
        _maxRowsHeight = Math.Clamp(height - FixedHeight, RowHeight, MaxRowsHeight);
        // Das Fenster wächst nach unten, die Suchzeile bleibt an ihrem Platz
        MoveTo(
            screen.Left + (int)((screen.Width - Width * dpi.DpiScaleX) / 2),
            screen.Top + (int)((screen.Height - height * dpi.DpiScaleY) / 2));

        void MoveTo(int x, int y) => WindowPosition.Move(handle, x, y);
    }

    private void Reload()
    {
        _items = _service.Rates is { } rates ? new ItemList(rates, _service.Catalog, _service.Uniques?.Prices) : null;
        ShowFavorites();
        ShowItems(scrollToTop: false);
        ShowStatus();
    }

    private void ShowFavorites()
    {
        if (_dragging)
            return;

        _favorites.Clear();
        foreach (var favorite in _settings.Favorites)
        {
            if (_items?.Find(favorite.From) is { } from && _items.Find(favorite.To) is { } to)
            {
                var (fromNumber, toNumber) = Ratio(_items.Rate(from, to));
                _favorites.Add(new FavoriteView(favorite, $"{from.Name} in {to.Name}",
                    CreateAmount(fromNumber, from), CreateAmount(toNumber, to)));
            }
        }
        NoFavorites.Visibility = _items is not null && _favorites.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Die kleinere Seite ist immer 1
    private static (string From, string To) Ratio(double rate) =>
        rate >= 1 ? ("1", NumberText.Rate(rate)) : (NumberText.Rate(1 / rate), "1");

    private void ShowItems(bool scrollToTop)
    {
        var searching = Input.Text.Trim().Length > 0;
        var queries = _items?.Parse(Input.Text) ?? [];
        var unknown = queries.FirstOrDefault(q => q.Matches.Count == 0);
        _query = queries.Count == 1 && unknown is null ? queries[0] : null;
        // Nach neuen Kursen ist dasselbe Item ein neues Objekt
        _selected = _query?.Matches.FirstOrDefault(i => i.Id == _selected?.Id) ?? _query?.Matches[0];

        var listsAll = _showAll && !searching;
        if (_query is { } query)
            _rows = new ObservableCollection<object>(query.Matches.Where(i => i != _selected).Select(i => CreateRow(i, query)));
        else
            _rows = listsAll ? new ObservableCollection<object>(AllRows()) : [];

        var fits = !listsAll && _rows.Count * RowHeight <= _maxRowsHeight;
        Rows.ItemsSource = _rows;
        Rows.Height = fits ? double.NaN : _maxRowsHeight;
        Rows.Padding = new Thickness(0, 0, fits ? ScrollBarWidth : 0, 0);
        ScrollViewer.SetVerticalScrollBarVisibility(Rows, fits ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Visible);
        if (scrollToTop && _rows.Count > 0)
        {
            _firstVisible = 0;
            ScrollToTop();
        }

        Placeholder.Visibility = VisibleIf(Input.Text.Length == 0);
        FavoritesArea.Visibility = VisibleIf(_items is not null && !searching && !_showAll);
        RowsArea.Visibility = VisibleIf(_rows.Count > 0);
        Heading.Visibility = VisibleIf(listsAll);
        AllItems.Visibility = VisibleIf(!searching && _items?.Categories.Count > 0);
        AllItems.Content = _showAll ? "Favoriten" : "Alle Items";
        ShowHeading();
        ShowMessage(unknown, listsAll);
        if (queries.Count > 1 && unknown is null)
            ShowSum(queries);
        else
            ShowAnswer();
    }

    // ScrollIntoView baut bei noch unsichtbarer Liste alle Zeilen auf, das dauert bis zu 1,5 Sekunden
    private void ScrollToTop()
    {
        if (VisualTreeHelper.GetChildrenCount(Rows) > 0 && VisualTreeHelper.GetChild(Rows, 0) is Decorator { Child: ScrollViewer viewer })
            viewer.ScrollToVerticalOffset(0);
    }

    private static Visibility VisibleIf(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    private IEnumerable<object> AllRows()
    {
        var single = new Query(1, "", [], null);
        foreach (var (category, items) in _items?.Categories ?? [])
        {
            if (category != _items!.Categories[0].Category)
                yield return new HeadingRow(category);
            foreach (var item in items)
                yield return CreateRow(item, single);
        }
    }

    private PriceRow CreateRow(ExchangeItem item, Query query)
    {
        var unit = UnitFor(item, query);
        return new PriceRow(item, NameOf(item, query.Amount), item.Unique is { } unique ? $"   {DetailOf(unique)}" : "",
            NumberText.Rate(query.Amount * _items!.Rate(item, unit)), unit, _icons);
    }

    private ExchangeItem UnitFor(ExchangeItem item, Query query) =>
        query.Target is { } target && target.Id != item.Id ? target : _items!.UnitFor(item, query.Amount);

    private static string NameOf(ExchangeItem item, double amount) =>
        amount == 1 ? item.Name : $"{NumberText.Amount(amount)}  {item.Name}";

    private static string DetailOf(UniquePrice unique) => unique.Listings switch
    {
        1 => $"{unique.BaseType}, nur 1 Angebot",
        < 5 => $"{unique.BaseType}, nur {unique.Listings} Angebote",
        _ => unique.BaseType,
    };

    private void ShowMessage(Query? unknown, bool listsAll)
    {
        var text = "";
        if (_items is null)
        {
            if (_service.IsLoading)
                text = "Kurse werden geladen";
            else if (!_service.HasFailed)
                text = $"Keine Kurse für „{_service.League}“";
        }
        else if (unknown is not null)
        {
            text = $"Kein Item für „{unknown.Text}“";
        }
        else if (listsAll && _rows.Count == 0)
        {
            text = "Keine Kurse";
        }
        Message.Text = text;
        Message.Visibility = VisibleIf(text.Length > 0);
    }

    private void ShowAnswer()
    {
        Answer.Visibility = VisibleIf(_selected is not null);
        if (_items is not { } list || _query is not { } query || _selected is not { } item)
        {
            ShowStar(null);
            return;
        }

        var unit = UnitFor(item, query);
        var rate = list.Rate(item, unit);
        var icon = _icons.Get(item.Image);
        var name = icon is null ? NameOf(item, query.Amount) : item.Name;
        AnswerName.Text = item.Unique is { } unique ? $"{name}, {DetailOf(unique)}" : name;
        AnswerName.Visibility = Visibility.Visible;
        AnswerParts.ItemsSource = icon is null ? null : new[] { new AmountView(NumberText.Amount(query.Amount), item.Name, icon) };
        AnswerArrow.Visibility = VisibleIf(icon is not null);
        ShowValue(query.Amount * rate, unit);

        var others = CreateOthers(OtherUnits(list, unit, item).Select(other => (other, query.Amount * list.Rate(item, other))));
        if (rate < 1 && item.Unique is null)
        {
            var (itemNumber, unitNumber) = Ratio(rate);
            others.Add(new OtherValueView(CreateAmount(itemNumber, item), CreateAmount(unitNumber, unit)));
        }
        OtherValues.ItemsSource = others;
        ShowStar(item.Unique is null ? new Favorite(item.Id, unit.Id) : null);
    }

    private void ShowSum(IReadOnlyList<Query> queries)
    {
        if (_items is not { } list)
            return;

        var unit = list.UnitFor(queries);
        AnswerName.Visibility = Visibility.Collapsed;
        AnswerParts.ItemsSource = queries
            .Select((q, i) => CreateAmount(NumberText.Amount(q.Amount), q.Matches[0]) with { HasPlus = i > 0 })
            .ToList();
        AnswerArrow.Visibility = Visibility.Visible;
        ShowValue(list.Sum(queries, unit), unit);
        OtherValues.ItemsSource = CreateOthers(OtherUnits(list, unit, null).Select(other => (other, list.Sum(queries, other))));
        Answer.Visibility = Visibility.Visible;
        ShowStar(null);
    }

    private void ShowValue(double value, ExchangeItem unit)
    {
        var icon = _icons.Get(unit.Image);
        AnswerNumber.Text = NumberText.Rate(value);
        AnswerIcon.Source = icon;
        AnswerIcon.ToolTip = unit.Name;
        AnswerUnit.Text = icon is null ? unit.Name : "";
    }

    private static IEnumerable<ExchangeItem> OtherUnits(ItemList list, ExchangeItem unit, ExchangeItem? item) =>
        new[] { Orbs.Divine, Orbs.Chaos, Orbs.Exalted }
            .Where(id => id != unit.Id && id != item?.Id)
            .Select(list.Find)
            .OfType<ExchangeItem>();

    private List<OtherValueView> CreateOthers(IEnumerable<(ExchangeItem Unit, double Value)> values) => values
        .Where(v => v.Value >= SmallestOther)
        .Select(v => new OtherValueView(CreateAmount(NumberText.Rate(v.Value), v.Unit)))
        .ToList();

    private AmountView CreateAmount(string number, ExchangeItem item) => new(number, item.Name, _icons.Get(item.Image));

    private void ShowStar(Favorite? favorite)
    {
        var saved = favorite is not null && FindSaved(favorite) is not null;
        _starred = favorite;
        Star.Visibility = VisibleIf(favorite is not null);
        StarShape.Stroke = (Brush)FindResource(saved ? "AccentBrush" : "MutedBrush");
        StarShape.Fill = saved ? StarShape.Stroke : Brushes.Transparent;
        AutomationProperties.SetName(Star, saved ? "Favorit entfernen" : "Favorit hinzufügen");
    }

    private Favorite? FindSaved(Favorite favorite) => _settings.Favorites.FirstOrDefault(saved =>
        saved == favorite || saved == new Favorite(favorite.To, favorite.From));

    private void ShowHeading()
    {
        if (_firstVisible >= _rows.Count)
            return;
        // Steht eine Überschrift ganz oben, bleibt der Titel noch bei der Kategorie davor
        var row = _rows[_firstVisible] is HeadingRow && _firstVisible > 0 ? _rows[_firstVisible - 1] : _rows[_firstVisible];
        if (row is PriceRow price)
            Heading.Text = price.Item.Category;
    }

    private void ShowStatus()
    {
        var asOf = _service.Rates?.AsOf.ToLocalTime();
        var time = asOf?.ToString(asOf.Value.Date == DateTime.Today ? "HH:mm" : "dd.MM., HH:mm", NumberText.German);
        var failed = _service.HasFailed && !_service.IsLoading;

        if (failed && _service.BlockedUntil is { } blocked)
            Status.Text = $"GGG erlaubt erst ab {blocked.ToLocalTime():HH:mm} Uhr neue Abfragen.";
        else if (failed)
            Status.Text = time is null ? "Kurse konnten nicht geladen werden." : $"Laden fehlgeschlagen. Stand {time} Uhr";
        else
            Status.Text = time is null ? "" : $"Stand {time} Uhr";

        Status.Foreground = (Brush)FindResource(failed ? "ErrorBrush" : "MutedBrush");
        Retry.Visibility = VisibleIf(failed && _service.BlockedUntil is null);
    }

    // Tauscht nur zwei Zeilen, damit die Liste nicht springt
    private void Select(ExchangeItem item)
    {
        if (_query is null || _selected is null || item == _selected
            || _rows.OfType<PriceRow>().FirstOrDefault(r => r.Item == item) is not { } row)
        {
            return;
        }

        _rows.Remove(row);
        var index = _query.Matches.TakeWhile(i => i != _selected).Count(i => i != item);
        _rows.Insert(index, CreateRow(_selected, _query));
        _selected = item;
        ShowAnswer();
    }

    private void MoveSelection(int step)
    {
        if (_query is null || _selected is null)
            return;

        var index = _query.Matches.TakeWhile(i => i != _selected).Count() + step;
        if (index < 0 || index >= _query.Matches.Count)
            return;
        Select(_query.Matches[index]);
        Rows.ScrollIntoView(_rows[Math.Min(index, _rows.Count - 1)]);
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e)
    {
        _selected = null;
        ShowItems(scrollToTop: true);
    }

    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (((ListBoxItem)sender).DataContext is PriceRow row)
        {
            if (_query is null)
            {
                Input.Text = row.Item.Name;
                Input.CaretIndex = Input.Text.Length;
            }
            Select(row.Item);
        }
        Input.Focus();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();

    // Das Gespräch nimmt den Fokus, damit schließt sich dieses Fenster
    private void OnAskClick(object sender, RoutedEventArgs e) => AskRequested?.Invoke();

    private void OnAllItemsClick(object sender, RoutedEventArgs e)
    {
        _showAll = !_showAll;
        ShowItems(scrollToTop: true);
        Input.Focus();
    }

    private void OnRowsScrolled(object sender, ScrollChangedEventArgs e)
    {
        _firstVisible = (int)e.VerticalOffset;
        ShowHeading();
    }

    private void OnRetryClick(object sender, RoutedEventArgs e) => _service.Refresh();

    private void OnStarClick(object sender, RoutedEventArgs e)
    {
        if (_starred is not { } favorite)
            return;
        if (FindSaved(favorite) is { } saved)
            _settings.Favorites.Remove(saved);
        else
            _settings.Favorites.Add(favorite);
        _settings.Save();
        ShowFavorites();
        ShowStar(favorite);
        Input.Focus();
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not FavoriteView view)
            return;
        Input.Text = view.Name;
        Input.Focus();
        Input.SelectAll();
    }

    private void OnFavoriteMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressedAt = e.GetPosition(Favorites);
        _pressed = FavoriteAt(_pressedAt);
    }

    private void OnFavoriteMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed is null || e.LeftButton != MouseButtonState.Pressed)
            return;

        var position = e.GetPosition(Favorites);
        if (!_dragging)
        {
            if ((position - _pressedAt).Length < DragDistance)
                return;
            _dragging = true;
            Favorites.CaptureMouse();
        }

        if (FavoriteAt(position) is { } target && target != _pressed)
            _favorites.Move(_favorites.IndexOf(_pressed), _favorites.IndexOf(target));
    }

    private void OnFavoriteMouseUp(object sender, MouseButtonEventArgs e)
    {
        _pressed = null;
        if (!_dragging)
            return;
        e.Handled = true;
        Favorites.ReleaseMouseCapture();
    }

    private void OnFavoriteCaptureLost(object sender, MouseEventArgs e)
    {
        if (!_dragging || e.OriginalSource != Favorites)
            return;
        _dragging = false;
        _pressed = null;

        var visible = _favorites.Select(f => f.Favorite).ToList();
        _settings.Favorites = [.. visible, .. _settings.Favorites.Except(visible)];
        _settings.Save();
        Input.Focus();
    }

    private FavoriteView? FavoriteAt(Point position)
    {
        var element = Favorites.InputHitTest(position) as DependencyObject;
        while (element is not null && element != Favorites)
        {
            if (element is FrameworkElement { DataContext: FavoriteView view })
                return view;
            element = VisualTreeHelper.GetParent(element);
        }
        return null;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                CloseOverlay();
                e.Handled = true;
                break;
            case Key.Down or Key.Up:
                MoveSelection(e.Key == Key.Down ? 1 : -1);
                e.Handled = true;
                break;
            default:
                SuppressAltMenu(e);
                break;
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        SuppressAltMenu(e);
        base.OnPreviewKeyUp(e);
    }

    // Sonst schluckt das Fenstermenü nach einem Hotkey mit Alt die nächste Taste
    private static void SuppressAltMenu(KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt)
            e.Handled = true;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        Hide();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        Dispatcher.BeginInvoke((Action)CloseOverlay);
        base.OnClosing(e);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
}
