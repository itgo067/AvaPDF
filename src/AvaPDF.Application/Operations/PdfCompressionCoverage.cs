using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Common;
using AvaPDF.Domain;

namespace AvaPDF.Application.Operations;

/// <param name="Replaceable">
/// Result of actually attempting the in-place replacement: <c>true</c>/<c>false</c> when verification
/// ran, <c>null</c> when it was skipped. Policy alone cannot predict every refusal, so real samples are
/// measured by trying.
/// </param>
public sealed record PdfImageCoverageItem(
    string Name,
    int PageNumber,
    int ObjectNumber,
    int PixelWidth,
    int PixelHeight,
    double DisplayWidthPoints,
    double EffectiveDpi,
    PdfImageCompressionPlan Plan,
    bool? Replaceable = null);

/// <summary>
/// What a lossy compression run can do with a document. Built without verification it only reflects
/// the policy; built with verification it also records whether the library really accepted each image.
/// </summary>
public sealed record PdfCompressionCoverage(IReadOnlyList<PdfImageCoverageItem> Images, bool Verified = false)
{
    public static PdfCompressionCoverage Empty { get; } = new([]);

    public int TotalImages => Images.Count;

    /// <summary>Images that pass the policy and would be re-encoded if the library allows it.</summary>
    public int CompressibleImages => Images.Count(image => image.Plan.ShouldCompress);

    /// <summary>Compressible images the editor accepted; 0 when the analysis did not verify.</summary>
    public int ReplaceableImages => Images.Count(image => image.Plan.ShouldCompress && image.Replaceable == true);

    /// <summary>Compressible images the editor refused (clip paths, structured content).</summary>
    public int RejectedByStructure => Images.Count(image => image.Plan.ShouldCompress && image.Replaceable == false);

    /// <summary>Share of all images the in-place engine can realistically re-encode.</summary>
    public double UsableShare => TotalImages == 0 ? 0 : (double)ReplaceableImages / TotalImages;

    public IReadOnlyDictionary<PdfImageSkipReason, int> SkippedByReason => Images
        .Where(image => !image.Plan.ShouldCompress)
        .GroupBy(image => image.Plan.SkipReason)
        .ToDictionary(group => group.Key, group => group.Count());
}

public interface IPdfCompressionCoverageAnalyzer
{
    /// <param name="verifyReplaceability">
    /// Attempts each replacement to find out whether the editor accepts it. Costs one document rewrite
    /// per image, so it is meant for offline sample sweeps rather than the interactive path.
    /// </param>
    Task<PdfCompressionCoverage> AnalyzeAsync(
        IPdfSource source,
        int targetDpi,
        bool verifyReplaceability,
        CancellationToken cancellationToken);
}
