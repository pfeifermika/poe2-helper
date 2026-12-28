using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Poe2Helper.Kurse;

namespace Poe2Helper.Filters;

// Seite „Filter“: gespeicherte Filter zum Einfügen in die Suche des Spiels, mit Editor.
internal sealed partial class FilterPage : OverlayPage
{
    // Darunter stehen die Arten der Tablets in zwei Reihen
    private const double WideWidth = 590;
    private const double LabelWidth = 72;
    // Ohne gesetztes Tier zeigt die Liste das Bild einer hohen Waystone
    private const int PictureTier = 15;
    private const int StartTier = 15;
    private const int HighestProperty = 300;
    private const int MostNamed = 3;

    private static readonly TimeSpan NoteTime = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan CopiedTime = TimeSpan.FromSeconds(1.2);

    private static readonly Dictionary<GroupKind, string> GroupNames =
        new() { [GroupKind.All] = "All of", [GroupKind.Any] = "Any of", [GroupKind.None] = "None of" };

    // Items ist eine Liste oder fließt um, das Feld zum Hinzufügen steht darin immer zuletzt
    private sealed record GroupView(ModGroup Group, Border Box, Panel Items, FrameworkElement FieldArea, TextBox Field);

    private readonly OnlineCatalog<FilterCatalog> _catalog;
    private readonly FilterStore _store;
    private readonly IconStore _icons = new();
    private readonly List<(Image Image, string Url)> _pictures = [];
    private readonly List<GroupView> _groups = [];
    private readonly DispatcherTimer _noteEnd = new() { Interval = NoteTime };
    private readonly DispatcherTimer _copiedEnd = new() { Interval = CopiedTime };
    private StackPanel _groupArea = new();
    private UniformGrid? _types;
    // null, solange die Liste zu sehen ist
    private ItemFilter? _filter;
    private GroupView? _picking;
    private ItemFilter? _inserted;
    private string _insertedText = "";
    private (int Index, ItemFilter Filter)? _deleted;
    private bool _isInserting;
    private bool _isLoading;

    private FilterCatalog Catalog => _catalog.Catalog;

    public FilterPage(OnlineCatalog<FilterCatalog> catalog, FilterStore store)
    {
        InitializeComponent();
        // Name und Löschen stehen in der zweiten Zeile des Overlays
        Layout.Children.Remove(EditRow);
        _catalog = catalog;
        _store = store;
        _noteEnd.Tick += (_, _) => HideNote();
        _copiedEnd.Tick += (_, _) => ShowCopied(false);
        ShowList();
    }

    // Nach dem Öffnen steht kein Haken mehr vom letzten Mal da
    protected override void OnOpened()
    {
        _inserted = null;
        _insertedText = "";
        if (_filter is null)
            ShowList();
        else
            ShowFooter();
        LoadPictures();
    }

    protected override void OnPageWidthChanged() => FitTypes();

    private void FitTypes()
    {
        if (_types is not null)
            _types.Rows = PageWidth < WideWidth ? 2 : 1;
    }

    private void ShowList()
    {
        ClosePicker();
        _filter = null;
        _groups.Clear();
        _pictures.Clear();
        ShowParts(isEditor: false);
        Body.Children.Clear();
        Body.Margin = new Thickness(8);
        if (_store.Filters.Count == 0)
            AddEmptyList();
        else
        {
            AddKind(FilterKind.Waystone);
            AddKind(FilterKind.Tablet);
        }
    }

    private void ShowParts(bool isEditor)
    {
        Footer.Visibility = VisibleIf(isEditor);
        SetSubHeader(isEditor ? EditRow : null);
    }

    private static string NameOf(FilterKind kind) => kind == FilterKind.Waystone ? "Waystones" : "Tablets";

