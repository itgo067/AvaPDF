using AvaPDF.Application.Abstractions;
using SkiaSharp;

namespace AvaPDF.Images.Skia;

/// <summary>
/// SkiaSharp implementation of <see cref="IPdfImageEncoder"/>.
/// Skia is already part of the desktop runtime (Avalonia draws with it), so this adds no new native
/// payload to the app; keeping it in its own project keeps the PDF layer free of image codecs.
/// </summary>
public sealed class SkiaPdfImageEncoder : IPdfImageEncoder
{
    /// <summary>JPEG cannot carry alpha; transparent pixels are flattened onto this colour.</summary>
    private static readonly SKColor FlattenBackground = SKColors.White;

    public bool TryEncode(PdfImageEncodeRequest request, out PdfEncodedImage image)
    {
        ArgumentNullException.ThrowIfNull(request);
        image = null!;

        using var decoded = SKBitmap.Decode(request.Source);
        if (decoded is null || decoded.Width <= 0 || decoded.Height <= 0)
        {
            return false;
        }

        var (width, height) = TargetSize(decoded.Width, decoded.Height, request.TargetWidth, request.TargetHeight);
        var grayscale = request.PreferGrayscale && IsGrayscale(decoded);
        var isJpeg = request.Format == PdfImageOutputFormat.Jpeg;
        var alphaType = isJpeg || decoded.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;

        var info = new SKImageInfo(width, height, grayscale ? SKColorType.Gray8 : SKColorType.Rgba8888, alphaType);
        using var canvasBitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(canvasBitmap))
        {
            canvas.Clear(isJpeg ? FlattenBackground : SKColors.Transparent);
            canvas.DrawBitmap(decoded, new SKRect(0, 0, width, height));
        }

        using var encoded = canvasBitmap.Encode(
            isJpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png,
            Math.Clamp(request.Quality, 1, 100));
        if (encoded is null)
        {
            return false;
        }

        var bytes = encoded.ToArray();
        image = new PdfEncodedImage(
            bytes,
            width,
            height,
            isJpeg ? ".jpg" : ".png",
            isJpeg ? "image/jpeg" : "image/png");
        return true;
    }

    /// <summary>Never upscales: missing or larger targets fall back to the source size.</summary>
    private static (int Width, int Height) TargetSize(int sourceWidth, int sourceHeight, int? targetWidth, int? targetHeight)
    {
        if (targetWidth is not > 0 && targetHeight is not > 0)
        {
            return (sourceWidth, sourceHeight);
        }

        var scaleX = targetWidth is > 0 ? (double)targetWidth.Value / sourceWidth : double.MaxValue;
        var scaleY = targetHeight is > 0 ? (double)targetHeight.Value / sourceHeight : double.MaxValue;
        var scale = Math.Min(1, Math.Min(scaleX, scaleY));
        return (
            Math.Max(1, (int)Math.Round(sourceWidth * scale)),
            Math.Max(1, (int)Math.Round(sourceHeight * scale)));
    }

    private static bool IsGrayscale(SKBitmap bitmap)
    {
        if (bitmap.ColorType is SKColorType.Gray8 or SKColorType.Alpha8)
        {
            return true;
        }

        // 只在像素数可控时抽样判断，避免大图逐像素扫描拖慢压缩。
        if ((long)bitmap.Width * bitmap.Height > 4_000_000)
        {
            return false;
        }

        using var pixels = bitmap.PeekPixels();
        if (pixels is null)
        {
            return false;
        }

        var step = Math.Max(1, bitmap.Width / 64);
        for (var y = 0; y < bitmap.Height; y += step)
        {
            for (var x = 0; x < bitmap.Width; x += step)
            {
                var color = pixels.GetPixelColor(x, y);
                if (Math.Abs(color.Red - color.Green) > 6 || Math.Abs(color.Green - color.Blue) > 6)
                {
                    return false;
                }
            }
        }

        return true;
    }
}
