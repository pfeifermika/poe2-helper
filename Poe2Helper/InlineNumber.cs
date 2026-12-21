using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Poe2Helper;

// Eine Zahl in der Zahlenschrift, die neben normalem Text der Größe textSize auf derselben Grundlinie sitzt.
// Die Zeile hat Höhe und Schrift des Textes, sonst rundet das Fenster beide verschieden.
internal sealed class InlineNumber : TextBlock
{
    private const double TextLineHeight = 1.33;
    private const string NoWidth = "\u200B";

    private readonly Run _number;

    public string Number
    {
        set => _number.Text = value;
    }

    public InlineNumber(string number, double size, double textSize)
    {
        _number = new Run(number) { FontFamily = (FontFamily)Application.Current.FindResource("NumberFont"), FontSize = size };
        Inlines.Add(_number);
        Inlines.Add(new Run(NoWidth));
        FontSize = textSize;
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        LineHeight = textSize * TextLineHeight;
        VerticalAlignment = VerticalAlignment.Center;
    }
}
