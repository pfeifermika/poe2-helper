using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Poe2Helper.Filters;

// Zahl mit Minus und Plus, in die man auch tippen kann. Bis lowest gilt sie als nicht gesetzt.
internal sealed partial class NumberStepper : UserControl
{
    private const int WideStep = 5;
    private const int WideRange = 20;

    private readonly int _lowest;
    private readonly int _highest;
    private readonly int _step;
    private readonly int? _start;
    private readonly string _unit;
    private int? _value;
    private bool _isShowing;

    public event Action<int?>? Changed;

    public Brush Fill
    {
        set => Area.Background = value;
    }

    // start: der erste Wert beim Klick auf Plus
    public NumberStepper(string name, int? value, int lowest, int highest, int step = 1, int? start = null, string unit = "", string empty = "–")
    {
        InitializeComponent();
        _lowest = lowest;
        _highest = highest;
        _step = step;
        _start = start;
        _unit = unit;
        _value = value;
        Placeholder.Text = empty;
        AutomationProperties.SetName(Number, name);
        AutomationProperties.SetName(Down, $"{name} senken");
        AutomationProperties.SetName(Up, $"{name} erhöhen");
        ShowValue();
    }

    public static NumberStepper For(FilterMod mod, int? value) => new(mod.Name, value, mod.Min!.Value, mod.Max!.Value,
        mod.Max >= WideRange ? WideStep : 1, unit: mod.IsPercent ? "%" : "", empty: $"{mod.Min}–{mod.Max}");

    private void Step(int direction)
    {
        int next;
        if (_value is not { } value)
            next = direction > 0 ? _start ?? (_lowest / _step + 1) * _step : _lowest;
        else if (direction > 0)
            next = (value / _step + 1) * _step;
        else
            next = (value + _step - 1) / _step * _step - _step;
        SetValue(next);
        ShowValue();
    }

    private void SetValue(int value)
    {
        int? next = value <= _lowest ? null : Math.Min(value, _highest);
        if (next == _value)
            return;
        _value = next;
        Changed?.Invoke(next);
    }

    private void ShowValue()
    {
        _isShowing = true;
        Number.Text = _value?.ToString() ?? "";
        Number.CaretIndex = Number.Text.Length;
        _isShowing = false;
        ShowState();
    }

    private void ShowState()
    {
        Unit.Text = Number.Text.Length > 0 ? _unit : "";
        Placeholder.Visibility = Number.Text.Length == 0 && !Number.IsKeyboardFocused ? Visibility.Visible : Visibility.Hidden;
        Down.IsEnabled = _value is not null;
        Up.IsEnabled = _value is not { } value || value < _highest;
        Area.BorderBrush = Number.IsKeyboardFocused ? (Brush)FindResource("AccentBrush") : Brushes.Transparent;
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isShowing)
            return;
        var digits = string.Concat(Number.Text.Where(char.IsAsciiDigit));
        if (digits != Number.Text)
        {
            var caret = Number.CaretIndex;
            Number.Text = digits;
            Number.CaretIndex = Math.Min(caret, digits.Length);
            return;
        }
        SetValue(digits.Length > 0 ? int.Parse(digits) : _lowest);
        ShowState();
    }

    // Beim Verlassen steht wieder da, was wirklich gilt
    private void OnFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Number.IsKeyboardFocused)
            ShowState();
        else
            ShowValue();
    }

    private void OnNumberMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Number.IsKeyboardFocused)
            return;
        e.Handled = true;
        Window.GetWindow(this)?.Activate();
        Number.Focus();
        Number.SelectAll();
    }

    private void OnDownClick(object sender, RoutedEventArgs e) => Step(-1);

    private void OnUpClick(object sender, RoutedEventArgs e) => Step(1);

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key is not (Key.Up or Key.Down))
            return;
        e.Handled = true;
        Step(e.Key == Key.Up ? 1 : -1);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        e.Handled = true;
        Step(e.Delta > 0 ? 1 : -1);
    }
}
