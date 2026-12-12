using AvaPDF.Application.Abstractions;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO;

internal static class OfficePdf
{
    public static async Task<PdfDocument> LoadAsync(IPdfSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        await using var input = await source.OpenReadAsync(cancellationToken).ConfigureAwait(false);
        return PdfDocument.Load(input, null, cancellationToken);
    }

    public static async Task SaveAsync(
        PdfDocument document,
        IPdfOutputTarget output,
        string fileName,
        CancellationToken cancellationToken)
    {
        await using var stream = await output.OpenWriteAsync(fileName, cancellationToken).ConfigureAwait(false);
        document.Save(stream, cancellationToken);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task SaveBytesAsync(
        byte[] bytes,
        IPdfOutputTarget output,
        string fileName,
        CancellationToken cancellationToken)
    {
        await using var stream = await output.OpenWriteAsync(fileName, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task SaveTextAsync(
        string text,
        IPdfOutputTarget output,
        string fileName,
        CancellationToken cancellationToken)
    {
        var bytes = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
        await SaveBytesAsync(bytes, output, fileName, cancellationToken).ConfigureAwait(false);
    }

    public static int GetPageCount(PdfDocument document, CancellationToken cancellationToken) =>
        document.Inspect(options: null, cancellationToken).PageCount;

    /// <summary>
    /// Reads selected pages while keeping a font whose text mapping is unusable from aborting the
    /// whole document. Such pages come back as failed outcomes instead of throwing, so callers can
    /// fall back to OCR, ink analysis, or skip just those pages.
    /// </summary>
    public static PdfInspectionReadResult ReadPages(
        PdfDocument document,
        IReadOnlyList<int>? pages,
        CancellationToken cancellationToken)
    {
        var selection = pages is { Count: > 0 } ? PdfPageSelection.From(pages.ToArray()) : null;
        var options = new PdfReadOptions
        {
            IncludeImages = false,
            IncludeFormWidgets = false,
            PageSelection = selection
        };

        return document.ReadForInspection(options, cancellationToken);
    }

    /// <summary>Page boxes in PDF points without decoding text; safe when a font mapping is unsupported.</summary>
    public static IReadOnlyList<PdfPageInfo> GetPageGeometry(PdfDocument document, CancellationToken cancellationToken) =>
        document.InspectGeometryForViewing(cancellationToken: cancellationToken).Pages;

    /// <summary>
    /// Finds the single full-page image behind a scanned page. The managed renderer cannot draw a
    /// page whose text layer has no Unicode mapping, but a scan keeps its visible content in this
    /// image, so OCR and image-only compression can fall back to it.
    /// </summary>
    public static PdfExtractedImage? FindFullPageImage(
        PdfDocument document,
        int pageNumber,
        double pageWidth,
        double pageHeight)
    {
        const double tolerance = 0.5;
        var placements = document.Images.Placements(PdfPageSelection.From(pageNumber))
            .Where(placement => placement.PageNumber == pageNumber && placement.Opacity >= 0.99 && placement.Clip is null)
            .ToArray();
        if (placements.Length != 1)
        {
            return null;
        }

        var placement = placements[0];
        if (!placement.IsAxisAligned
            || placement.A <= 0
            || placement.D <= 0
            || Math.Abs(placement.X) > tolerance
            || Math.Abs(placement.Y) > tolerance
            || Math.Abs(placement.Width - pageWidth) > tolerance
            || Math.Abs(placement.Height - pageHeight) > tolerance)
        {
            return null;
        }

        return document.Images.Extract(PdfPageSelection.From(pageNumber))
            .FirstOrDefault(image => image.ObjectNumber == placement.ObjectNumber && image.IsImageFile);
    }

    public static string Stem(IPdfSource source)
    {
        var stem = Path.GetFileNameWithoutExtension(source.Name);
        if (string.IsNullOrWhiteSpace(stem))
        {
            return "document";
        }

        var invalid = Path.GetInvalidFileNameChars();
        return string.Concat(stem.Select(character => invalid.Contains(character) ? '_' : character));
    }

    /// <summary>Makes a bookmark title safe to use as part of a file name.</summary>
    public static string SafeFileName(string value, int maximumLength = 40)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(value
            .Select(character => invalid.Contains(character) || char.IsControl(character) ? '_' : character)
            .ToArray()).Trim();

        cleaned = string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (cleaned.Length == 0)
        {
            return "section";
        }

        return cleaned.Length <= maximumLength ? cleaned : cleaned[..maximumLength].TrimEnd();
    }

    public static void RequirePdf(IPdfSource source)
    {
        if (!string.Equals(Path.GetExtension(source.Name), ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"“{source.Name}”不是 PDF 文件。 ");
        }
    }

    public static void Report(
        IProgress<PdfOperationProgress>? progress,
        double? percent,
        string message) => progress?.Report(new PdfOperationProgress(percent, message));
}
