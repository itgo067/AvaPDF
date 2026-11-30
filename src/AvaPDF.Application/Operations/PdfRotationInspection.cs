using AvaPDF.Application.Abstractions;
using AvaPDF.Domain;

namespace AvaPDF.Application.Operations;

public enum PdfPageOrientationVerdict
{
    /// <summary>The text layer or the ink distribution says the page already reads upright.</summary>
    Upright,

    /// <summary>The text layer says the page needs a specific quarter turn.</summary>
    Rotate,

    /// <summary>No text layer, but the ink looks like lines of text lying on their side; left or right is undecided.</summary>
    Suspect,

    /// <summary>Neither the text layer nor the ink distribution can decide.</summary>
    Unknown
}

public enum PdfOrientationEvidence
{
    TextLayer,
    Ink
}

/// <param name="SuggestedClockwiseDegrees">Only set for <see cref="PdfPageOrientationVerdict.Rotate"/>; 0 elsewhere.</param>
/// <param name="Reason">Short Chinese explanation, ready to show next to the page.</param>
public sealed record PdfPageOrientation(
    int PageNumber,
    int CurrentRotationDegrees,
    PdfPageOrientationVerdict Verdict,
    PdfOrientationEvidence? Evidence,
    int SuggestedClockwiseDegrees,
    string Reason);

public sealed record PdfRotationInspection(IReadOnlyList<PdfPageOrientation> Pages);

/// <summary>Read-only orientation report used by the rotation preview; applying it stays a separate job.</summary>
public interface IPdfRotationInspector
{
    Task<PdfRotationInspection> InspectAsync(
        IPdfSource source,
        string? pageRanges,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken);
}
