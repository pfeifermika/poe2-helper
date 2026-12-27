using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Poe2Helper;

// Dreht sich, solange etwas läuft
internal sealed class Spinner : Grid
{
    public Spinner()
    {
        Width = 16;
        Height = 16;
        RenderTransformOrigin = new Point(0.5, 0.5);
        var turn = new RotateTransform();
        RenderTransform = turn;
        Children.Add(new Ellipse { StrokeThickness = 2, Stroke = (Brush)Application.Current.FindResource("LineBrush") });
        Children.Add(new Path
        {
            Data = Geometry.Parse("M8,1 A7,7 0 0 1 15,8"), StrokeThickness = 2,
            Stroke = (Brush)Application.Current.FindResource("AccentBrush"), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        });
        if (SystemParameters.ClientAreaAnimation)
            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.8)) { RepeatBehavior = RepeatBehavior.Forever });
    }
}
