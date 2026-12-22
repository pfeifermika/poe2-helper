using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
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
    private const double SmallestOrbWidth = 90;
    private const double ScreenMargin = 40;
    private const string AllMods = "Alle Mods";

    private readonly PriceCheck _prices;
    private readonly AppSettings _settings;
    private readonly IconStore _icons = new();

    private AffixItem? _item;
    private HashSet<(string, string, int?)> _added = [];
    private double _height = FullHeight;
    private double _maxWidth = FullWidth;
    private double _maxHeight = FullHeight;
    private string _orb = AllMods;
    private int _strength;
    private string? _omen;
    private string? _lord;
    private (string, string, int?)? _marked;
    private HashSet<(string, string, int?)> _unwanted = [];
    private SpecialMod? _essence;
    private string? _openMod;

    public event Action? AskRequested;

    public event Action? AnswerRequested;

    public event Action? SettingsRequested;

    // Ein Stern oder ein Kreuz hat sich geändert
    public event Action? WishesChanged;

    public IReadOnlyList<string> Unwanted =>
        _item?.Affixes.Where(IsUnwanted).Select(affix => affix.Key).ToList() ?? [];

    protected override WindowOffset? SavedPosition
    {
        get => _settings.AffixPosition;
        set => _settings.Change(() => _settings.AffixPosition = value);
    }

    public AffixWindow(PriceCheck prices, AppSettings settings)
    {
        InitializeComponent();
        _prices = prices;
        _settings = settings;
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
        FitName();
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
        DockPanel.SetDock(ItemName, fits ? Dock.Left : Dock.Bottom);
        ItemName.Margin = new Thickness(0, 0, 12, fits ? 0 : 6);
        LevelText.HorizontalAlignment = fits ? HorizontalAlignment.Right : HorizontalAlignment.Left;
    }

    // Kurz bei Annulment und korrumpierten Items, dann nur in der Breite
    protected override bool CanResize(bool vertical) => !vertical || !double.IsNaN(Body.Height);

    protected override Size Resize(double width, double height)
    {
        Width = Math.Clamp(width, SmallestWidth, _maxWidth);
        OrbRow.Columns = OrbColumns(OrbRow.Children.Count);
        FitName();
        if (!double.IsNaN(Body.Height))
            Body.Height = _height = Math.Clamp(height, SmallestHeight, _maxHeight);
        return new Size(Width, _height);
    }

    protected override void SaveSize() => _settings.Change(() => _settings.AffixSize = new WindowSize(Width, _height));

    // hasOther: Claude hat zu einem anderen Item geantwortet
    public void ShowTalk(TalkState state, bool hasOther)
    {
        TalkMark.Visibility = VisibleWhen(state is TalkState.Open or TalkState.Answered);
        AskLabel.Text = state switch
        {
            TalkState.Working => "Claude arbeitet",
            TalkState.Answered => "Antwort öffnen",
            TalkState.Open => "Gespräch öffnen",
            _ => "Claude fragen",
        };
        AnswerButton.Visibility = VisibleWhen(hasOther);
        FitName();
    }

    // unwanted: die gemerkten Kreuze, falls es ein anderes Item ist. isOther: sicher ein anderes. Gibt zurück, ob es noch dasselbe Item ist.
    public bool ShowItem(AffixItem item, IReadOnlyList<string> unwanted, bool isOther = false)
    {
        var isSame = false;
        if (!isOther && _item is { } old)
        {
            var before = old.Affixes.Select(affix => affix.Identity).ToHashSet();
            var after = item.Affixes.Select(affix => affix.Identity).ToHashSet();
            // Beim Craften ändert sich der Name eines Magics, was drauf bleibt behält aber seinen Wert
            isSame = old.Base == item.Base && old.Level == item.Level
                && (old.Name == item.Name || old.IsMagic && old.Affixes.Any(affix =>
                    item.Affixes.Any(other => other.Identity == affix.Identity && other.Text == affix.Text)));
            // Nochmal kopiert bleibt der neue Mod markiert
            if (isSame && !before.SetEquals(after))
                _added = after.Except(before).ToHashSet();
        }
        if (!isSame)
        {
            _added = [];
            _openMod = null;
            _marked = null;
            _unwanted = item.Affixes.Where(affix => !affix.IsFractured && unwanted.Contains(affix.Key)).Select(affix => affix.Identity).ToHashSet();
            Search.Clear();
        }
        // Ein Fractured Mod kann nicht mehr weg
        _unwanted.IntersectWith(item.Affixes.Where(affix => !affix.IsFractured).Select(affix => affix.Identity));
        _item = item;
        AskButton.Visibility = VisibleWhen(ClaudeCode.Find() is not null);

        var orbs = CraftingOrbs.For(item);
        var current = orbs.FirstOrDefault(orb => orb.Label == _orb);
        if (_orb != AllMods && (current is null || !isSame && !IsUsable(item, current)))
            _orb = (orbs.FirstOrDefault(orb => IsUsable(item, orb)) ?? orbs[0]).Label;
        Scroller.ScrollToTop();
        Refresh();
        return isSame;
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
        if (_item is not { } item)
            return;
        ItemName.Text = item.Name;
        ItemLevel.Text = item.Level.ToString();
        FitName();

        var orbs = CraftingOrbs.For(item);
        var current = orbs.FirstOrDefault(orb => orb.Label == _orb);
        var strength = current is not { Strengths.Count: > 0 } ? null : current.Strengths[Math.Min(_strength, current.Strengths.Count - 1)];
        var omen = current?.Omens.FirstOrDefault(option => option.Label == _omen);
        var lord = current?.Lords?.FirstOrDefault(option => option.Label == _lord);
        var essences = CraftingOrbs.EssencesFor(item)
            .Where(essence => current is not { Effect: OrbEffect.Essence } || AffixOdds.Calculate(item, current, 0, omen, essence).Problem is null)
            .ToList();
        _essence = essences.FirstOrDefault(mod => mod.Source == _essence?.Source && mod.Text == _essence?.Text) ?? essences.FirstOrDefault();
        var markable = current is null ? [] : item.Affixes.Where(affix => CraftingOrbs.CanMark(current, affix)).ToList();
        var marked = markable.FirstOrDefault(affix => affix.Identity == _marked) ?? markable.FirstOrDefault(IsUnwanted);
        var outcome = current is not null ? AffixOdds.Calculate(item, current, strength?.MinLevel ?? 0, omen, _essence, lord?.Label, marked)
            : new Outcome(item.Lock, [], new Dictionary<ItemAffix, double>());

        ShowSlots(Prefixes, AffixKind.Prefix, item, outcome, markable, marked);
        ShowSlots(Suffixes, AffixKind.Suffix, item, outcome, markable, marked);
        Rows.Children.Clear();
        if (item.Lock is null)
        {
            ShowChoices(item, orbs, current, strength, omen, lord);
            if (current is null)
                outcome = outcome with { Problem = ShowAll(item) };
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

    private void ShowSlots(StackPanel area, string kind, AffixItem item, Outcome outcome, IReadOnlyList<ItemAffix> markable, ItemAffix? marked)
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
                    : _added.Contains(affix.Identity) ? Find("AccentBrush") : Brushes.Transparent,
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
                    _marked = affix.Identity;
                    Refresh();
                };
            }
            area.Children.Add(slot);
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

    private bool IsUnwanted(ItemAffix affix) => _unwanted.Contains(affix.Identity);

    private void ToggleUnwanted(ItemAffix affix)
    {
        var isAdded = _unwanted.Add(affix.Identity);
        if (isAdded)
            _marked = affix.Identity;
        else
            _unwanted.Remove(affix.Identity);
        if (!isAdded && _marked == affix.Identity)
            _marked = null;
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
        var list = new Path
        {
            Data = Geometry.Parse("M0,0 H3 V3 H0 Z M7,0 H26 V3 H7 Z M0,8 H3 V11 H0 Z M7,8 H26 V11 H7 Z M0,16 H3 V19 H0 Z M7,16 H26 V19 H7 Z"),
            Width = 26, Height = 19, Margin = new Thickness(0, 12, 0, 11), Fill = Find("TextBrush"),
        };
        AddOrb(AllMods, list, true);
        foreach (var orb in orbs)
        {
            var isUsable = IsUsable(item, orb);
            var icon = CreateIcon(orb == current && strength is not null ? strength.Item : orb.Strengths.FirstOrDefault()?.Item ?? _essence?.Source, 42);
            icon.Opacity = isUsable ? 1 : 0.4;
            AddOrb(orb.Label, icon, isUsable);
        }
        OrbRow.Columns = OrbColumns(OrbRow.Children.Count);
        SearchField.Visibility = VisibleWhen(current is null);
        OrbOptions.Visibility = VisibleWhen(current is not null);
        Omens.Children.Clear();
        if (current is null)
            return;

        var used = strength?.Item ?? _essence?.Source ?? "";
        Strengths.Children.Clear();
        Strengths.Children.Add(current.Strengths.Count > 1
            ? CreateSegment(current.Strengths.Select((option, i) =>
                CreateChoice("SegmentButton", option.Label, option == strength, () => _strength = i)))
            : CreateText(used, 17));

        if (current.Omens.Count > 0)
        {
            var segment = CreateSegment(current.Omens.Select(option => CreateOmenChoice(option, option == omen))
                .Prepend(CreateChoice("SegmentButton", "Ohne Omen", omen is null, () => _omen = null)));
            segment.Margin = new Thickness(0, 6, 0, 0);
            Omens.Children.Add(segment);
        }
        if (current.Lords is { Count: > 0 } lords)
        {
            var segment = CreateSegment(lords.Select(option => CreateOmenChoice(option, option == lord, () => _lord = option.Label))
                .Prepend(CreateChoice("SegmentButton", "Ohne Omen", lord is null, () => _lord = null)));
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
            Text = name, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = Find(isUsable ? "TextBrush" : "MutedBrush"),
        };
        var button = CreateChoice("OrbButton", new StackPanel { Children = { icon, label } }, name == _orb, () =>
        {
            _orb = name;
            _openMod = null;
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
        var button = CreateChoice("SegmentButton", content, isChecked, choose ?? (() => _omen = omen.Label));
        button.ToolTip = omen.Item;
        AutomationProperties.SetName(button, omen.Item);
        return button;
    }

    // Gibt die Meldung zurück, wenn die Liste leer ist
    private string? ShowAll(AffixItem item)
    {
        var all = ModSources.For(item, IsUnwanted);
        if (all.Count == 0)
            return "Alle Plätze sind belegt. Kreuze oben an, was weg kann.";
        var found = all.Where(row => row.Mod.Name.Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(row => _settings.MarkedMods.Contains(row.Mod.Key)).ThenByDescending(row => row.Mod.Chance ?? -1).ToList();
        foreach (var row in found)
            AddMod(item, row.Mod, _settings.MarkedMods.Contains(row.Mod.Key), false, row.Item);
        return found.Count == 0 ? "Kein Mod gefunden." : null;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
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

    private void ShowMods(AffixItem item, IReadOnlyList<ModOdds> mods)
    {
        var marked = mods.Where(mod => _settings.MarkedMods.Contains(mod.Key)).ToList();
        var hasLords = mods.Any(mod => mod.Lord is not null);
        foreach (var mod in marked)
            AddMod(item, mod, true, hasLords);
        if (marked.Count > 1 && marked.Any(mod => mod.Chance is not null))
            AddTotal(marked.Any(mod => mod.Chance is null) ? null : marked.Sum(mod => mod.Chance));
        if (marked.Count > 0 && marked.Count < mods.Count)
            Rows.Children.Add(new Border { Height = 10 });
        foreach (var mod in mods.Except(marked))
            AddMod(item, mod, false, hasLords);
    }

    private void AddTotal(double? chance)
    {
        var content = new DockPanel { Height = 38 };
        AddRight(content, CreateNumber(Percent(chance), "TextBrush", 19, TextAlignment.Right, 17), 66);
        var label = CreateText("Zusammen", 17);
        label.Foreground = Find("MutedBrush");
        content.Children.Add(label);
        Rows.Children.Add(new Border
        {
            Margin = new Thickness(36, 0, 0, 0), Padding = new Thickness(8, 0, 8, 0),
            BorderBrush = Find("LineBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = content,
        });
    }

    private void AddMod(AffixItem item, ModOdds mod, bool isMarked, bool hasLords, string? source = null)
    {
        var star = new ToggleButton { Style = (Style)FindResource("StarButton"), IsChecked = isMarked };
        star.Click += (_, _) =>
        {
            _settings.Change(() =>
            {
                if (!_settings.MarkedMods.Remove(mod.Key))
                    _settings.MarkedMods.Add(mod.Key);
            });
            WishesChanged?.Invoke();
            Refresh();
        };

        var content = new DockPanel { MinHeight = 38 };
        AddRight(content, CreateNumber(Percent(mod.Chance), "TextBrush", 19, TextAlignment.Right, 17), 66);
        if (source is null)
        {
            AddRight(content, CreateNumber(TierRange(mod), "TextBrush", 17), 52);
        }
        else
        {
            var icon = CreateIcon(source, 32);
            icon.ToolTip = source;
            AddRight(content, icon, 32);
        }
        AddRight(content, CreateKind(mod.Kind), 48);
        if (hasLords)
        {
            var lord = CreateText(mod.Lord ?? "", 16);
            lord.Foreground = Find("MutedBrush");
            AddRight(content, lord, 80);
        }
        var name = CreateText(mod.Name, 17);
        if (source is not null)
        {
            name.TextWrapping = TextWrapping.Wrap;
            name.Margin = new Thickness(0, 6, 0, 6);
        }
        content.Children.Add(name);

        var key = mod.Key + source;
        var isOpen = _openMod == key;
        var button = new Button { Style = (Style)FindResource("RowButton"), Content = content, ToolTip = mod.Name };
        AutomationProperties.SetName(button, mod.Name);
        button.Click += (_, _) =>
        {
            _openMod = isOpen ? null : key;
            Refresh();
        };
        Rows.Children.Add(new DockPanel { Children = { star, button } });
        if (isOpen)
            AddTiers(item, mod);
    }

    private void AddTiers(AffixItem item, ModOdds mod)
    {
        var area = new StackPanel { Margin = new Thickness(44, 2, 8, 10) };
        foreach (var (tier, isPossible, chance) in mod.Tiers)
        {
            var ink = isPossible ? "TextBrush" : "MutedBrush";
            var result = tier.Level > item.Level ? $"Level {tier.Level}" : isPossible ? Percent(chance) : "–";
            var row = new DockPanel { MinHeight = 30 };
            AddRight(row, CreateNumber(result, ink, 16, TextAlignment.Right), 74);
            if (TierLabel(tier) is { Length: > 0 } label)
            {
                var number = CreateNumber(label, ink, 16);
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
            var text = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { new TextBlock { Text = essence.Text, TextWrapping = TextWrapping.Wrap }, source },
            };

            var content = new DockPanel { Children = { icon } };
            var cost = CreatePrice(price, 17, 22);
            cost.HorizontalAlignment = HorizontalAlignment.Right;
            AddRight(content, new Grid { Children = { cost } }, 84);
            AddRight(content, CreateNumber(essence.Tier is { } tier ? $"T{tier}" : "", "TextBrush", 17), 32);
            AddRight(content, CreateKind(essence.Kind), 48);
            content.Children.Add(text);
            var button = CreateChoice("EssenceButton", content, essence == _essence, () => _essence = essence);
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
        if (_item is not { } item || CraftingOrbs.For(item).FirstOrDefault(orb => Same(orb.Label, step.Orb)) is not { } orb)
            return;
        _orb = orb.Label;
        _openMod = null;
        // Ohne Angabe meint Claude die erste
        _strength = Math.Max(0, orb.Strengths.ToList().FindIndex(option => Same(option.Label, step.Strength)));
        _omen = orb.Omens.FirstOrDefault(option => Same(option.Label, step.Omen))?.Label;
        _lord = orb.Lords?.FirstOrDefault(option => Same(option.Label, step.Lord))?.Label;
        if (step.Essence is { } essence)
            _essence = CraftingOrbs.EssencesFor(item).FirstOrDefault(option => option.Source.Contains(essence, StringComparison.OrdinalIgnoreCase)) ?? _essence;
        if (step.MarkedMod is { } mod)
            _marked = item.Affixes.FirstOrDefault(affix => Same(affix.Name, mod))?.Identity ?? _marked;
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
        _item!.Pool.Mods.Any(mod => mod.Tiers.Any(known => known.Tier == tier.Tier && known.Text == tier.Text))
        || _item.Pool.Specials.Any(mod => mod.Tier == tier.Tier && mod.Text == tier.Text) ? $"T{tier.Tier}" : "";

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
