using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>Host-facing entry point for the rotation preview list.</summary>
public sealed class PdfRotationInspector : IPdfRotationInspector
{
    public Task<PdfRotationInspection> InspectAsync(
        IPdfSource source,
        string? pageRanges,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken) =>
        PageOrientationInspector.InspectAsync(source, pageRanges, progress, cancellationToken);
}
