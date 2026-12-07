using AvaPDF.Application.Abstractions;
using AvaPDF.Domain;

namespace AvaPDF.Application.Operations;

public abstract record PdfOperationRequest(PdfOperationKind Kind, IPdfOutputTarget Output);

public abstract record SinglePdfRequest(
    PdfOperationKind Kind,
    IPdfSource Source,
    IPdfOutputTarget Output) : PdfOperationRequest(Kind, Output);

public sealed record MergePdfRequest(
    IReadOnlyList<IPdfSource> Sources,
    IPdfOutputTarget Output) : PdfOperationRequest(PdfOperationKind.Merge, Output);

public enum PdfSplitMode
{
    EveryPage,
    PageCount,
    CustomRanges,

    /// <summary>One part per bookmark of <see cref="SplitPdfRequest.BookmarkLevel"/>.</summary>
    Bookmarks
}

public sealed record SplitPdfRequest(
    IPdfSource Source,
    PdfSplitMode Mode,
    int PagesPerPart,
    string? PageRanges,
    IPdfOutputTarget Output,
    int BookmarkLevel = 1) : SinglePdfRequest(PdfOperationKind.Split, Source, Output);

public sealed record ExtractPdfRequest(
    IPdfSource Source,
    string PageRanges,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Extract, Source, Output);

public sealed record DeletePdfRequest(
    IPdfSource Source,
    string PageRanges,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Delete, Source, Output);

public sealed record RotatePdfRequest(
    IPdfSource Source,
    string? PageRanges,
    int Angle,
    PdfRotationMode Mode,
    IPdfOutputTarget Output,
    IReadOnlyList<PdfPageRotation>? PageRotations = null) : SinglePdfRequest(PdfOperationKind.Rotate, Source, Output);

/// <param name="ClockwiseDegrees">Clockwise turn to apply to one page; 90, 180 or 270.</param>
public sealed record PdfPageRotation(int PageNumber, int ClockwiseDegrees);

public enum PdfRotationMode
{
    /// <summary>Apply <see cref="RotatePdfRequest.Angle"/> to every selected page.</summary>
    Fixed,

    /// <summary>Detect the text direction of each page and fix only the pages that are not upright.</summary>
    Auto,

    /// <summary>Apply the explicit per-page turns listed in <see cref="RotatePdfRequest.PageRotations"/>.</summary>
    Selected
}

public sealed record ReorderPdfRequest(
    IPdfSource Source,
    string PageOrder,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Reorder, Source, Output);

public enum PdfOptimizationLevel
{
    Balanced,
    Maximum,
    Web,
    Archival
}

public sealed record OptimizePdfRequest(
    IPdfSource Source,
    PdfOptimizationLevel Level,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Optimize, Source, Output);

/// <summary>How a lossy compression run should shrink images.</summary>
public enum PdfCompressionMode
{
    /// <summary>Re-render every page at the target DPI and rebuild an image-only PDF. Smallest result, loses the text layer.</summary>
    RebuildPages,

    /// <summary>Re-encode embedded images in place. Keeps text and vectors, but some images are refused.</summary>
    ReplaceImages
}

public sealed record CompressPdfRequest(
    IPdfSource Source,
    PdfCompressionMode Mode,
    int TargetDpi,
    int JpegQuality,
    bool PreferGrayscale,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Compress, Source, Output);

public sealed record ImagesToPdfRequest(
    IReadOnlyList<IPdfSource> Sources,
    IPdfOutputTarget Output) : PdfOperationRequest(PdfOperationKind.ImagesToPdf, Output);

/// <param name="Checkpoints">Optional page-level cache; when supplied, pages recognised by an earlier run are not redone.</param>
public sealed record ExtractTextPdfRequest(
    IPdfSource Source,
    string? PageRanges,
    IPdfOutputTarget Output,
    IPdfOcrCheckpointStore? Checkpoints = null) : SinglePdfRequest(PdfOperationKind.ExtractText, Source, Output);

/// <summary>Image formats offered when exporting pages; kept small on purpose.</summary>
public enum PdfImageExportFormat
{
    Png,
    Jpeg
}

public sealed record PdfToImageRequest(
    IPdfSource Source,
    string? PageRanges,
    int Dpi,
    PdfImageExportFormat Format,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.PdfToImage, Source, Output);

public sealed record ExtractImagesRequest(
    IPdfSource Source,
    string? PageRanges,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.ExtractImages, Source, Output);

public enum PdfCropMode
{
    /// <summary>Trim the given inset from each edge of the visible area.</summary>
    Insets,

    /// <summary>Restore the visible area to the full page.</summary>
    Reset
}

public enum PdfCropUnit
{
    Millimeters,
    Points
}

public sealed record CropPdfRequest(
    IPdfSource Source,
    string? PageRanges,
    PdfCropMode Mode,
    double Left,
    double Bottom,
    double Right,
    double Top,
    PdfCropUnit Unit,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Crop, Source, Output);

public enum PdfRedactionMode
{
    /// <summary>Plain text search.</summary>
    Literal,

    /// <summary>Regular expression search.</summary>
    Regex
}

/// <param name="Patterns">One pattern per line; semicolons and commas also separate entries.</param>
public sealed record RedactPdfRequest(
    IPdfSource Source,
    string? PageRanges,
    string Patterns,
    PdfRedactionMode Match,
    bool MatchCase,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Redact, Source, Output);

/// <summary>Converts one source document. ResourceBaseDirectory is an optional host-approved resource root.</summary>
public sealed record DocumentToPdfRequest(
    PdfOperationKind Kind,
    IPdfSource Source,
    string? ResourceBaseDirectory,
    IPdfOutputTarget Output) : SinglePdfRequest(Kind, Source, Output);

public enum PdfWatermarkKind
{
    Text,
    Image
}

/// <summary>Arrangement of a text watermark; engine independent so web hosts can reuse it.</summary>
public enum PdfWatermarkLayout
{
    /// <summary>Single line centred on the page and rotated by the requested angle.</summary>
    Diagonal,

    /// <summary>Single horizontal line centred on the page.</summary>
    Center,

    /// <summary>Repeated across the whole page.</summary>
    Tile
}

/// <summary>Preset watermark ink colours; opacity is applied separately.</summary>
public enum PdfWatermarkColor
{
    Gray,
    Red,
    Blue,
    Green,
    Black
}

public sealed record WatermarkPdfRequest(
    IPdfSource Source,
    PdfWatermarkKind WatermarkKind,
    string? Text,
    IPdfSource? ImageSource,
    string? PageRanges,
    double Opacity,
    double RotationDegrees,
    double FontSize,
    double? Width,
    double? Height,
    PdfWatermarkLayout Layout,
    PdfWatermarkColor Color,
    bool BehindContent,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Watermark, Source, Output);

public sealed record EncryptPdfRequest(
    IPdfSource Source,
    string UserPassword,
    string? OwnerPassword,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Encrypt, Source, Output);

public sealed record DecryptPdfRequest(
    IPdfSource Source,
    string OwnerPassword,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.Decrypt, Source, Output);

public sealed record UpdateMetadataPdfRequest(
    IPdfSource Source,
    string? Title,
    string? Author,
    string? Subject,
    string? Keywords,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.UpdateMetadata, Source, Output);
