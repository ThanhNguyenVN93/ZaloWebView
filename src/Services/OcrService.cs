using System.Drawing.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace ZaloWebView.Services;

public static class OcrService
{
    public static async Task<string> ExtractTextAsync(Bitmap bitmap)
    {
        using var ms = new MemoryStream();
        bitmap.Save(ms, ImageFormat.Png);
        ms.Position = 0;

        using var ras = ms.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(ras);
        using var softBmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);

        OcrEngine? engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine == null)
        {
            var en = new Windows.Globalization.Language("en-US");
            if (OcrEngine.IsLanguageSupported(en))
            {
                engine = OcrEngine.TryCreateFromLanguage(en);
            }
        }

        if (engine == null)
        {
            throw new InvalidOperationException("Windows OCR engine is not available on this system.");
        }

        var result = await engine.RecognizeAsync(softBmp);
        if (result.Lines == null || result.Lines.Count == 0)
        {
            return string.Empty;
        }

        return string.Join(Environment.NewLine, result.Lines.Select(l => l.Text));
    }
}
