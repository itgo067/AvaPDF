using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>Reads every unique embedded image and asks the policy what could be done with it.</summary>
internal static class PdfCompressionCoverageReader
{
    /// <param name="verifyReplaceability">
    /// When true, each compressible image is really handed to the editor (with its own bytes) to learn
    /// whether the placement is replaceable. Policy flags cannot predict structured-content refusals.
    /// </param>
    public static PdfCompressionCoverage Read(PdfDocument document, int targetDpi, bool verifyReplaceability = false)
    {
        var placements = document.Images.Placements(null);
        var images = document.Images.Extract(null)
            .GroupBy(image => image.ObjectNumber)
            .ToDictionary(group => group.Key, group => group.First());

        var items = new List<PdfImageCoverageItem>(placements.Count);
        var seen = new HashSet<int>();
        var working = document;
        foreach (var placement in placements)
        {
            // 同一图片对象可能被多页引用，覆盖率只统计一次。
            if (!seen.Add(placement.ObjectNumber) || !images.TryGetValue(placement.ObjectNumber, out var image))
            {
                continue;
            }

            var candidate = ToCandidate(image, placement);
            var plan = PdfImageCompressionPolicy.Evaluate(candidate, targetDpi);
            bool? replaceable = null;
            if (verifyReplaceability && plan.ShouldCompress)
            {
                replaceable = TryReplace(working, placement.ObjectNumber, image.Bytes, ref working);
            }

            items.Add(new PdfImageCoverageItem(
                candidate.Name,
                placement.PageNumber,
                placement.ObjectNumber,
                image.Width,
                image.Height,
                placement.Width,
                PdfImageCompressionPolicy.EffectiveDpi(candidate),
                plan,
                replaceable));
        }

        return new PdfCompressionCoverage(items, verifyReplaceability);
    }

    private static bool TryReplace(
        PdfDocument document,
        int objectNumber,
        byte[] imageBytes,
        ref PdfDocument working)
    {
        var live = working.Images.Placements(null)
            .FirstOrDefault(candidate => candidate.ObjectNumber == objectNumber);
        if (live is null)
        {
            return false;
        }

        try
        {
            // 用原字节做一次空替换：只为验证该摆放是否可编辑。
            working = working.Images.Replace(live, imageBytes, new PdfImageEditOptions(), null).Document;
            return true;
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
        {
            return false;
        }
    }

    public static PdfImageCandidate ToCandidate(PdfExtractedImage image, PdfImagePlacement placement) =>
        new(
            string.IsNullOrWhiteSpace(image.ResourceName) ? $"obj {image.ObjectNumber}" : image.ResourceName,
            image.Filter,
            image.ColorSpace,
            image.Width,
            image.Height,
            placement.Width,
            placement.Height,
            image.IsImageMask,
            image.HasTransparencyMask,
            image.HasUnresolvedTransparencyMask,
            image.HasExplicitDecode,
            image.HasDecodeParameters);
}

/// <summary>Host-facing coverage report, used by the sample sweep to measure real-world reach.</summary>
public sealed class PdfCompressionCoverageAnalyzer : IPdfCompressionCoverageAnalyzer
{
    public async Task<PdfCompressionCoverage> AnalyzeAsync(
        IPdfSource source,
        int targetDpi,
        bool verifyReplaceability,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(source);
        var document = await OfficePdf.LoadAsync(source, cancellationToken).ConfigureAwait(false);
        return PdfCompressionCoverageReader.Read(document, targetDpi, verifyReplaceability);
    }
}
