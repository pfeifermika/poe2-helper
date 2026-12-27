using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Poe2Helper.Assistant;
using Poe2Helper.Kurse;

namespace Poe2Helper.Affixes;

// Steht zwischen Stash und Inventar.
internal sealed partial class AffixWindow : SideWindow
{
    private const double FullWidth = 560;
    private const double FullHeight = 860;
    private const double SmallestWidth = 500;
    private const double SmallestHeight = 420;
    private const double SmallestOrbWidth = 94;
    private const double ScreenMargin = 40;
    private const double WidestTab = 200;
    private const double TabGap = 2;
    // Darunter steht im Tab nur noch das Bild
    private const double SmallestNamedTab = 104;
    // Platz für Zahnrad, X und Ränder
    private const double TabRowMargin = 94;

    private static readonly TimeSpan AgeInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan NoteTime = TimeSpan.FromSeconds(3);

    private readonly PriceCheck _prices;
    private readonly AppSettings _settings;
    private readonly IconStore _icons = new();

    private readonly CheckKey _key;
    private readonly DispatcherTimer _ages = new() { Interval = AgeInterval };
    private readonly DispatcherTimer _noteTimer = new() { Interval = NoteTime };
    private readonly HashSet<string> _loading = [];

    private IReadOnlyList<ItemTab> _tabs = [];
    // Ohne offenen Tab ein leerer
    private ItemTab _tab = new();
    private int _oldTabs;
    private double _height = FullHeight;
    private double _maxWidth = FullWidth;
    private double _maxHeight = FullHeight;

    public event Action<ItemTab>? TabChosen;

    public event Action<ItemTab>? TabClosed;

    public event Action? AskRequested;

    public event Action? AnswerRequested;

    public event Action? SettingsRequested;

    // Ein gewünschter Mod oder ein Kreuz hat sich geändert
    public event Action? WishesChanged;

    private Dictionary<string, int> Wanted => _tab.Notes.Wanted;

    protected override WindowOffset? SavedPosition
    {
        get => _settings.AffixPosition;
        set => _settings.Change(() => _settings.AffixPosition = value);
    }

    private double TabWidth => Math.Min(WidestTab, (Width - TabRowMargin) / Math.Max(1, _tabs.Count) - TabGap);

