using System.Drawing;

namespace Poe2Helper.WellOfSouls;

// Wo im Well-of-Souls-Fenster was liegt. Es steht mittig im Platz links neben dem Inventar.
internal sealed class WellLayout(Rectangle game)
{
    // Gemessen bei 2560×1440, waagerecht ab der Mitte des Fensters
    private const float ReferenceHeight = 1440;
    private const int InventoryWidth = 884;
    private const int OptionCount = 3;
    private const int OptionStep = 108;
    private static readonly Rectangle ItemSlot = new(-70, 346, 140, 282);
    private static readonly Rectangle FirstOption = new(-344, 652, 688, 106);

    private readonly float _scale = game.Height / ReferenceHeight;

    // Größe einer Option bei 1440 Pixeln Höhe
    public static Size OptionSize => FirstOption.Size;

    public Rectangle Item => Place(ItemSlot);

    public IReadOnlyList<Rectangle> Options => Enumerable.Range(0, OptionCount)
        .Select(i => Place(FirstOption with { Y = FirstOption.Y + i * OptionStep }))
        .ToList();

    private Rectangle Place(Rectangle part)
    {
        var center = game.X + (game.Width - InventoryWidth * _scale) / 2;
        return Rectangle.Round(new RectangleF(
            center + part.X * _scale, game.Y + part.Y * _scale, part.Width * _scale, part.Height * _scale));
    }
}
