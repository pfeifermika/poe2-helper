using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using static Poe2Helper.Ui;

namespace Poe2Helper.Tree;

// Seite „Baum“ im Overlay: zeigt Stelle für Stelle, wo der geskillte Baum vom Build abweicht.
internal sealed partial class TreePage : OverlayPage
{
    private const double TipGap = 16;
    private const double OverviewMargin = 12;

    private readonly Lazy<SkillTree> _tree;
    private readonly TreeState _state;
    private readonly AppSettings _settings;
    private TreeCompare? _compare;
    private IReadOnlyList<int> _place = [];
    private int _step;
    private bool _isChoosingStart;
    private int? _hovered;
    private Action? _fixWarning;

    public TreePage(Lazy<SkillTree> tree, TreeState state, AppSettings settings)
    {
        InitializeComponent();
        // Die Auswahl steht in der zweiten Zeile des Overlays
        Layout.Children.Remove(BuildRow);
        _tree = tree;
        _state = state;
        _settings = settings;
        Map.KeepFree = new Size(Overview.Width + OverviewMargin, Overview.Height + OverviewMargin);
        Map.Hovered += ShowTip;
        OverviewMap.Chosen += point => GoTo(_compare!.Places.TakeWhile(place => !place.Contains(point)).Count());
        Menu.PlacementTarget = BuildButton;
        _state.Changed += () =>
        {
            if (IsVisible)
                Refresh(keepPlace: true);
        };
        // Nach Alt+Tab kann sich das Log geändert haben, während die Seite nicht zu sehen war
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _compare is not null && !_isChoosingStart)
                Refresh(keepPlace: true);
        };
        StartArea.Visibility = CompareArea.Visibility = Visibility.Collapsed;
    }

    protected override void OnOpened()
    {
        _isChoosingStart = false;
        Refresh(keepPlace: true);
    }

    private void Refresh(bool keepPlace)
    {
        if (!_state.IsKnown || _isChoosingStart)
        {
            ShowStart();
            return;
        }
        StartArea.Visibility = Visibility.Collapsed;
        CompareArea.Visibility = Visibility.Visible;

        var name = _settings.TreeBuild;
        var build = name is null ? null : BuildFile.Load(name, _tree.Value);
        BuildName.Text = name ?? "Build wählen";
        SetSubHeader(BuildRow);
        ShowWarning(build);

        var current = _state.GetPoints();
        _compare = new TreeCompare(_tree.Value, current, build?.Points ?? current);
        AnointName.Text = build?.Anoint ?? "";
        AnointRow.Visibility = VisibleWhen(build?.Anoint is not null);
        ShowPlace(keepPlace ? FindSamePlace(_compare) : 0, keepPlace);
        DoneArea.Visibility = VisibleWhen(build is not null && _compare.Places.Count == 0);
    }

    // Beim Umskillen schrumpft eine Stelle. Ist sie fertig, kommt die nächste.
    private int FindSamePlace(TreeCompare compare)
    {
        for (var i = 0; i < compare.Places.Count; i++)
        {
            if (compare.Places[i].Any(_place.Contains))
                return i;
        }
        return Math.Clamp(_step, 0, Math.Max(0, compare.Places.Count - 1));
    }

    private void ShowPlace(int step, bool keepView)
    {
        var compare = _compare!;
        var place = compare.Places.Count > 0 ? compare.Places[step] : [];
        var isSame = keepView && place.Any(_place.Contains);
        _step = step;
        _place = place;
        Map.Show(compare, place, isSame);
        OverviewMap.Show(compare, place, keepView: false);
        Overview.Visibility = VisibleWhen(place.Count > 0 && !_tree.Value.Points[place[0]].IsAscendancy);
        HideTip();

        StepArea.Visibility = VisibleWhen(place.Count > 0);
        StepNumber.Text = $"{step + 1} / {compare.Places.Count}";
        ShowCount(MissingPart, MissingNumber, place.Count(point => compare[point] == PointState.Missing));
        ShowCount(ExtraPart, ExtraNumber, place.Count(point => compare[point] == PointState.Extra));
    }

    private static void ShowCount(FrameworkElement part, TextBlock number, int count)
    {
        part.Visibility = VisibleWhen(count > 0);
        number.Text = count.ToString();
    }

    private void GoTo(int step)
    {
        if (_compare is { Places.Count: > 0 } compare)
            ShowPlace((step + compare.Places.Count) % compare.Places.Count, keepView: false);
    }

    private void ShowWarning(BuildFile? build)
    {
        var text = "";
        _fixWarning = null;
        if (build is null)
        {
            text = "Das Buildfile lässt sich nicht lesen.";
            WarningButton.Content = "Build wählen";
            _fixWarning = OpenMenu;
        }
        else if (_state.IsUnsure)
        {
            text = "Dein geskillter Stand ist nicht mehr sicher.";
            WarningButton.Content = "Neu festlegen";
            _fixWarning = ChooseStart;
        }
        else if (build.UnknownCount > 0)
        {
            text = $"Punkte im Buildfile, die die App nicht kennt: {build.UnknownCount}";
        }
        WarningText.Text = text;
        WarningButton.Visibility = VisibleWhen(_fixWarning is not null);
        Warning.Visibility = VisibleWhen(text.Length > 0);
    }

    private void ShowStart()
    {
        var names = BuildFile.FindNames();
        SetSubHeader(null);
        CompareArea.Visibility = Visibility.Collapsed;
        StartArea.Visibility = Visibility.Visible;
        StartTitle.Text = names.Count > 0 ? "Was ist gerade geskillt?" : "Noch keine Buildfiles";
        StartText.Text = names.Count > 0
            ? "Dein Baum im Spiel muss dem Build genau entsprechen."
            : "Sie gehören in den Ordner BuildPlanner des Spiels.";
        FolderButton.Visibility = VisibleWhen(names.Count == 0);
        CancelButton.Visibility = VisibleWhen(_state.IsKnown);
        StartBuilds.Children.Clear();
        foreach (var name in names)
        {
            var button = CreateBuildButton(name, () => Begin(name));
            button.Height = 50;
            button.Margin = new Thickness(0, 0, 0, 6);
            button.Background = Find("SurfaceBrush");
            StartBuilds.Children.Add(button);
        }
    }

    private Button CreateBuildButton(string name, Action choose)
    {
        var button = new Button
        {
            Style = (Style)FindResource("RowButton"),
            Content = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        button.Click += (_, _) => choose();
        return button;
    }

    private void Begin(string name)
    {
        if (BuildFile.Load(name, _tree.Value) is not { } build)
        {
            StartText.Text = $"„{name}“ lässt sich nicht lesen.";
            return;
        }
        _isChoosingStart = false;
        if (_settings.TreeBuild is null)
            _settings.Change(() => _settings.TreeBuild = name);
        _place = [];
        // Löst Changed aus, das zeigt die Seite neu
        _state.Begin(build.Points);
    }

    private void OpenMenu()
    {
        MenuBuilds.Children.Clear();
        foreach (var name in BuildFile.FindNames())
        {
            var button = CreateBuildButton(name, () => Choose(name));
            button.Height = 40;
            button.Padding = new Thickness(name == _settings.TreeBuild ? 10 : 38, 0, 10, 0);
            if (name == _settings.TreeBuild)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new System.Windows.Shapes.Path
                {
                    Style = (Style)FindResource("Shape"), Data = (System.Windows.Media.Geometry)FindResource("CheckShape"), Margin = new Thickness(0, 0, 15, 0),
                });
                row.Children.Add(new TextBlock { Text = name });
                button.Content = row;
            }
            MenuBuilds.Children.Add(button);
        }
        Menu.IsOpen = true;
    }

    private void Choose(string name)
    {
        Menu.IsOpen = false;
        _settings.Change(() => _settings.TreeBuild = name);
        Refresh(keepPlace: false);
    }

    private void ChooseStart()
    {
        Menu.IsOpen = false;
        _isChoosingStart = true;
        ShowStart();
    }

    private void ShowTip(int? point, Point position)
    {
        if (point is not { } index)
        {
            HideTip();
            return;
        }
        if (_hovered != index)
        {
            var hovered = _tree.Value.Points[index];
            TipName.Text = hovered.Name;
            TipStats.Text = string.Join('\n', hovered.Stats);
            TipStats.Visibility = VisibleWhen(hovered.Stats.Length > 0);
            _hovered = index;
        }
        Tip.Visibility = Visibility.Visible;
        Tip.Margin = new Thickness(0);
        Tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = Tip.DesiredSize;
        var x = Math.Max(0, Math.Min(position.X + TipGap, Map.ActualWidth - size.Width));
        var y = position.Y + TipGap + size.Height > Map.ActualHeight ? Math.Max(0, position.Y - TipGap - size.Height) : position.Y + TipGap;
        Tip.Margin = new Thickness(x, y, 0, 0);
    }

    private void HideTip()
    {
        _hovered = null;
        Tip.Visibility = Visibility.Collapsed;
    }

    private void OnBuildClick(object sender, RoutedEventArgs e)
    {
        if (Menu.IsOpen)
            Menu.IsOpen = false;
        else
            OpenMenu();
    }

    private void OnWarningClick(object sender, RoutedEventArgs e) => _fixWarning?.Invoke();

    private void OnRestartClick(object sender, RoutedEventArgs e) => ChooseStart();

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        _isChoosingStart = false;
        Refresh(keepPlace: true);
    }

    private void OnFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            BuildFile.OpenFolder();
        }
        catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
        {
            StartText.Text = "Der Ordner lässt sich nicht öffnen.";
        }
    }

    private void OnPreviousClick(object sender, RoutedEventArgs e) => GoTo(_step - 1);

    private void OnNextClick(object sender, RoutedEventArgs e) => GoTo(_step + 1);

    // Sonst verschiebt der Klick das Fenster
    private void OnMenuMouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    public override void OnWindowClick()
    {
        if (Menu.IsOpen && !BuildButton.IsMouseOver && !MenuArea.IsMouseOver)
            Menu.IsOpen = false;
    }

    public override void EndInput() => Menu.IsOpen = false;
}
