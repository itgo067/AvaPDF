namespace AvaPDF.Application.Common;

public enum PdfImageSkipReason
{
    None,

    /// <summary>Not a DCT/Flate image: CCITT, JBIG2 and JPEG2000 cannot be decoded here, and 1-bit scans compress well already.</summary>
    UnsupportedFilter,

    /// <summary>Image masks and images with transparency masks cannot be re-encoded without changing appearance.</summary>
    MaskOrTransparency,

    /// <summary>A /Decode array or decode parameters invert or remap samples; re-encoding would change colours.</summary>
    DecodeParameters,

    /// <summary>CMYK, indexed or ICC based colour spaces need a colour conversion we do not promise to get right.</summary>
    UnsupportedColorSpace,

    /// <summary>Too few pixels for the saving to matter.</summary>
    TooSmall,

    /// <summary>Already at or below the requested resolution.</summary>
    AlreadyLowResolution
}

/// <param name="DisplayWidthPoints">Width the image occupies on the page, in PDF points.</param>
public sealed record PdfImageCandidate(
    string Name,
    string? Filter,
    string? ColorSpace,
    int PixelWidth,
    int PixelHeight,
    double DisplayWidthPoints,
    double DisplayHeightPoints,
    bool IsImageMask = false,
    bool HasTransparencyMask = false,
    bool HasUnresolvedTransparencyMask = false,
    bool HasExplicitDecode = false,
    bool HasDecodeParameters = false);

/// <param name="TargetWidth">Pixel width after resampling; 0 when the image must be left alone.</param>
/// <param name="EffectiveDpi">Resolution the image currently renders at on the page.</param>
public sealed record PdfImageCompressionPlan(
    int TargetWidth,
    int TargetHeight,
    double EffectiveDpi,
    PdfImageSkipReason SkipReason)
{
    public bool ShouldCompress => SkipReason == PdfImageSkipReason.None && TargetWidth > 0 && TargetHeight > 0;
}

/// <summary>
/// Decides which embedded images are worth re-encoding and to what pixel size.
/// Deliberately conservative: anything whose appearance could change is skipped and reported,
/// because a silently broken scan is worse than a file that stayed large.
/// </summary>
public static class PdfImageCompressionPolicy
{
    /// <summary>Images smaller than this are not worth the risk or the time.</summary>
    public const int MinimumPixels = 65_536;

    /// <summary>Resampled images never go below this edge length.</summary>
    public const int MinimumEdge = 32;

    private static readonly string[] SupportedFilters = ["DCTDecode", "DCT", "FlateDecode", "Fl"];

    private static readonly string[] SupportedColorSpaces =
    [
        "DeviceRGB", "RGB", "DeviceGray", "GRAY", "CalRGB", "CalGray"
    ];

    public static PdfImageCompressionPlan Evaluate(PdfImageCandidate image, int targetDpi)
    {
        ArgumentNullException.ThrowIfNull(image);

        var dpi = EffectiveDpi(image);
        if (image.IsImageMask || image.HasTransparencyMask || image.HasUnresolvedTransparencyMask)
        {
            return Skip(image, dpi, PdfImageSkipReason.MaskOrTransparency);
        }

        if (image.HasExplicitDecode || image.HasDecodeParameters)
        {
            return Skip(image, dpi, PdfImageSkipReason.DecodeParameters);
        }

        if (!IsSupportedFilter(image.Filter))
        {
            return Skip(image, dpi, PdfImageSkipReason.UnsupportedFilter);
        }

        if (!IsSupportedColorSpace(image.ColorSpace))
        {
            return Skip(image, dpi, PdfImageSkipReason.UnsupportedColorSpace);
        }

        if ((long)image.PixelWidth * image.PixelHeight < MinimumPixels)
        {
            return Skip(image, dpi, PdfImageSkipReason.TooSmall);
        }

        if (dpi <= targetDpi || dpi <= 0)
        {
            return Skip(image, dpi, PdfImageSkipReason.AlreadyLowResolution);
        }

        // 按目标 DPI 等比缩小，绝不放大。
        var scale = targetDpi / dpi;
        var width = Math.Max(MinimumEdge, (int)Math.Round(image.PixelWidth * scale));
        var height = Math.Max(MinimumEdge, (int)Math.Round(image.PixelHeight * scale));
        if (width >= image.PixelWidth || height >= image.PixelHeight)
        {
            return Skip(image, dpi, PdfImageSkipReason.AlreadyLowResolution);
        }

        return new PdfImageCompressionPlan(width, height, dpi, PdfImageSkipReason.None);
    }

    /// <summary>Resolution the image currently renders at, from its pixel size and its size on the page.</summary>
    public static double EffectiveDpi(PdfImageCandidate image)
    {
        if (image.PixelWidth <= 0 || image.DisplayWidthPoints <= 0)
        {
            return 0;
        }

        return image.PixelWidth / (image.DisplayWidthPoints / 72.0);
    }

    public static bool IsSupportedFilter(string? filter) =>
        !string.IsNullOrWhiteSpace(filter)
        && SupportedFilters.Contains(Normalize(filter), StringComparer.OrdinalIgnoreCase);

    public static bool IsSupportedColorSpace(string? colorSpace)
    {
        if (string.IsNullOrWhiteSpace(colorSpace))
        {
            // 没有写色彩空间的图片按 DeviceGray 处理，是安全的。
            return true;
        }

        return SupportedColorSpaces.Contains(Normalize(colorSpace), StringComparer.OrdinalIgnoreCase);
    }

    private static PdfImageCompressionPlan Skip(PdfImageCandidate image, double dpi, PdfImageSkipReason reason) =>
        new(0, 0, dpi, reason);

    private static string Normalize(string value) => value.Trim().TrimStart('/');
}
