using System.Drawing;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Poe2Helper;

internal sealed record TextWord(string Text, Rectangle Area);

// Liest Text vom Bildschirm mit der Texterkennung von Windows.
internal sealed class TextScanner
{
    // Deutsch liest die englischen Namen auch, Englisch ist nicht überall installiert
    private readonly OcrEngine? _engine =
        OcrEngine.TryCreateFromLanguage(new Language("en-US")) ?? OcrEngine.TryCreateFromUserProfileLanguages();

    public bool IsAvailable => _engine is not null;

    // Jede Zeile ist eine Liste von Wörtern, origin ist die Ecke des Bildes auf dem Bildschirm
    public async Task<IReadOnlyList<IReadOnlyList<TextWord>>> ReadAsync(Bitmap bitmap, Point origin)
    {
        var result = await RecognizeAsync(bitmap);
        return result?.Lines.Select(line => line.Words.Select(CreateWord).ToList()).ToList() ?? [];

        TextWord CreateWord(OcrWord word)
        {
            var bounds = word.BoundingRect;
            return new TextWord(word.Text, Rectangle.FromLTRB(
                origin.X + (int)bounds.Left, origin.Y + (int)bounds.Top, origin.X + (int)bounds.Right, origin.Y + (int)bounds.Bottom));
        }
    }

    public async Task<string> ReadTextAsync(Bitmap bitmap) => (await RecognizeAsync(bitmap))?.Text ?? "";

    private async Task<OcrResult?> RecognizeAsync(Bitmap bitmap)
    {
        if (_engine is null)
            return null;

        using var image = SoftwareBitmap.CreateCopyFromBuffer(
            ScreenCapture.GetPixels(bitmap).AsBuffer(), BitmapPixelFormat.Bgra8, bitmap.Width, bitmap.Height, BitmapAlphaMode.Ignore);
        return await _engine.RecognizeAsync(image);
    }
}
