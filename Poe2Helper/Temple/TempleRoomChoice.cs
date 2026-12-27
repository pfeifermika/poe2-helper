using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Poe2Helper.Temple;

// Auswahl für ein Feld, das die App nicht lesen konnte.
internal sealed class TempleRoomChoice : SideWindow
{
    private const int Columns = 3;
    private const double RoomWidth = 190;
    private const double RoomHeight = 36;
    private const double Edge = 6;

    private readonly UniformGrid _rooms = new() { Columns = Columns, Margin = new Thickness(Edge) };
    private System.Drawing.Point _tile;
    private int _index;

    // Feld und Raum, null ist leer
    public event Action<int, string?>? Chosen;

    protected override WindowOffset? SavedPosition
    {
        get => null;
        set { }
    }

    public TempleRoomChoice()
    {
        Title = "Raum wählen";
        Width = Columns * RoomWidth + 2 * Edge + 2;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        Focusable = false;
        UseLayoutRounding = true;
        FontFamily = (FontFamily)FindResource("TextFont");
        FontSize = 16;
        Foreground = (Brush)FindResource("TextBrush");
        Background = (Brush)FindResource("BackgroundBrush");
        Content = new Border { BorderBrush = (Brush)FindResource("LineBrush"), BorderThickness = new Thickness(1), Child = _rooms };
    }

    // tile: Mitte des Felds auf dem Bildschirm
    public void Ask(int index, System.Drawing.Point tile, IReadOnlyList<TempleRoom> rooms, System.Drawing.Rectangle game)
    {
        Hide();
        _index = index;
        _tile = tile;
        _rooms.Children.Clear();
        foreach (var room in rooms)
            Add(room.Name, room.Id);
        Add("Leer", null);
        ShowOver(game);
    }

    private void Add(string name, string? id)
    {
        var button = new Button
        {
            Content = name, Width = RoomWidth, Height = RoomHeight, Style = (Style)FindResource("IconButton"),
            Foreground = Foreground,
        };
        button.Click += (_, _) =>
        {
            Hide();
            Chosen?.Invoke(_index, id);
        };
        _rooms.Children.Add(button);
    }

    // Neben dem Feld, damit es sichtbar bleibt
    protected override WindowOffset GetDefaultPosition(System.Drawing.Rectangle game, double scale) =>
        new(_tile.X - game.X + (int)(game.Height * 0.06), _tile.Y - game.Y - (int)(game.Height * 0.1));
}