    public AffixWindow(PriceCheck prices, AppSettings settings, CheckKey key)
    {
        InitializeComponent();
        _prices = prices;
        _settings = settings;
        _key = key;
        _ages.Tick += (_, _) => UpdateAges();
        _noteTimer.Tick += (_, _) =>
        {
            _noteTimer.Stop();
            Note.Visibility = Visibility.Collapsed;
        };
        IsVisibleChanged += (_, _) =>
        {
            _ages.IsEnabled = IsVisible;
            if (IsVisible)
                UpdateAges();
        };
    }

    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale) =>
        new((int)(game.Width - Width * scale) / 2, (int)(game.Height - _height * scale) / 2);

    protected override void Fit(System.Drawing.Rectangle game, double scale)
    {
        _maxWidth = Math.Max(SmallestWidth, game.Width / scale - ScreenMargin);
        _maxHeight = Math.Max(SmallestHeight, game.Height / scale - ScreenMargin);
        var size = _settings.AffixSize;
        Width = Math.Clamp(size?.Width ?? FullWidth, SmallestWidth, _maxWidth);
        _height = Math.Clamp(size?.Height ?? FullHeight, SmallestHeight, _maxHeight);
        if (!double.IsNaN(Body.Height))
            Body.Height = _height;
        OrbRow.Columns = OrbColumns(OrbRow.Children.Count);
        ShowTabRow();
    }

    // Ein Name, der oben nicht ganz passt, bekommt eine eigene Zeile
    private void FitName()
    {
        double needed = 0;
        foreach (UIElement part in Header.Children)
        {
            part.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            needed += part.DesiredSize.Width;
        }
        var fits = needed <= Width - Header.Margin.Left - Header.Margin.Right - 2 * Body.BorderThickness.Left;
        DockPanel.SetDock(HeaderTitle, fits ? Dock.Left : Dock.Bottom);
        HeaderTitle.Margin = fits ? new Thickness(0, 0, 12, 0) : new Thickness(0, 6, 12, 0);
    }

    // Kurz bei Annulment und korrumpierten Items, dann nur in der Breite
    protected override bool CanResize(bool vertical) => !vertical || !double.IsNaN(Body.Height);

    protected override Size Resize(double width, double height)
    {
        Width = Math.Clamp(width, SmallestWidth, _maxWidth);
        OrbRow.Columns = OrbColumns(OrbRow.Children.Count);
        ShowTabRow();
        if (!double.IsNaN(Body.Height))
            Body.Height = _height = Math.Clamp(height, SmallestHeight, _maxHeight);
        return new Size(Width, _height);
    }

    protected override void SaveSize() => _settings.Change(() => _settings.AffixSize = new WindowSize(Width, _height));

    // hasOther: Claude hat zu einem Item ohne Tab geantwortet
    public void ShowTalks(bool hasOther)
    {
        TalkMark.Visibility = VisibleWhen(_tab.Talk.HasMark());
        AskLabel.Text = _tab.Talk.Label();
        AnswerButton.Visibility = VisibleWhen(hasOther);
        ShowTabRow();
    }

    // isRead: das Item wurde gerade kopiert
    public void ShowTabs(IReadOnlyList<ItemTab> tabs, ItemTab? tab, bool isRead)
    {
        var next = tab ?? new ItemTab();
        var isOther = next != _tab;
        if (isOther)
            _tab.Scroll = Scroller.VerticalOffset;
        _tabs = tabs;
        _tab = next;
        AskButton.Visibility = VisibleWhen(ClaudeCode.Find() is not null);
        if (next.Item is { } item)
        {
            var orbs = CraftingOrbs.For(item);
            if (next.Orb != ItemTab.NextOrb && orbs.All(orb => orb.Label != next.Orb))
                next.Orb = (orbs.FirstOrDefault(orb => IsUsable(item, orb)) ?? orbs[0]).Label;
        }
        var scroll = next.Scroll;
        Search.Text = next.Search;
        Refresh();
        if (isRead)
            Scroller.ScrollToTop();
        else if (isOther)
            Scroller.ScrollToVerticalOffset(scroll);
        LoadPictures();
    }

    private void ShowTabRow()
    {
        TabRow.Children.Clear();
        foreach (var tab in _tabs)
            TabRow.Children.Add(CreateTab(tab));
        _oldTabs = _tabs.Count(tab => tab.IsOld);
        if (_tab.Item is { } item)
            ItemName.Text = TabWidth < SmallestNamedTab ? item.Name : item.Base;
        FitName();
    }

    private Border CreateTab(ItemTab tab)
    {
        var item = tab.Item!;
        var isChosen = tab == _tab;
        var isTiny = TabWidth < SmallestNamedTab;
        var picture = new Image { Width = 26, Height = 32, Margin = new Thickness(0, 0, 7, 0), Source = _icons.Get(_prices.FindPicture(item.Base)) };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        var content = new DockPanel();
        if (picture.Source is not null)
            content.Children.Add(picture);

        // Zum gewählten Item steht beides auch darunter
        if (!isTiny || !isChosen)
        {
            if (tab.IsOld)
            {
                AddMark(content, new Path
                {
                    Width = 16, Height = 16, Data = (Geometry)FindResource("ClockShape"), Stroke = Find("ErrorBrush"), StrokeThickness = 1.7,
                });
            }
            if (tab.Talk == TalkState.Working)
                AddMark(content, new Spinner());
            else if (tab.Talk == TalkState.Answered)
                AddMark(content, new Ellipse { Width = 9, Height = 9, Fill = Find("AccentBrush") });
        }
        var name = CreateText(isTiny && picture.Source is not null ? "" : item.Name, 16);
        name.Foreground = Find(isChosen ? "TextBrush" : "MutedBrush");
        content.Children.Add(name);

        var button = new Button { Style = (Style)FindResource("TabButton"), Content = content, ToolTip = item.Name };
        AutomationProperties.SetName(button, tab.Talk is TalkState.Working or TalkState.Answered ? $"{item.Name}, {tab.Talk.Label()}" : item.Name);
        button.Click += (_, _) =>
        {
            if (tab != _tab)
                TabChosen?.Invoke(tab);
        };
        var close = new Button { Style = (Style)FindResource("TabCloseButton"), Visibility = VisibleWhen(isChosen) };
        AutomationProperties.SetName(close, $"{item.Name} schließen");
        close.Click += (_, _) => TabClosed?.Invoke(tab);
        DockPanel.SetDock(close, Dock.Right);

        var area = new Border
        {
            Style = (Style)FindResource("TabArea"), Tag = isChosen ? "Chosen" : null, Width = TabWidth, Margin = new Thickness(0, 0, TabGap, 0),
            Child = new DockPanel { Children = { close, button } },
        };
        if (!isChosen)
        {
            area.MouseEnter += (_, _) => close.Visibility = Visibility.Visible;
            area.MouseLeave += (_, _) => close.Visibility = Visibility.Collapsed;
        }
        return area;

        static void AddMark(DockPanel content, FrameworkElement mark)
        {
            mark.Margin = new Thickness(5, 0, 2, 0);
            mark.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(mark, Dock.Right);
            content.Children.Add(mark);
        }
    }

    private async void LoadPictures()
    {
        var urls = _tabs.Select(tab => _prices.FindPicture(tab.Item!.Base)).OfType<string>()
            .Where(url => _icons.Get(url) is null && _loading.Add(url)).ToList();
        if (urls.Count == 0)
            return;
        try
        {
            if (await Task.Run(() => IconStore.DownloadMissingAsync(urls, CancellationToken.None)))
                ShowTabRow();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.IO.IOException or UnauthorizedAccessException)
        {
            // Bis zum nächsten Versuch steht im Tab nur der Name
        }
        finally
        {
            _loading.ExceptWith(urls);
        }
    }

    private void UpdateAges()
    {
        ShowAge();
        if (_tabs.Count(tab => tab.IsOld) != _oldTabs)
            ShowTabRow();
    }

    private void ShowAge()
    {
        AgeText.Text = _tab.AgeText;
        AgeText.Visibility = VisibleWhen(!_tab.IsOld);
        OldText.Text = $"Zuletzt gelesen {_tab.AgeText}";
        OldArea.Visibility = VisibleWhen(_tab.IsOld);
        OldKey.Text = EmptyKey.Text = _key.Combo.ToString();
        FitName();
    }

    public void ShowNote(string text)
    {
        NoteText.Text = text;
        Note.Visibility = Visibility.Visible;
        _noteTimer.Stop();
        _noteTimer.Start();
    }

    private static bool IsUsable(AffixItem item, CraftingOrb orb) => orb.Effect switch
    {
        OrbEffect.Essence => CraftingOrbs.EssencesFor(item).Any(essence => AffixOdds.Calculate(item, orb, 0, null, essence).Problem is null),
        OrbEffect.Reforge or OrbEffect.Bloodmark => item.Affixes.Any(affix =>
            CraftingOrbs.CanMark(orb, affix) && AffixOdds.Calculate(item, orb, 0, null, null, null, affix).Problem is null),
        _ => AffixOdds.Calculate(item, orb, 0, null, null).Problem is null,
    };

    private void Refresh()
    {
        var hasItem = _tab.Item is not null;
        Header.Visibility = Slots.Visibility = VisibleWhen(hasItem);
        EmptyArea.Visibility = VisibleWhen(!hasItem);
        ShowAge();
        if (_tab.Item is not { } item)
        {
            Choices.Visibility = ListArea.Visibility = Visibility.Collapsed;
            Body.Height = double.NaN;
            return;
        }
        ItemLevel.Text = item.Level.ToString();

        var orbs = CraftingOrbs.For(item);
        var current = orbs.FirstOrDefault(orb => orb.Label == _tab.Orb);
        var strength = current is not { Strengths.Count: > 0 } ? null : current.Strengths[Math.Min(_tab.Strength, current.Strengths.Count - 1)];
        var omen = current?.Omens.FirstOrDefault(option => option.Label == _tab.Omen);
        var lord = current?.Lords?.FirstOrDefault(option => option.Label == _tab.Lord);
        var essences = CraftingOrbs.EssencesFor(item)
            .Where(essence => current is not { Effect: OrbEffect.Essence } || AffixOdds.Calculate(item, current, 0, omen, essence).Problem is null)
            .OrderByDescending(IsWanted)
            .ToList();
        _tab.Essence = essences.FirstOrDefault(mod => mod.Source == _tab.Essence?.Source && mod.Text == _tab.Essence?.Text) ?? essences.FirstOrDefault();
        var markable = current is null ? [] : item.Affixes.Where(affix => CraftingOrbs.CanMark(current, affix)).ToList();
        var marked = markable.FirstOrDefault(affix => affix.Identity == _tab.Marked) ?? markable.FirstOrDefault(IsUnwanted);
        var outcome = current is not null ? AffixOdds.Calculate(item, current, strength?.MinLevel ?? 0, omen, _tab.Essence, lord?.Label, marked)
            : new Outcome(item.Lock, [], new Dictionary<ItemAffix, double>());

        var missing = _tab.Missing;
        ShowSlots(Prefixes, AffixKind.Prefix, item, outcome, markable, marked, missing);
        ShowSlots(Suffixes, AffixKind.Suffix, item, outcome, markable, marked, missing);
        Rows.Children.Clear();
        if (item.Lock is null)
        {
            ShowChoices(item, orbs, current, strength, omen, lord);
            if (_tab.Picking is { } kind)
                outcome = outcome with { Problem = ShowPicker(item, kind, missing) };
            else if (current is null)
                outcome = outcome with { Problem = ShowNextOrbs(item, missing) };
            else if (current.Effect == OrbEffect.Essence)
                ShowEssences(essences);
            else
                ShowMods(item, outcome.Mods);
        }

        var isDone = current is { Effect: OrbEffect.Remove } && outcome.Problem is null;
        Choices.Visibility = VisibleWhen(item.Lock is null);
        Message.Text = outcome.Problem;
        Message.Visibility = VisibleWhen(outcome.Problem is not null);
        Scroller.Visibility = VisibleWhen(Rows.Children.Count > 0);
        ListArea.Visibility = VisibleWhen(!isDone);
        Body.Height = isDone || item.Lock is not null ? double.NaN : _height;
    }

    private void ShowSlots(
        StackPanel area, string kind, AffixItem item, Outcome outcome, IReadOnlyList<ItemAffix> markable, ItemAffix? marked,
        IReadOnlyList<(WantedMod Mod, int WorstTier)> missing)
    {
        area.Children.Clear();
        area.Children.Add(new TextBlock { Text = kind, FontSize = 15, Foreground = Find("MutedBrush"), Margin = new Thickness(0, 0, 0, 4) });
        var affixes = item.Affixes.Where(affix => affix.Kind == kind).ToList();
        foreach (var affix in affixes)
        {
            var isUnwanted = IsUnwanted(affix);
            var content = new DockPanel();
            if (item.Lock is null && !affix.IsFractured)
            {
                var cross = new ToggleButton { Style = (Style)FindResource("UnwantedButton"), IsChecked = isUnwanted };
                AutomationProperties.SetName(cross, $"{affix.Name} kann weg");
                cross.Click += (_, _) => ToggleUnwanted(affix);
                AddRight(content, cross, 28);
            }
            if (outcome.Losses.TryGetValue(affix, out var loss))
                AddRight(content, CreateNumber($"−{Percent(loss)}", "LossBrush", 16));
            if (affix.Tier is { } tier)
                AddRight(content, CreateNumber($"T{tier}", "MutedBrush", 16));
            var name = CreateText(affix.Name, 16);
            if (isUnwanted)
            {
                name.Foreground = Find("UnwantedBrush");
                name.TextDecorations = TextDecorations.Strikethrough;
            }
            content.Children.Add(name);
            var slot = new Border
            {
                Height = 34, Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(8, 0, 2, 0), CornerRadius = new CornerRadius(4),
                Background = Find(isUnwanted ? "UnwantedAreaBrush" : "SurfaceBrush"), BorderThickness = new Thickness(1),
                BorderBrush = ReferenceEquals(affix, marked) || isUnwanted ? Find("UnwantedBrush")
                    : _tab.Added.Contains(affix.Identity) ? Find("AccentBrush") : Brushes.Transparent,
                ToolTip = affix.Text, Child = content,
            };
            if (markable.Contains(affix))
            {
                slot.Cursor = System.Windows.Input.Cursors.Hand;
                slot.MouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    if (!isUnwanted || ReferenceEquals(affix, marked))
                    {
                        ToggleUnwanted(affix);
                        return;
                    }
                    _tab.Marked = affix.Identity;
                    Refresh();
                };
            }
            area.Children.Add(slot);
        }
        if (item.Lock is null)
        {
            var wanted = missing.Where(entry => entry.Mod.Kind == kind).ToList();
            foreach (var (mod, worstTier) in wanted)
                area.Children.Add(CreateWantedSlot(mod, worstTier));
            var free = item.SlotsFor(kind, false) - _tab.Kept.Count(affix => affix.Kind == kind) - wanted.Count;
            for (var i = 0; i < free; i++)
            {
                var slot = new Button { Style = (Style)FindResource("FreeSlotButton"), Content = "Mod wählen", Tag = i == 0 && _tab.Picking == kind ? "Chosen" : null };
                AutomationProperties.SetName(slot, $"{kind} wählen");
                slot.Click += (_, _) => Pick(kind, null);
                area.Children.Add(slot);
            }
            return;
        }
        for (var i = affixes.Count; i < item.SlotsFor(kind, item.IsMagic); i++)
        {
            var label = CreateText("Frei", 16);
            label.Foreground = Find("MutedBrush");
            label.Margin = new Thickness(9, 0, 9, 0);
            var frame = new Rectangle { Stroke = Find("BorderLineBrush"), StrokeDashArray = [4, 3], RadiusX = 4, RadiusY = 4 };
            area.Children.Add(new Grid { Height = 34, Margin = new Thickness(0, 0, 0, 4), Children = { frame, label } });
        }
    }

    private Border CreateWantedSlot(WantedMod mod, int worstTier)
    {
        var remove = new ToggleButton { Style = (Style)FindResource("UnwantedButton") };
        AutomationProperties.SetName(remove, $"{mod.Name} entfernen");
        remove.Click += (_, _) => RemoveWanted(mod);
        DockPanel.SetDock(remove, Dock.Right);

        var content = new DockPanel();
        if (mod.IsRollable)
            AddRight(content, CreateNumber(TiersUpTo(mod, worstTier), "AccentBrush", 16));
        content.Children.Add(CreateText(mod.Name, 16));
        var open = new Button { Style = (Style)FindResource("RowButton"), Content = content, ToolTip = mod.Name };
        AutomationProperties.SetName(open, $"{mod.Name} ändern");
        open.Click += (_, _) => Pick(mod.Kind, mod.Key);
        return new Border
        {
            Height = 34, Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(0, 0, 2, 0), CornerRadius = new CornerRadius(4),
            BorderBrush = Find("AccentBrush"), BorderThickness = new Thickness(1), Child = new DockPanel { Children = { remove, open } },
        };
    }

    private bool IsUnwanted(ItemAffix affix) => _tab.Unwanted.Contains(affix.Identity);

    private void ToggleUnwanted(ItemAffix affix)
    {
        var isAdded = _tab.Unwanted.Add(affix.Identity);
        if (isAdded)
        {
            _tab.Marked = affix.Identity;
            // Was weg soll, soll nicht nochmal kommen
            foreach (var mod in _tab.Mods.Where(mod => Wanted.TryGetValue(mod.Key, out var worstTier) && mod.IsMetBy(affix, worstTier)))
                Wanted.Remove(mod.Key);
        }
        else
        {
            _tab.Unwanted.Remove(affix.Identity);
        }
        if (!isAdded && _tab.Marked == affix.Identity)
            _tab.Marked = null;
        WishesChanged?.Invoke();
        Refresh();
    }

    // Passen nicht alle Orbs in eine Zeile, gleichmäßig auf mehrere verteilen
    private int OrbColumns(int count)
    {
        var fit = Math.Max(1, (int)((Width - 32) / SmallestOrbWidth));
        var rows = (int)Math.Ceiling(count / (double)fit);
        return Math.Max(1, (int)Math.Ceiling(count / (double)Math.Max(1, rows)));
    }

    private void ShowChoices(AffixItem item, IReadOnlyList<CraftingOrb> orbs, CraftingOrb? current, OrbStrength? strength, OrbOmen? omen, OrbOmen? lord)
    {
        OrbRow.Children.Clear();
        var target = new Path
        {
            Data = Geometry.Parse("M13,1 A12,12 0 1 1 12.99,1 Z M13,7 A6,6 0 1 1 12.99,7 Z M13,12 V14"),
            Width = 26, Height = 26, Margin = new Thickness(0, 8, 0, 8), Stroke = Find("TextBrush"), StrokeThickness = 2,
        };
        AddOrb(ItemTab.NextOrb, target, true);
        foreach (var orb in orbs)
        {
            var isUsable = IsUsable(item, orb);
            var icon = CreateIcon(orb == current && strength is not null ? strength.Item : orb.Strengths.FirstOrDefault()?.Item ?? _tab.Essence?.Source, 42);
            icon.Opacity = isUsable ? 1 : 0.4;
            AddOrb(orb.Label, icon, isUsable);
        }
        OrbRow.Columns = OrbColumns(OrbRow.Children.Count);
        PickArea.Visibility = VisibleWhen(_tab.Picking is not null);
        PickKind.Text = _tab.Picking;
        OrbOptions.Visibility = VisibleWhen(current is not null);
        Omens.Children.Clear();
        if (current is null)
            return;

        var used = strength?.Item ?? _tab.Essence?.Source ?? "";
        Strengths.Children.Clear();
        Strengths.Children.Add(current.Strengths.Count > 1
            ? CreateSegment(current.Strengths.Select((option, i) =>
                CreateChoice("SegmentButton", option.Label, option == strength, () => _tab.Strength = i)))
            : CreateText(used, 17));

        if (current.Omens.Count > 0)
        {
            var segment = CreateSegment(current.Omens.Select(option => CreateOmenChoice(option, option == omen))
                .Prepend(CreateChoice("SegmentButton", "Ohne Omen", omen is null, () => _tab.Omen = null)));
            segment.Margin = new Thickness(0, 6, 0, 0);
            Omens.Children.Add(segment);
        }
        if (current.Lords is { Count: > 0 } lords)
        {
            var segment = CreateSegment(lords.Select(option => CreateOmenChoice(option, option == lord, () => _tab.Lord = option.Label))
                .Prepend(CreateChoice("SegmentButton", "Ohne Omen", lord is null, () => _tab.Lord = null)));
            segment.Margin = new Thickness(0, 6, 0, 0);
            Omens.Children.Add(segment);
        }

        Cost.Children.Clear();
        string[] all = [used, .. new[] { omen?.Item, lord?.Item }.OfType<string>()];
        Cost.Children.Add(CreatePrice(_prices.FindTotals([all])[0], 24, 30));
    }

    private void AddOrb(string name, FrameworkElement icon, bool isUsable)
    {
        var label = new TextBlock
        {
            Text = name, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = Find(isUsable ? "TextBrush" : "MutedBrush"),
        };
        var button = CreateChoice("OrbButton", new StackPanel { Children = { icon, label } }, name == _tab.Orb, () =>
        {
            _tab.Orb = name;
            _tab.Picking = null;
            _tab.OpenMod = null;
            Scroller.ScrollToTop();
        });
        AutomationProperties.SetName(button, name);
        OrbRow.Children.Add(button);
    }

    private RadioButton CreateOmenChoice(OrbOmen omen, bool isChecked, Action? choose = null)
    {
        var icon = CreateIcon(omen.Item, 24);
        icon.Margin = new Thickness(0, 0, 5, 0);
        var label = new TextBlock { Text = omen.Label, VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, label } };
        var button = CreateChoice("SegmentButton", content, isChecked, choose ?? (() => _tab.Omen = omen.Label));
        button.ToolTip = omen.Item;
        AutomationProperties.SetName(button, omen.Item);
        return button;
    }

    // Beide Listen geben die Meldung zurück, wenn sie leer sind
    private string? ShowNextOrbs(AffixItem item, IReadOnlyList<(WantedMod Mod, int WorstTier)> missing)
    {
        if (missing.Count == 0)
        {
            return Wanted.Count > 0 ? "Alles, was du wolltest, ist drauf."
                : AffixKind.All.Any(kind => _tab.Kept.Count(affix => affix.Kind == kind) < item.SlotsFor(kind, false))
                    ? "Klicke oben auf einen freien Platz."
                    : "Alle Plätze sind belegt. Kreuze oben an, was weg kann.";
        }

        var orbs = BestOrbs.Find(item, missing.ToDictionary(entry => entry.Mod.Key, entry => entry.WorstTier), IsUnwanted, _prices);
        foreach (var (orb, price) in orbs.Zip(_prices.FindTotals(orbs.Select(orb => orb.Choice.Items))))
            AddNextOrb(orb, price);

        var possible = orbs.SelectMany(orb => orb.Hits).Select(hit => hit.Key).ToHashSet();
        foreach (var group in missing.Select(entry => entry.Mod).Where(mod => !possible.Contains(mod.Key)).GroupBy(mod => BestOrbs.WhyNot(item, mod)))
        {
            AddHeading(group.Key);
            foreach (var mod in group)
            {
                var row = new DockPanel { MinHeight = 46, Margin = new Thickness(8, 0, 8, 0) };
                row.Children.Add(CreateIcons(mod.Sources.Take(1)));
                row.Children.Add(CreateText(mod.Name, 17));
                Rows.Children.Add(row);
            }
        }
        return null;
    }

    private void AddNextOrb(BestOrb orb, UnitAmount? price)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { CreateText(orb.Choice.Items[0], 17) } };
        foreach (var hit in orb.Hits)
        {
            var line = new DockPanel();
            if (orb.Hits.Count > 1)
                AddRight(line, CreateNumber(Percent(hit.Chance), "AccentBrush", 15));
            var name = CreateText(hit.Name, 15);
            name.Foreground = Find("AccentBrush");
            line.Children.Add(name);
            text.Children.Add(line);
        }
        if (orb.Loss > 0)
        {
            text.Children.Add(new TextBlock
            {
                Text = $"Zu {Percent(orb.Loss)} geht ein guter Mod verloren", FontSize = 15, TextWrapping = TextWrapping.Wrap, Foreground = Find("LossBrush"),
            });
        }

        var content = new DockPanel { MinHeight = 58, Children = { CreateIcons(orb.Choice.Items) } };
        var cost = CreatePrice(price, 17, 22);
        cost.HorizontalAlignment = HorizontalAlignment.Right;
        AddRight(content, new Grid { Children = { cost } }, 78);
        AddRight(content, CreateNumber(ChanceText(orb.Chance, orb.HasUnknown), "TextBrush", 21, TextAlignment.Right, 17), 104);
        text.Margin = new Thickness(0, 7, 0, 7);
        content.Children.Add(text);
        var button = new Button { Style = (Style)FindResource("RowButton"), Content = content, ToolTip = string.Join(" + ", orb.Choice.Items) };
        AutomationProperties.SetName(button, string.Join(" + ", orb.Choice.Items));
        button.Click += (_, _) => ShowChoice(orb.Choice);
        Rows.Children.Add(button);
    }

    private void ShowChoice(OrbChoice choice)
    {
        _tab.Orb = choice.Orb.Label;
        _tab.OpenMod = null;
        _tab.Strength = choice.Strength is { } strength ? choice.Orb.Strengths.ToList().IndexOf(strength) : 0;
        _tab.Omen = choice.Omen?.Label;
        _tab.Lord = choice.Lord?.Label;
        _tab.Essence = choice.Essence ?? _tab.Essence;
        _tab.Marked = choice.Marked?.Identity ?? _tab.Marked;
        Scroller.ScrollToTop();
        Refresh();
    }

    private void Pick(string kind, string? openMod)
    {
        _tab.Orb = ItemTab.NextOrb;
        _tab.Picking = kind;
        _tab.OpenWanted = openMod;
        Search.Text = "";
        Scroller.ScrollToTop();
        Refresh();
        if (openMod is not null && Rows.Children.OfType<FrameworkElement>().FirstOrDefault(row => Equals(row.Tag, openMod)) is { } target)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() => target.BringIntoView()));
    }

    private void OnPickDone(object sender, RoutedEventArgs e)
    {
        _tab.Picking = null;
        Scroller.ScrollToTop();
        Refresh();
    }

    private string? ShowPicker(AffixItem item, string kind, IReadOnlyList<(WantedMod Mod, int WorstTier)> missing)
    {
        // Was schon drauf ist, fehlt, außer der Spieler will ein besseres Tier davon
        var mods = _tab.Mods.Where(mod => mod.Kind == kind && mod.Name.Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(mod => missing.Any(entry => entry.Mod == mod) || !_tab.Kept.Any(affix => mod.IsMetBy(affix, WantedMod.AnyTier)))
            .Where(mod => !item.Affixes.Any(affix => affix.IsFractured && mod.Excludes(affix)))
            .ToList();
        var favorites = mods.Where(mod => _settings.MarkedMods.Contains(mod.Key)).ToList();
        if (favorites.Count > 0)
            AddHeading("Favoriten");
        foreach (var mod in favorites)
            AddPick(item, mod, missing);
        if (favorites.Count > 0 && favorites.Count < mods.Count)
            AddHeading("Alle anderen");
        foreach (var mod in mods.Except(favorites))
            AddPick(item, mod, missing);
        return mods.Count == 0 ? "Kein Mod gefunden." : null;
    }

    private void AddPick(AffixItem item, WantedMod mod, IReadOnlyList<(WantedMod Mod, int WorstTier)> missing)
    {
        var isWanted = Wanted.TryGetValue(mod.Key, out var worstTier);
        var star = new ToggleButton { Style = (Style)FindResource("StarButton"), IsChecked = _settings.MarkedMods.Contains(mod.Key) };
        star.Click += (_, _) =>
        {
            _settings.Change(() =>
            {
                if (!_settings.MarkedMods.Remove(mod.Key))
                    _settings.MarkedMods.Add(mod.Key);
            });
            Refresh();
        };
        DockPanel.SetDock(star, Dock.Right);

        var box = new Border
        {
            Width = 20, Height = 20, Margin = new Thickness(0, 0, 11, 0), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.6),
            BorderBrush = Find(isWanted ? "AccentBrush" : "BorderLineBrush"), Background = isWanted ? Find("AccentBrush") : Brushes.Transparent,
            Child = isWanted ? new Path { Data = Geometry.Parse("M2.5,8 L6.5,12 L13.5,4"), Stroke = Find("BackgroundBrush"), StrokeThickness = 2.2 } : null,
        };
        var content = new DockPanel { MinHeight = 42, Children = { box } };
        AddRight(content, CreateNumber(mod.IsRollable ? TiersUpTo(mod, isWanted ? worstTier : mod.Tiers[^1].Tier) : "", isWanted ? "AccentBrush" : "MutedBrush", 16, TextAlignment.Right), 58);
        var sources = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var source in mod.Sources.Take(3))
        {
            var icon = CreateIcon(source, 28);
            icon.ToolTip = source;
            sources.Children.Add(icon);
        }
        AddRight(content, sources);

        var name = CreateText(mod.Name, 17);
        name.TextWrapping = TextWrapping.Wrap;
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 0, 5), Children = { name } };
        var replaced = isWanted ? null : _tab.Kept.FirstOrDefault(mod.Excludes)?.Name ?? missing.Select(entry => entry.Mod).FirstOrDefault(mod.Excludes)?.Name;
        if (replaced is not null)
        {
            var instead = CreateText($"statt {replaced}", 15);
            instead.Foreground = Find("MutedBrush");
            text.Children.Add(instead);
        }
        content.Children.Add(text);

        var button = new Button { Style = (Style)FindResource("RowButton"), Content = content, ToolTip = mod.IsRollable ? mod.Name : mod.Tiers[0].Text };
        AutomationProperties.SetName(button, isWanted ? $"{mod.Name}, gewählt" : mod.Name);
        button.Click += (_, _) =>
        {
            if (!isWanted)
                AddWanted(item, mod);
            else if (mod.IsRollable && _tab.OpenWanted != mod.Key)
                OpenTiers(mod);
            else
                RemoveWanted(mod);
        };
        Rows.Children.Add(new DockPanel { Tag = mod.Key, Children = { star, button } });
        if (isWanted && mod.IsRollable && _tab.OpenWanted == mod.Key)
            AddTierChoice(mod, worstTier);
    }

    private void OpenTiers(WantedMod mod)
    {
        _tab.OpenWanted = mod.Key;
        Refresh();
    }

    private void AddTierChoice(WantedMod mod, int worstTier)
    {
        foreach (var tier in mod.Tiers)
        {
            var isChosen = tier.Tier == worstTier;
            var ink = tier.Tier <= worstTier ? "TextBrush" : "MutedBrush";
            var dot = new Ellipse
            {
                Width = 14, Height = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Stroke = Find(isChosen ? "AccentBrush" : "BorderLineBrush"), StrokeThickness = isChosen ? 4.5 : 1.6,
            };
            var number = CreateNumber($"T{tier.Tier}", ink, 16);
            number.Width = 38;
            var text = CreateText(tier.Text, 16);
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(0, 4, 0, 4);
            text.Foreground = Find(ink);
            var button = new Button
            {
                Style = (Style)FindResource("RowButton"), Margin = new Thickness(31, 0, 36, 0),
                Content = new DockPanel { MinHeight = 30, Children = { dot, number, text } },
            };
            AutomationProperties.SetName(button, $"Mindestens T{tier.Tier}");
            button.Click += (_, _) =>
            {
                Wanted[mod.Key] = tier.Tier;
                WishesChanged?.Invoke();
                Refresh();
            };
            Rows.Children.Add(button);
        }
    }

    private void AddWanted(AffixItem item, WantedMod mod)
    {
        var gone = _tab.Kept.Where(mod.Excludes).ToList();
        var replaced = _tab.Missing.Select(entry => entry.Mod).Where(mod.Excludes).ToList();
        var used = _tab.Kept.Count(affix => affix.Kind == mod.Kind && !mod.Excludes(affix))
            + _tab.Missing.Count(entry => entry.Mod.Kind == mod.Kind && !mod.Excludes(entry.Mod));
        if (used >= item.SlotsFor(mod.Kind, false))
        {
            ShowNote($"Alle {mod.Kind}-Plätze sind belegt");
            return;
        }
        foreach (var affix in gone)
            _tab.Unwanted.Add(affix.Identity);
        foreach (var other in replaced)
            Wanted.Remove(other.Key);
        Wanted[mod.Key] = mod.DefaultTier;
        _tab.OpenWanted = mod.Key;
        WishesChanged?.Invoke();
        Refresh();
    }

    private void RemoveWanted(WantedMod mod)
    {
        Wanted.Remove(mod.Key);
        WishesChanged?.Invoke();
        Refresh();
    }

    private bool IsWanted(SpecialMod essence) => OrbComparison.WantedPart(OrbComparison.Certain(essence), Wanted) is not null;

    private static string TiersUpTo(WantedMod mod, int worstTier) =>
        worstTier <= mod.Tiers[0].Tier ? $"T{mod.Tiers[0].Tier}" : $"T{mod.Tiers[0].Tier}–{worstTier}";

    private void AddHeading(string text) => Rows.Children.Add(new TextBlock
    {
        Text = text, FontSize = 15, Foreground = Find("MutedBrush"), Margin = new Thickness(8, Rows.Children.Count > 0 ? 14 : 4, 8, 4),
    });

    private StackPanel CreateIcons(IEnumerable<string> items)
    {
        var area = new StackPanel { Orientation = Orientation.Horizontal, Width = 74, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items)
        {
            var icon = CreateIcon(item, 38);
            icon.Margin = new Thickness(area.Children.Count > 0 ? -10 : 0, 0, 0, 0);
            area.Children.Add(icon);
        }
        return area;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _tab.Search = Search.Text;
        SearchPlaceholder.Visibility = VisibleWhen(Search.Text.Length == 0);
        Scroller.ScrollToTop();
        Refresh();
    }

    // Nur zum Tippen nimmt das Fenster dem Spiel den Fokus
    private void OnSearchClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        Activate();
        Search.Focus();
    }

    // Gewünschte Mods stehen oben, bei ihnen zählen nur die Tiers, die gut genug sind
    private void ShowMods(AffixItem item, IReadOnlyList<ModOdds> mods)
    {
        var hits = mods.Select(mod => (Mod: mod, Part: OrbComparison.WantedPart(mod, Wanted))).Where(entry => entry.Part is not null).ToList();
        var hasLords = mods.Any(mod => mod.Lord is not null);
        foreach (var (mod, part) in hits)
            AddMod(item, mod, part, hasLords);
        if (hits.Count > 1 && hits.Any(entry => entry.Part!.Chance is not null))
            AddTotal(ChanceText(hits.Sum(entry => entry.Part!.Chance ?? 0), hits.Any(entry => entry.Part!.Chance is null)));
        if (hits.Count > 0 && hits.Count < mods.Count)
            Rows.Children.Add(new Border { Height = 10 });
        foreach (var mod in mods.Except(hits.Select(entry => entry.Mod)))
            AddMod(item, mod, null, hasLords);
    }

    private void AddTotal(string chance)
    {
        var content = new DockPanel { Height = 38 };
        AddRight(content, CreateNumber(chance, "AccentBrush", 19, TextAlignment.Right, 17), 104);
        var label = CreateText("Zusammen", 17);
        label.Foreground = Find("MutedBrush");
        content.Children.Add(label);
        Rows.Children.Add(new Border
        {
            Padding = new Thickness(8, 0, 8, 0), BorderBrush = Find("LineBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = content,
        });
    }

    private void AddMod(AffixItem item, ModOdds mod, ModOdds? wanted, bool hasLords)
    {
        var ink = wanted is null ? "TextBrush" : "AccentBrush";
        var content = new DockPanel { MinHeight = 38 };
        AddRight(content, CreateNumber(Percent((wanted ?? mod).Chance), "TextBrush", 19, TextAlignment.Right, 17), 66);
        AddRight(content, CreateNumber(TierRange(wanted ?? mod), ink, 17), 52);
        AddRight(content, CreateKind(mod.Kind), 48);
        if (hasLords)
        {
            var lord = CreateText(mod.Lord ?? "", 16);
            lord.Foreground = Find("MutedBrush");
            AddRight(content, lord, 80);
        }
        var name = CreateText(mod.Name, 17);
        name.Foreground = Find(ink);
        content.Children.Add(name);

        var isOpen = _tab.OpenMod == mod.Key;
        var button = new Button { Style = (Style)FindResource("RowButton"), Content = content, ToolTip = mod.Name };
        AutomationProperties.SetName(button, mod.Name);
        button.Click += (_, _) =>
        {
            _tab.OpenMod = isOpen ? null : mod.Key;
            Refresh();
        };
        Rows.Children.Add(button);
        if (isOpen)
            AddTiers(item, mod, wanted);
    }

    private void AddTiers(AffixItem item, ModOdds mod, ModOdds? wanted)
    {
        var area = new StackPanel { Margin = new Thickness(24, 2, 8, 10) };
        foreach (var (tier, isPossible, chance) in mod.Tiers)
        {
            var ink = isPossible ? "TextBrush" : "MutedBrush";
            var result = tier.Level > item.Level ? $"Level {tier.Level}" : isPossible ? Percent(chance) : "–";
            var row = new DockPanel { MinHeight = 30 };
            AddRight(row, CreateNumber(result, ink, 16, TextAlignment.Right), 74);
            if (TierLabel(tier) is { Length: > 0 } label)
            {
                var number = CreateNumber(label, wanted?.Tiers.Any(good => good.Tier == tier) == true ? "AccentBrush" : ink, 16);
                number.Width = 40;
                row.Children.Add(number);
            }
            var text = CreateText(tier.Text, 16);
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(0, 4, 0, 4);
            text.Foreground = Find(ink);
            row.Children.Add(text);
            area.Children.Add(row);
        }
        Rows.Children.Add(area);
    }

    private void ShowEssences(IReadOnlyList<SpecialMod> essences)
    {
        var prices = _prices.FindTotals(essences.Select(essence => new[] { essence.Source }));
        foreach (var (essence, price) in essences.Zip(prices))
        {
            var icon = CreateIcon(essence.Source, 42);
            icon.Margin = new Thickness(0, 0, 10, 0);
            var source = CreateText(essence.Source, 16);
            source.Foreground = Find("MutedBrush");
            var effect = new TextBlock { Text = essence.Text, TextWrapping = TextWrapping.Wrap, Foreground = Find(IsWanted(essence) ? "AccentBrush" : "TextBrush") };
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { effect, source } };

            var content = new DockPanel { Children = { icon } };
            var cost = CreatePrice(price, 17, 22);
            cost.HorizontalAlignment = HorizontalAlignment.Right;
            AddRight(content, new Grid { Children = { cost } }, 84);
            AddRight(content, CreateNumber(essence.Tier is { } tier ? $"T{tier}" : "", "TextBrush", 17), 32);
            AddRight(content, CreateKind(essence.Kind), 48);
            content.Children.Add(text);
            var button = CreateChoice("EssenceButton", content, essence == _tab.Essence, () => _tab.Essence = essence);
            AutomationProperties.SetName(button, essence.Source);
            Rows.Children.Add(button);
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();

    private void OnAnswerClick(object sender, RoutedEventArgs e) => AnswerRequested?.Invoke();

    private void OnAskClick(object sender, RoutedEventArgs e) => AskRequested?.Invoke();

    // Übernimmt Orb, Stärke und Omen eines Schritts von Claude, wenn es ihn hier gibt
    public void ShowStep(CraftStep step)
    {
        if (_tab.Item is not { } item || CraftingOrbs.For(item).FirstOrDefault(orb => Same(orb.Label, step.Orb)) is not { } orb)
            return;
        _tab.Orb = orb.Label;
        _tab.Picking = null;
        _tab.OpenMod = null;
        // Ohne Angabe meint Claude die erste
        _tab.Strength = Math.Max(0, orb.Strengths.ToList().FindIndex(option => Same(option.Label, step.Strength)));
        _tab.Omen = orb.Omens.FirstOrDefault(option => Same(option.Label, step.Omen))?.Label;
        _tab.Lord = orb.Lords?.FirstOrDefault(option => Same(option.Label, step.Lord))?.Label;
        if (step.Essence is { } essence)
            _tab.Essence = CraftingOrbs.EssencesFor(item).FirstOrDefault(option => option.Source.Contains(essence, StringComparison.OrdinalIgnoreCase)) ?? _tab.Essence;
        if (step.MarkedMod is { } mod)
            _tab.Marked = item.Affixes.FirstOrDefault(affix => Same(affix.Name, mod))?.Identity ?? _tab.Marked;
        Scroller.ScrollToTop();
        Refresh();
    }

    private static bool Same(string label, string? wanted) => wanted is not null && label.Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase);

    private RadioButton CreateChoice(string style, object content, bool isChecked, Action choose)
    {
        var button = new RadioButton { Style = (Style)FindResource(style), Content = content, IsChecked = isChecked };
        button.Click += (_, _) =>
        {
            choose();
            Refresh();
        };
        return button;
    }

    private FrameworkElement CreateSegment(IEnumerable<RadioButton> options)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var option in options)
            row.Children.Add(option);
        return new Border
        {
            Padding = new Thickness(3), CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left,
            Background = Find("SurfaceBrush"), Child = row,
        };
    }

    private StackPanel CreatePrice(UnitAmount? price, double fontSize, double iconSize)
    {
        var area = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (price is null)
        {
            area.Children.Add(CreateNumber("–", "TextBrush", fontSize));
            return area;
        }
        var icon = CreateIcon(price.UnitName, iconSize);
        icon.Margin = new Thickness(5, 0, 0, 0);
        icon.ToolTip = price.UnitName;
        area.Children.Add(CreateNumber(icon.Source is null ? $"{price.Number} {price.UnitName}" : price.Number, "TextBrush", fontSize));
        if (icon.Source is not null)
            area.Children.Add(icon);
        return area;
    }

    private Image CreateIcon(string? item, double size)
    {
        var icon = new Image { Width = size, Height = size, Source = item is null ? null : _icons.Get(_prices.FindImage(item)) };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        return icon;
    }

    private InlineNumber CreateNumber(string text, string ink, double size, TextAlignment alignment = TextAlignment.Left, double? textSize = null) =>
        new(text, size, textSize ?? size) { Foreground = Find(ink), TextAlignment = alignment };

    private TextBlock CreateKind(string kind)
    {
        var text = CreateText(kind, 15);
        text.Foreground = Find("MutedBrush");
        return text;
    }

    private static TextBlock CreateText(string text, double size) => new()
    {
        Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static void AddRight(DockPanel row, FrameworkElement element, double width = double.NaN)
    {
        element.Width = width;
        element.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(element, Dock.Right);
        row.Children.Add(element);
    }

    private static Visibility VisibleWhen(bool isVisible) => isVisible ? Visibility.Visible : Visibility.Collapsed;

    private string TierRange(ModOdds mod)
    {
        var tiers = mod.Tiers.Where(tier => tier.IsPossible).Select(tier => tier.Tier).ToList();
        return tiers.Count > 1 ? $"T{tiers.Min(tier => tier.Tier)}–{tiers.Max(tier => tier.Tier)}" : TierLabel(tiers[0]);
    }

    // Leer bei Mods aus Essence, Knochen oder Bloodvial, die kein Orb bringt
    private string TierLabel(PoolTier tier) =>
        _tab.Item!.Pool.Mods.Any(mod => mod.Tiers.Any(known => known.Tier == tier.Tier && known.Text == tier.Text))
        || _tab.Item.Pool.Specials.Any(mod => mod.Tier == tier.Tier && mod.Text == tier.Text) ? $"T{tier.Tier}" : "";

    private static string ChanceText(double known, bool hasUnknown) =>
        !hasUnknown ? Percent(known) : known > 0 ? $"{Percent(known)} + ?" : "?";

    private static string Percent(double? chance) => chance switch
    {
        null => "?",
        >= 0.995 => "100 %",
        >= 0.0995 => $"{Math.Round(chance.Value * 100)} %",
        >= 0.001 => $"{(chance.Value * 100).ToString("0.0", NumberText.German)} %",
        _ => "<0,1 %",
    };

    private Brush Find(string key) => (Brush)FindResource(key);
}
