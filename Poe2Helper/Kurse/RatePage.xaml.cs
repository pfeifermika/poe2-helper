using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Poe2Helper.Assistant;

namespace Poe2Helper.Kurse;

// Seite „Kurse“ im Overlay.
internal sealed partial class RatePage : OverlayPage
{
    // Darunter passen nur zwei Favoriten nebeneinander
    private const double WideWidth = 698;
    private const double ScrollBarWidth = 10;
    private const double SmallestOther = 0.1;
    private const double DragDistance = 6;

    private readonly RateService _service;
    private readonly AppSettings _settings;
    private readonly IconStore _icons = new();
    private readonly ObservableCollection<FavoriteView> _favorites = [];

    private ItemList? _items;
    private Query? _query;
    private ObservableCollection<object> _rows = [];
    private ExchangeItem? _selected;
    private Favorite? _starred;
    private int _firstVisible;
    private bool _showAll;
    private FavoriteView? _pressed;
    private Point _pressedAt;
    private bool _dragging;

    public event Action? AskRequested;

    public override TextBox FirstField => Input;

    public RatePage(RateService service, AppSettings settings)
    {
        InitializeComponent();
        _service = service;
        _settings = settings;
        Favorites.ItemsSource = _favorites;
        FitFavorites();
        _service.Changed += Reload;
        Reload();
    }

    protected override void OnPageWidthChanged() => FitFavorites();

    // Tag nennt die Zahl der Spalten
    private void FitFavorites() => Favorites.Tag = PageWidth < WideWidth ? 2 : 3;

    protected override void OnOpened()
    {
        _selected = null;
        _showAll = false;
        Input.Clear();
        AskButton.Visibility = VisibleIf(ClaudeCode.Find() is not null);
        ShowItems(scrollToTop: true);
    }

    // Wer die Tastatur zurück ans Spiel gegeben hat, bekommt sie nur durch einen Klick in die Suche wieder her
    private void KeepTyping()
    {
        if (Window.GetWindow(this) is { IsActive: true })
            Input.Focus();
    }

    public void ShowTalk(TalkState state)
    {
        TalkMark.Visibility = VisibleIf(state.HasMark());
        AskLabel.Text = state.Label();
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

        Rows.ItemsSource = _rows;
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
        KeepTyping();
    }

    private void OnInputMouseDown(object sender, MouseButtonEventArgs e) => TypeInto(Input);

    private void OnAskClick(object sender, RoutedEventArgs e) => AskRequested?.Invoke();

    private void OnAllItemsClick(object sender, RoutedEventArgs e)
    {
        _showAll = !_showAll;
        ShowItems(scrollToTop: true);
        KeepTyping();
    }

    private void OnRowsScrolled(object sender, ScrollChangedEventArgs e)
    {
        _firstVisible = (int)e.VerticalOffset;
        // Ohne Scrollbalken enden die Zeilen an derselben Kante
        Rows.Padding = new Thickness(0, 0, e.ExtentHeight > e.ViewportHeight ? 0 : ScrollBarWidth, 0);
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
        KeepTyping();
    }

    private void OnFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not FavoriteView view)
            return;
        Input.Text = view.Name;
        KeepTyping();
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
        KeepTyping();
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

    public override bool HandleKey(Key key)
    {
        if (key is not (Key.Down or Key.Up))
            return false;
        MoveSelection(key == Key.Down ? 1 : -1);
        return true;
    }
}
