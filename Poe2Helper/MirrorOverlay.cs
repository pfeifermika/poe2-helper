using System.Windows;
using System.Windows.Media;

namespace Poe2Helper;

// Fenster für den Mirror, ohne Rahmen. Klicks gehen durch.
internal abstract class MirrorOverlay : SideWindow
{
    protected override WindowOffset? SavedPosition
    {
        get => null;
        set { }
    }

    protected override bool IsClickThrough => true;

    protected MirrorOverlay()
    {
        Title = "PoE2 Helper";
        Width = 900;
        Height = 300;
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
        FontSize = 17;
        Foreground = (Brush)FindResource("TextBrush");
    }

    protected virtual void Stop()
    {
        Hide();
        Content = null;
    }

    // done läuft nur, wenn das Fenster nicht vorher schon weg war
    protected void Vanish(Action? done = null)
    {
        if (Content is not MirrorBody body)
            return;
        body.Vanish(() =>
        {
            if (Content != body)
                return;
            done?.Invoke();
            Stop();
        });
    }
}