    private void AddEmptyList()
    {
        Body.Children.Add(new TextBlock
        {
            Text = "Noch keine Filter", Margin = new Thickness(0, 24, 0, 16), HorizontalAlignment = HorizontalAlignment.Center, Foreground = Find("MutedBrush"),
        });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 20) };
        foreach (var kind in Enum.GetValues<FilterKind>())
        {
            var button = new Button { Style = FindStyle("ActionButton"), Margin = new Thickness(5, 0, 5, 0), Content = $"Für {NameOf(kind)}" };
            button.Click += (_, _) => AddFilter(kind);
            buttons.Children.Add(button);
        }
        Body.Children.Add(buttons);
    }

    private void AddKind(FilterKind kind)
    {
        var header = new DockPanel { Margin = new Thickness(0, Body.Children.Count > 0 ? 6 : 0, 0, 0) };
        var add = CreateIconButton("PlusShape", $"Neuer Filter für {NameOf(kind)}");
        add.Click += (_, _) => AddFilter(kind);
        DockPanel.SetDock(add, Dock.Right);
        header.Children.Add(add);
        header.Children.Add(new TextBlock
        {
            Text = NameOf(kind), Margin = new Thickness(10, 0, 0, 0), FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Foreground = Find("MutedBrush"),
        });
        Body.Children.Add(header);
        foreach (var filter in _store.Filters.Where(filter => filter.Kind == kind))
            Body.Children.Add(CreateFilterRow(filter));
    }

    private FrameworkElement CreateFilterRow(ItemFilter filter)
    {
        var text = SearchText.Build(filter, Catalog);
        var name = filter.NameIn(Catalog);
        var isTooLong = text.Length > SearchText.Limit;

        var edit = CreateIconButton("PenShape", $"{name} bearbeiten");
        edit.Click += (_, _) => ShowEditor(filter);
        DockPanel.SetDock(edit, Dock.Right);

        var content = new DockPanel();
        var picture = CreatePicture(filter.Kind, PictureKeyOf(filter), 38);
        picture.Margin = new Thickness(0, 0, 12, 0);
        content.Children.Add(picture);
        if (filter == _inserted)
        {
            var mark = CreateShape("CheckShape", "AccentBrush");
            mark.StrokeThickness = 2.2;
            mark.Margin = new Thickness(10, 0, 4, 0);
            AutomationProperties.SetName(mark, "Eingefügt");
            DockPanel.SetDock(mark, Dock.Right);
            content.Children.Add(mark);
        }
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        lines.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis });
        lines.Children.Add(isTooLong
            ? new TextBlock { Text = "Zu lang", FontSize = 15, Foreground = Find("ErrorBrush") }
            : CreateSummary(filter, name));
        content.Children.Add(lines);

        var insert = new Button
        {
            Style = FindStyle("RowButton"), Padding = new Thickness(10, 8, 6, 8), Content = content, IsEnabled = text.Length > 0 && !isTooLong,
        };
        AutomationProperties.SetName(insert, $"{name} einfügen");
        insert.Click += (_, _) => Insert(filter);

        var row = new DockPanel();
        row.Children.Add(edit);
        row.Children.Add(insert);
        return new Border { CornerRadius = new CornerRadius(5), Background = filter == _inserted ? Find("SurfaceBrush") : null, Child = row };
    }

    private WrapPanel CreateSummary(ItemFilter filter, string name)
    {
        var parts = new List<string>();
        if (filter.Tier is { } tier)
            parts.Add($"Tier {tier}{(tier < ItemFilter.MaxTier ? "+" : "")}");
        if (string.Join(", ", filter.Types) is { Length: > 0 } types && types != name)
            parts.Add(types);
        parts.AddRange(ItemProperty.All.Where(property => filter.Minimums.ContainsKey(property.Name))
            .Select(property => $"{property.Name} {filter.Minimums[property.Name]}+"));
        // 10 Uses sind bei Tablets der Normalfall
        if (filter.Kind == FilterKind.Tablet && filter.Uses != ItemFilter.MaxUses)
            parts.Add($"{filter.Uses ?? 1}+ Uses");
        parts.AddRange(filter.Groups.Where(group => group.Mods.Count > 0).Select(group => Summarize(filter, group)));

        var summary = new WrapPanel();
        foreach (var part in parts)
        {
            summary.Children.Add(new TextBlock
            {
                Text = part, FontSize = 15, Margin = new Thickness(0, 0, 14, 0), Foreground = Find("MutedBrush"), TextWrapping = TextWrapping.Wrap,
            });
        }
        return summary;
    }

    private string Summarize(ItemFilter filter, ModGroup group)
    {
        var names = group.Mods.Take(MostNamed).Select(choice => Catalog.Find(filter.Kind, choice.Id)?.Name ?? choice.Id);
        var more = group.Mods.Count > MostNamed ? $" +{group.Mods.Count - MostNamed}" : "";
        return (group.Kind == GroupKind.None ? "ohne " : "") + string.Join(group.Kind == GroupKind.Any ? " / " : ", ", names) + more;
    }

    private static string PictureKeyOf(ItemFilter filter) => filter.Kind == FilterKind.Waystone
        ? (filter.Tier ?? PictureTier).ToString()
        : filter.Types.FirstOrDefault() ?? ItemFilter.AllTypes[0];

    private void AddFilter(FilterKind kind)
    {
        var filter = ItemFilter.Create(kind);
        _store.Filters.Add(filter);
        ShowEditor(filter);
    }

    private void ShowEditor(ItemFilter filter)
    {
        ClosePicker();
        HideNote();
        _filter = filter;
        _pictures.Clear();
        ShowParts(isEditor: true);
        NameField.Text = filter.Name;
        Body.Children.Clear();
        Body.Margin = new Thickness(0);
        Body.Children.Add(CreateProperties(filter));
        _groupArea = new StackPanel { Margin = new Thickness(16, 4, 16, 16) };
        Body.Children.Add(new Border { BorderBrush = Find("LineBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = _groupArea });
        ShowGroups();
        ShowFooter();
        Scroller.ScrollToTop();
    }

    private Grid CreateProperties(ItemFilter filter)
    {
        var grid = new Grid { Margin = new Thickness(12, 12, 12, 16) };
        for (var column = 0; column < ItemProperty.All.Count; column++)
            grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var row = 0; row < 2; row++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        if (filter.Kind == FilterKind.Waystone)
        {
            AddCell("Tier", CreateStepper("Tier", filter.Tier, 1, ItemFilter.MaxTier, value => filter.Tier = value, start: StartTier), 0, 0);
            AddCell("Rarity", CreateRarities(filter), 0, 1, 3);
            foreach (var (column, property) in ItemProperty.All.Index())
            {
                int? minimum = filter.Minimums.TryGetValue(property.Name, out var value) ? value : null;
                AddCell(property.Name, CreateStepper(property.Name, minimum, 0, HighestProperty, SetMinimum, property.Step, property.Start, "%"), 1, column);

                void SetMinimum(int? next)
                {
                    if (next is { } number)
                        filter.Minimums[property.Name] = number;
                    else
                        filter.Minimums.Remove(property.Name);
                }
            }
        }
        else
        {
            var types = CreateTypes(filter);
            types.Margin = new Thickness(3, 0, 3, 0);
            Grid.SetColumnSpan(types, ItemProperty.All.Count);
            grid.Children.Add(types);
            AddCell("Uses", CreateStepper("Uses", filter.Uses, 1, ItemFilter.MaxUses, value => filter.Uses = value, start: ItemFilter.MaxUses), 1, 0);
            AddCell("Rarity", CreateRarities(filter), 1, 1, 3);
        }
        return grid;

        void AddCell(string label, FrameworkElement content, int row, int column, int span = 1)
        {
            var cell = new StackPanel { Margin = new Thickness(4, row > 0 ? 12 : 0, 4, 0) };
            cell.Children.Add(new TextBlock
            {
                Text = label, FontSize = 15, Margin = new Thickness(0, 0, 0, 4), Foreground = Find("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis,
            });
            cell.Children.Add(content);
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            Grid.SetColumnSpan(cell, span);
            grid.Children.Add(cell);
        }
    }

    private NumberStepper CreateStepper(
        string name, int? value, int lowest, int highest, Action<int?> save, int step = 1, int? start = null, string unit = "")
    {
        var stepper = new NumberStepper(name, value, lowest, highest, step, start, unit) { Fill = Find("FieldBrush") };
        stepper.Changed += next =>
        {
            save(next);
            OnFilterChanged();
        };
        return stepper;
    }

    private Border CreateRarities(ItemFilter filter)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var rarity in ItemFilter.AllRarities)
            buttons.Children.Add(CreateChoice("SegmentButton", rarity, rarity, filter.Rarities));
        return new Border
        {
            Height = 34, Padding = new Thickness(1, 2, 1, 2), CornerRadius = new CornerRadius(5), HorizontalAlignment = HorizontalAlignment.Left,
            Background = Find("FieldBrush"), Child = buttons,
        };
    }

    private UniformGrid CreateTypes(ItemFilter filter)
    {
        var grid = _types = new UniformGrid();
        FitTypes();
        foreach (var type in ItemFilter.AllTypes)
        {
            var content = new StackPanel();
            content.Children.Add(CreatePicture(FilterKind.Tablet, type, 40));
            content.Children.Add(new TextBlock { Text = type, FontSize = 14, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center });
            grid.Children.Add(CreateChoice("TypeButton", type, content, filter.Types));
        }
        return grid;
    }

    private ToggleButton CreateChoice(string style, string value, object content, List<string> chosen)
    {
        var button = new ToggleButton { Style = FindStyle(style), Content = content, IsChecked = chosen.Contains(value) };
        AutomationProperties.SetName(button, value);
        button.Click += (_, _) =>
        {
            if (!chosen.Remove(value))
                chosen.Add(value);
            OnFilterChanged();
        };
        return button;
    }

    private void OnFilterChanged(bool keepRounding = false)
    {
        if (!keepRounding)
            _filter!.IsRounded = false;
        ShowFooter();
    }

    private void ShowGroups()
    {
        ClosePicker();
        _groups.Clear();
        _groupArea.Children.Clear();
        foreach (var group in _filter!.Groups)
            AddGroup(group);
        ShowMods();
    }

    private void AddGroup(ModGroup group)
    {
        var isFlow = group.Kind == GroupKind.None;
        var placeholder = new TextBlock
        {
            Text = "+ Mod", Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Foreground = Find("MutedBrush"),
        };
        var field = new TextBox { Style = FindStyle("PlainField") };
        AutomationProperties.SetName(field, $"{GroupNames[group.Kind]}, Mod hinzufügen");
        var fieldArea = new Grid { Height = isFlow ? 34 : 40, Margin = new Thickness(isFlow ? 8 : 12, 0, 8, 0), Children = { placeholder, field } };
        if (isFlow)
            fieldArea.Width = 130;

        Panel items = isFlow ? new WrapPanel() : new StackPanel();
        items.Children.Add(fieldArea);
        var box = new Border
        {
            CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent, Background = Find("FieldBrush"),
            Padding = new Thickness(isFlow ? 2 : 0), Child = items,
        };
        var view = new GroupView(group, box, items, fieldArea, field);
        _groups.Add(view);

        field.PreviewMouseLeftButtonDown += (_, _) =>
        {
            TypeInto(field);
            OpenPicker(view);
        };
        field.GotKeyboardFocus += (_, _) => OpenPicker(view);
        field.TextChanged += (_, _) =>
        {
            placeholder.Visibility = VisibleIf(field.Text.Length == 0);
            if (field.Text.Length > 0)
                OpenPicker(view);
            if (_picking == view)
                ShowOptions();
        };

        var row = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LabelWidth) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(new TextBlock { Text = GroupNames[group.Kind], Margin = new Thickness(0, 9, 0, 0) });
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        _groupArea.Children.Add(row);
        if (group == _filter!.Groups.FindLast(other => other.Kind == GroupKind.Any))
            _groupArea.Children.Add(CreateGroupButton(group));
    }

    // Erst mit zwei Mods ist es eine Gruppe, vorher bringt eine zweite nichts
    private Button CreateGroupButton(ModGroup last)
    {
        var plus = CreateShape("SmallPlusShape", "MutedBrush");
        plus.Margin = new Thickness(0, 1, 8, 0);
        var button = new Button
        {
            Style = FindStyle("RowButton"), Height = 32, Margin = new Thickness(LabelWidth, 4, 0, 0), Padding = new Thickness(12, 0, 12, 0),
            HorizontalAlignment = HorizontalAlignment.Left, Tag = last,
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Children = { plus, new TextBlock { Text = "Gruppe", FontSize = 16, Foreground = Find("MutedBrush") } },
            },
        };
        button.Click += (_, _) =>
        {
            var group = new ModGroup { Kind = GroupKind.Any };
            _filter!.Groups.Insert(_filter.Groups.IndexOf(last) + 1, group);
            ShowGroups();
            // Die Auswahl wird so breit wie das neue Feld
            _groupArea.UpdateLayout();
            TypeInto(_groups.Find(view => view.Group == group)!.Field);
        };
        return button;
    }

    private void ShowMods()
    {
        foreach (var view in _groups)
        {
            // Das Feld bleibt stehen, sonst verliert es beim Hinzufügen den Fokus
            while (view.Items.Children.Count > 1)
                view.Items.Children.RemoveAt(0);
            foreach (var (index, choice) in view.Group.Mods.Index())
            {
                var mod = Catalog.Find(_filter!.Kind, choice.Id);
                view.Items.Children.Insert(index, view.Group.Kind == GroupKind.None ? CreateTag(view, choice, mod) : CreateModRow(view, choice, mod, index > 0));
            }
        }
        foreach (var button in _groupArea.Children.OfType<Button>())
            button.Visibility = VisibleIf(button.Tag is ModGroup { Mods.Count: > 1 });
    }

    private Border CreateModRow(GroupView view, ModChoice choice, FilterMod? mod, bool hasLine)
    {
        var content = new DockPanel { Height = 40, Margin = new Thickness(12, 0, 3, 0) };
        var remove = CreateRemoveButton(view, choice, mod);
        DockPanel.SetDock(remove, Dock.Right);
        content.Children.Add(remove);
        if (mod is { Min: not null, Max: not null })
        {
            var stepper = NumberStepper.For(mod, choice.Min);
            stepper.Width = 116;
            stepper.Margin = new Thickness(8, 0, 4, 0);
            stepper.Changed += next =>
            {
                choice.Min = next;
                OnFilterChanged();
            };
            DockPanel.SetDock(stepper, Dock.Right);
            content.Children.Add(stepper);
        }
        content.Children.Add(CreateModName(mod));
        return new Border
        {
            BorderBrush = Find("RowLineBrush"), BorderThickness = new Thickness(0, hasLine ? 1 : 0, 0, 0), Background = Brushes.Transparent,
            ToolTip = mod?.Text, Child = content,
        };
    }

    private Border CreateTag(GroupView view, ModChoice choice, FilterMod? mod)
    {
        var content = new DockPanel { Height = 34, Margin = new Thickness(10, 0, 0, 0) };
        var remove = CreateRemoveButton(view, choice, mod);
        DockPanel.SetDock(remove, Dock.Right);
        content.Children.Add(remove);
        content.Children.Add(CreateModName(mod));
        return new Border { Margin = new Thickness(2), CornerRadius = new CornerRadius(4), Background = Find("SurfaceBrush"), ToolTip = mod?.Text, Child = content };
    }

    // Nach einem Patch kann ein Mod fehlen, in der Suche kommt er dann nicht vor
    private TextBlock CreateModName(FilterMod? mod) => new()
    {
        Text = mod?.Name ?? "Gibt es nicht mehr", VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        Foreground = Find(mod is null ? "ErrorBrush" : "TextBrush"),
    };

    private Button CreateRemoveButton(GroupView view, ModChoice choice, FilterMod? mod)
    {
        var button = CreateIconButton("CrossShape", $"{mod?.Name ?? choice.Id} entfernen", "MutedBrush");
        button.Width = button.Height = 32;
        button.Click += (_, _) =>
        {
            view.Group.Mods.Remove(choice);
            var count = _filter!.Groups.Count;
            _filter.RemoveEmptyGroups();
            if (_filter.Groups.Count < count)
                ShowGroups();
            else
                ShowMods();
            OnFilterChanged();
        };
        return button;
    }

    private void OpenPicker(GroupView view)
    {
        if (_picking == view)
            return;
        ClosePicker();
        _picking = view;
        view.Box.BorderBrush = Find("AccentBrush");
        ShowOptions();
        PickerScroller.ScrollToTop();
        Picker.PlacementTarget = view.Box;
        PickerArea.Width = view.Box.ActualWidth;
        Picker.IsOpen = true;
    }

    private void ClosePicker()
    {
        if (_picking is not { } view)
            return;
        _picking = null;
        Picker.IsOpen = false;
        view.Box.BorderBrush = Brushes.Transparent;
        view.Field.Clear();
    }

    private void ShowOptions()
    {
        var view = _picking!;
        var search = view.Field.Text;
        var isSearching = search.Trim().Length > 0;
        var mods = FindMods(search);
        Options.Children.Clear();
        foreach (var group in mods.GroupBy(mod => mod.Group))
        {
            Options.Children.Add(new TextBlock { Text = group.Key, FontSize = 15, Margin = new Thickness(8, 10, 8, 3), Foreground = Find("MutedBrush") });
            var grid = new UniformGrid { Columns = 2 };
            foreach (var mod in group)
                grid.Children.Add(CreateOption(view, mod, isHit: isSearching && mod == mods[0]));
            Options.Children.Add(grid);
        }
        if (mods.Count == 0)
        {
            Options.Children.Add(new TextBlock
            {
                Text = "Kein Mod gefunden", Margin = new Thickness(0, 22, 0, 14), HorizontalAlignment = HorizontalAlignment.Center, Foreground = Find("MutedBrush"),
            });
        }
        ShowDetail(isSearching ? mods.FirstOrDefault() : null);
    }

    // Schon gewählte Mods bleiben auch dann stehen, wenn sie nicht zur Art des Tablets passen
    private List<FilterMod> FindMods(string search) => Catalog.Mods
        .Where(mod => mod.Kind == _filter!.Kind && (mod.FitsOn(_filter.Types) || _filter.FindGroup(mod.Id) is not null) && mod.Matches(search))
        .ToList();

    private void ShowDetail(FilterMod? mod)
    {
        PickerText.Text = mod?.Text ?? "";
        PickerDetail.Visibility = VisibleIf(mod is not null);
    }

    private Button CreateOption(GroupView view, FilterMod mod, bool isHit)
    {
        var owner = _filter!.FindGroup(mod.Id);
        var content = new DockPanel();
        if (owner == view.Group)
        {
            var mark = CreateShape("CheckShape", "AccentBrush");
            mark.Margin = new Thickness(8, 0, 4, 0);
            DockPanel.SetDock(mark, Dock.Right);
            content.Children.Add(mark);
        }
        content.Children.Add(new TextBlock
        {
            Text = mod.Name, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Find(owner is null || owner == view.Group ? "TextBrush" : "MutedBrush"),
        });
        var button = new Button
        {
            Style = FindStyle("RowButton"), Height = 36, Padding = new Thickness(8, 0, 8, 0), Content = content,
            Background = isHit ? Find("HoverBrush") : Brushes.Transparent,
        };
        AutomationProperties.SetName(button, mod.Name);
        button.MouseEnter += (_, _) => ShowDetail(mod);
        button.Click += (_, _) => Toggle(view, mod);
        return button;
    }

    // Ein Mod steht nur in einer Gruppe, sonst wandert er in die neue
    private void Toggle(GroupView view, FilterMod mod)
    {
        var owner = _filter!.FindGroup(mod.Id);
        var choice = owner?.Mods.Find(other => other.Id == mod.Id) ?? new ModChoice { Id = mod.Id };
        owner?.Mods.Remove(choice);
        if (owner != view.Group)
            view.Group.Mods.Add(choice);
        ShowMods();
        if (view.Field.Text.Length > 0)
            view.Field.Clear();
        else
            ShowOptions();
        OnFilterChanged();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, MovePicker);
    }

    // Ein offenes Popup folgt seinem Ziel erst, wenn sich sein Abstand ändert
    private void MovePicker()
    {
        Picker.HorizontalOffset++;
        Picker.HorizontalOffset--;
    }

    private void ShowFooter()
    {
        var text = SearchText.Build(_filter!, Catalog);
        var isTooLong = text.Length > SearchText.Limit;
        var isInserted = text.Length > 0 && _insertedText == text;
        AutoName.Text = _filter!.Name.Length == 0 ? _filter.NameIn(Catalog) : "";
        LengthNumber.Text = text.Length > 0 ? $"{text.Length} / {SearchText.Limit}" : "";
        LengthProblem.Text = isTooLong ? "  Zu lang" : "";
        LengthText.Foreground = Find(isTooLong ? "ErrorBrush" : "MutedBrush");
        LengthText.ToolTip = text.Length > 0 ? text : null;
        RoundButton.Visibility = VisibleIf(isTooLong && !_filter.IsRounded);
        CopyButton.Visibility = VisibleIf(text.Length > 0 && !isTooLong);
        ShowCopied(false);
        InsertButton.IsEnabled = text.Length > 0 && !isTooLong;
        InsertedMark.Visibility = VisibleIf(isInserted);
        InsertLabel.Text = isInserted ? "Eingefügt" : "Einfügen";
    }

    private async void Insert(ItemFilter filter)
    {
        var text = SearchText.Build(filter, Catalog);
        if (_isInserting || text.Length is 0 or > SearchText.Limit)
            return;
        _isInserting = true;
        ClosePicker();
        Keyboard.ClearFocus();
        _store.Save();
        try
        {
            if (await GameSearch.PasteAsync(text))
            {
                _inserted = filter;
                _insertedText = text;
            }
            else
            {
                ShowNote("Einfügen ging nicht, bitte nochmal", canUndo: false);
            }
        }
        finally
        {
            _isInserting = false;
        }
        if (_filter is null)
            ShowList();
        else
            ShowFooter();
    }

    private void ShowNote(string text, bool canUndo)
    {
        NoteText.Text = text;
        UndoButton.Visibility = VisibleIf(canUndo);
        Note.Visibility = Visibility.Visible;
        _noteEnd.Stop();
        _noteEnd.Start();
    }

    private void HideNote()
    {
        _noteEnd.Stop();
        _deleted = null;
        Note.Visibility = Visibility.Collapsed;
    }

    private void ShowCopied(bool isCopied)
    {
        _copiedEnd.Stop();
        CopyMark.Data = (Geometry)FindResource(isCopied ? "CheckShape" : "CopyShape");
        if (isCopied)
            _copiedEnd.Start();
    }

    private async void LoadPictures()
    {
        if (_isLoading)
            return;
        var urls = Enum.GetValues<FilterKind>()
            .SelectMany(kind => Catalog.Pictures.GetValueOrDefault(kind.ToString())?.Keys.Select(key => Catalog.FindPicture(kind, key)) ?? [])
            .OfType<string>()
            .Where(url => _icons.Get(url) is null)
            .ToList();
        if (urls.Count == 0)
            return;
        _isLoading = true;
        try
        {
            if (!await Task.Run(() => IconStore.DownloadMissingAsync(urls, CancellationToken.None)))
                return;
            foreach (var (image, url) in _pictures)
                image.Source = _icons.Get(url);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.IO.IOException or UnauthorizedAccessException)
        {
            // Bis zum nächsten Öffnen fehlen die Bilder
        }
        finally
        {
            _isLoading = false;
        }
    }

    private Image CreatePicture(FilterKind kind, string key, double size)
    {
        var url = Catalog.FindPicture(kind, key);
        var image = new Image { Width = size, Height = size, Source = _icons.Get(url) };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        if (url is not null)
            _pictures.Add((image, url));
        return image;
    }

    private Button CreateIconButton(string shape, string name, string brush = "TextBrush")
    {
        var button = new Button { Style = FindStyle("IconButton"), Content = CreateShape(shape, brush) };
        AutomationProperties.SetName(button, name);
        return button;
    }

    private Path CreateShape(string shape, string brush) =>
        new() { Style = FindStyle("Shape"), Data = (Geometry)FindResource(shape), Stroke = Find(brush) };

    private Brush Find(string key) => (Brush)FindResource(key);

    private Style FindStyle(string key) => (Style)FindResource(key);

    private static Visibility VisibleIf(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        ReturnToGame();
        _filter!.RemoveEmptyGroups();
        if (_filter.IsUntouched)
            _store.Filters.Remove(_filter);
        _store.Save();
        ShowList();
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        ReturnToGame();
        var filter = _filter!;
        var index = _store.Filters.IndexOf(filter);
        _store.Filters.RemoveAt(index);
        _store.Save();
        ShowList();
        ShowNote("Gelöscht", canUndo: true);
        _deleted = (index, filter);
    }

    private void OnUndoClick(object sender, RoutedEventArgs e)
    {
        if (_deleted is not { } deleted)
            return;
        _store.Filters.Insert(Math.Min(deleted.Index, _store.Filters.Count), deleted.Filter);
        _store.Save();
        HideNote();
        if (_filter is null)
            ShowList();
    }

    private void OnInsertClick(object sender, RoutedEventArgs e) => Insert(_filter!);

    private void OnRoundClick(object sender, RoutedEventArgs e)
    {
        _filter!.IsRounded = true;
        OnFilterChanged(keepRounding: true);
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(SearchText.Build(_filter!, Catalog));
            ShowCopied(true);
        }
        catch (ExternalException)
        {
            ShowNote("Zwischenablage ist gerade belegt, bitte nochmal", canUndo: false);
        }
    }

    private void OnNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_filter is null || _filter.Name == NameField.Text)
            return;
        _filter.Name = NameField.Text.Trim();
        AutoName.Text = NameField.Text.Length == 0 ? _filter.NameIn(Catalog) : "";
    }

    private void OnFieldMouseDown(object sender, MouseButtonEventArgs e) => TypeInto((TextBox)sender);

    // Sonst verschiebt der Klick das Fenster
    private void OnPickerMouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    public override void OnWindowClick()
    {
        if (_picking is { } view && !view.FieldArea.IsMouseOver && !PickerArea.IsMouseOver)
            ClosePicker();
    }

    public override bool HandleKey(Key key)
    {
        if (key != Key.Enter)
            return false;
        if (_picking is { } view)
        {
            var search = view.Field.Text;
            if (search.Trim().Length > 0 && FindMods(search).FirstOrDefault() is { } hit)
                Toggle(view, hit);
        }
        else
        {
            ReturnToGame();
        }
        return true;
    }

    public override void EndInput()
    {
        ClosePicker();
        _store.Save();
    }
}
