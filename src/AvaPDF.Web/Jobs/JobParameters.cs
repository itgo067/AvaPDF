using AvaPDF.Application.Operations;
using AvaPDF.Domain;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// Every optional input a tool may need, with the same defaults the desktop UI starts from. The UI
/// binds straight to these properties, the API deserialises into them, and
/// <see cref="JobRequestFactory"/> reads only what a given tool cares about.
/// </summary>
public sealed class JobParameters
{
    // 页面范围 / 顺序 / 拆分 / 旋转
    public string PageRanges { get; set; } = string.Empty;

    public string PageOrder { get; set; } = string.Empty;

    public string SplitMode { get; set; } = nameof(PdfSplitMode.EveryPage);

    public string BookmarkMode { get; set; } = nameof(PdfBookmarkEditMode.RebuildFromHeadings);

    public int PagesPerPart { get; set; } = 2;

    public int BookmarkLevel { get; set; } = 1;

    public int RotationAngle { get; set; } = 90;

    // 优化与压缩
    public string OptimizationLevel { get; set; } = nameof(PdfOptimizationLevel.Balanced);

    public string CompressionMode { get; set; } = nameof(PdfCompressionMode.RebuildPages);

    public int TargetDpi { get; set; } = 150;

    public int JpegQuality { get; set; } = 80;

    public bool PreferGrayscale { get; set; }

    // 导出图片
    public string ImageFormat { get; set; } = nameof(PdfImageExportFormat.Png);

    public int ImageDpi { get; set; } = 150;

    // 裁剪
    public string CropMode { get; set; } = nameof(PdfCropMode.Insets);

    public string CropUnit { get; set; } = nameof(PdfCropUnit.Millimeters);

    public double CropLeft { get; set; } = 10;

    public double CropBottom { get; set; } = 10;

    public double CropRight { get; set; } = 10;

    public double CropTop { get; set; } = 10;

    // 涂黑脱敏
    public string RedactionMode { get; set; } = nameof(PdfRedactionMode.Literal);

    public string RedactionPatterns { get; set; } = string.Empty;

    public bool RedactionMatchCase { get; set; }

    // 水印
    public string WatermarkKind { get; set; } = nameof(PdfWatermarkKind.Text);

    public string WatermarkText { get; set; } = "内部资料";

    public string? WatermarkImageUploadId { get; set; }

    public double WatermarkOpacity { get; set; } = 0.25;

    public double WatermarkRotation { get; set; } = -30;

    public double WatermarkFontSize { get; set; } = 54;

    public string WatermarkLayout { get; set; } = nameof(PdfWatermarkLayout.Diagonal);

    public string WatermarkColor { get; set; } = nameof(PdfWatermarkColor.Gray);

    public bool WatermarkBehindContent { get; set; } = true;

    // 密码
    public string UserPassword { get; set; } = string.Empty;

    public string OwnerPassword { get; set; } = string.Empty;

    // 元数据
    public string Title { get; set; } = string.Empty;

    public string Author { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    public string Keywords { get; set; } = string.Empty;

    // 表单与书签
    public string FormValuesJson { get; set; } = "{}";

    public bool FormFlatten { get; set; }

    public string BookmarkEntriesJson { get; set; } = "[]";

    // 数字签名
    public string? PfxUploadId { get; set; }

    public string PfxPassword { get; set; } = string.Empty;

    public bool SignatureVisible { get; set; } = true;

    public string SignatureCorner { get; set; } = nameof(PdfSignatureCorner.BottomRight);

    public int SignaturePage { get; set; } = 1;

    public double SignatureWidthMm { get; set; } = 60;

    public double SignatureHeightMm { get; set; } = 30;

    public string SignatureText { get; set; } = string.Empty;

    public string? SealImageUploadId { get; set; }
}

/// <summary>The kinds the web host can run today; the list also drives the tool picker.</summary>
public static class WebTools
{
    public static IReadOnlyList<PdfOperationKind> Supported { get; } =
    [
        PdfOperationKind.Merge,
        PdfOperationKind.Split,
        PdfOperationKind.Extract,
        PdfOperationKind.Delete,
        PdfOperationKind.Rotate,
        PdfOperationKind.Reorder,
        PdfOperationKind.Optimize,
        PdfOperationKind.Compress,
        PdfOperationKind.ImagesToPdf,
        PdfOperationKind.ExtractText,
        PdfOperationKind.PdfToImage,
        PdfOperationKind.ExtractImages,
        PdfOperationKind.Crop,
        PdfOperationKind.Redact,
        PdfOperationKind.Watermark,
        PdfOperationKind.Encrypt,
        PdfOperationKind.Decrypt,
        PdfOperationKind.UpdateMetadata,
        PdfOperationKind.FillForm,
        PdfOperationKind.EditBookmarks,
        PdfOperationKind.VerifySignatures,
        PdfOperationKind.SignPdf,
        PdfOperationKind.WordToPdf,
        PdfOperationKind.ExcelToPdf,
        PdfOperationKind.PowerPointToPdf,
        PdfOperationKind.MarkdownToPdf,
        PdfOperationKind.HtmlToPdf,
        PdfOperationKind.RtfToPdf,
        PdfOperationKind.TxtToPdf
    ];

    /// <summary>Extensions the file picker should offer for a tool.</summary>
    public static string Accept(PdfOperationKind kind) => kind switch
    {
        PdfOperationKind.ImagesToPdf => ".jpg,.jpeg,.png,.bmp,.gif,.webp,.tif,.tiff,.svg",
        PdfOperationKind.WordToPdf => ".doc,.docx,.docm,.dotx,.dotm",
        PdfOperationKind.ExcelToPdf => ".xls,.xlsx,.xlsm,.xltx,.xltm",
        PdfOperationKind.PowerPointToPdf => ".ppt,.pptx,.pptm",
        PdfOperationKind.MarkdownToPdf => ".md,.markdown",
        PdfOperationKind.HtmlToPdf => ".html,.htm",
        PdfOperationKind.RtfToPdf => ".rtf",
        PdfOperationKind.TxtToPdf => ".txt",
        _ => ".pdf"
    };

    public static bool NeedsMultipleFiles(PdfOperationKind kind) =>
        kind is PdfOperationKind.Merge or PdfOperationKind.ImagesToPdf;

    public static bool IsConversion(PdfOperationKind kind) => kind
        is PdfOperationKind.WordToPdf or PdfOperationKind.ExcelToPdf or PdfOperationKind.PowerPointToPdf
        or PdfOperationKind.MarkdownToPdf or PdfOperationKind.HtmlToPdf or PdfOperationKind.RtfToPdf
        or PdfOperationKind.TxtToPdf;

    public static bool IsSinglePdf(PdfOperationKind kind) => !IsConversion(kind) && kind != PdfOperationKind.ImagesToPdf;

    /// <summary>Tools that only make sense with a page range / page order field.</summary>
    public static bool HasPageRanges(PdfOperationKind kind) => kind
        is PdfOperationKind.Extract or PdfOperationKind.Delete or PdfOperationKind.Rotate
        or PdfOperationKind.ExtractText or PdfOperationKind.PdfToImage or PdfOperationKind.ExtractImages
        or PdfOperationKind.Crop or PdfOperationKind.Redact or PdfOperationKind.Watermark
        or PdfOperationKind.Split;
}
