using System.Runtime.Versioning;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Nilce.Windows.Modules;

/// <summary>Reads text from an image with the OCR engine built into Windows. Fully offline; the image never leaves the computer.</summary>
[SupportedOSPlatform("windows10.0.17763.0")]
public static class OcrService
{
    public static bool IsAvailable => OcrEngine.TryCreateFromUserProfileLanguages() is not null || OcrEngine.TryCreateFromLanguage(new Language("en-US")) is not null;

    public static async Task<string?> ReadTextAsync(string imagePath)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(new Language("en-US"));
        if (engine is null) return null;
        var file = await StorageFile.GetFileFromPathAsync(imagePath);
        using IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.Read);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using SoftwareBitmap bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        if (bmp.PixelWidth > OcrEngine.MaxImageDimension || bmp.PixelHeight > OcrEngine.MaxImageDimension) return null;
        var result = await engine.RecognizeAsync(bmp);
        return result.Text;
    }
}
