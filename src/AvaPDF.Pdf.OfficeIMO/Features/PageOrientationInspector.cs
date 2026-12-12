using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Pdf.OfficeIMO.Raster;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>
/// Per-page orientation report: the text layer answers first, and pages without one fall back to
/// ink projection on a small thumbnail. Ink can only say "lying on its side", so those pages are
/// reported as suspects instead of being silently rotated.
/// </summary>
internal static class PageOrientationInspector
{
    /// <summary>Long side of the thumbnail used for ink projection; big enough to see text lines.</summary>
    private const int ThumbnailDimension = 140;

    public static async Task<PdfRotationInspection> InspectAsync(
        IPdfSource source,
        string? pageRanges,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(source);
        OfficePdf.Report(progress, 10, "正在读取 PDF");
        var document = await OfficePdf.LoadAsync(source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var selection = PageRangeExpression.Resolve(pageRanges, pageCount, allowEmpty: true, distinct: true);
        return Inspect(document, selection, progress, cancellationToken);
    }

    public static PdfRotationInspection Inspect(
        PdfDocument document,
        IReadOnlyList<int> selection,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.Report(progress, 20, "正在分析页面文字方向");
        var selected = selection.ToHashSet();
        if (selection.Count == 0)
        {
            return new PdfRotationInspection(Array.Empty<PdfPageOrientation>());
        }

        // 按页读取：字体映射坏掉的页只丢这一页的文字证据，稍后交给墨迹分析，不影响其余页。
        var inspection = OfficePdf.ReadPages(document, selection, cancellationToken);
        var results = new SortedDictionary<int, PdfPageOrientation>();
        var rotations = new Dictionary<int, int>();
        var inkCandidates = new List<(int PageNumber, int Rotation)>();

        foreach (var page in inspection.Document.Pages.Where(page => selected.Contains(page.PageNumber)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rotation = Normalize(page.RotationDegrees);
            rotations[page.PageNumber] = rotation;

            var analysis = PageOrientationDetector.Analyze(
                page.RotationDegrees,
                page.TextBlocks
                    .SelectMany(block => block.Spans)
                    .Where(span => span.IsVisible && !span.IsArtifactContent)
                    .Select(span => new TextDirectionSample(span.RotationDegrees, span.Advance)));

            switch (analysis.Verdict)
            {
                case PageOrientationVerdict.Upright:
                    results[page.PageNumber] = new PdfPageOrientation(
                        page.PageNumber,
                        rotation,
                        PdfPageOrientationVerdict.Upright,
                        PdfOrientationEvidence.TextLayer,
                        0,
                        "文字层方向正常");
                    break;
                case PageOrientationVerdict.Rotate:
                    results[page.PageNumber] = new PdfPageOrientation(
                        page.PageNumber,
                        rotation,
                        PdfPageOrientationVerdict.Rotate,
                        PdfOrientationEvidence.TextLayer,
                        analysis.ClockwiseDegrees,
                        $"文字层显示需要{DescribeTurn(analysis.ClockwiseDegrees)}");
                    break;
                default:
                    inkCandidates.Add((page.PageNumber, rotation));
                    break;
            }
        }

        var failedPages = inspection.PageOutcomes
            .Where(outcome => !outcome.Succeeded && selected.Contains(outcome.PageNumber))
            .Select(outcome => outcome.PageNumber)
            .ToArray();
        if (failedPages.Length > 0)
        {
            var pageRotations = OfficePdf.GetPageGeometry(document, cancellationToken)
                .ToDictionary(page => page.PageNumber, page => page.RotationDegrees);
            foreach (var pageNumber in failedPages)
            {
                var rotation = Normalize(pageRotations.GetValueOrDefault(pageNumber));
                rotations[pageNumber] = rotation;
                inkCandidates.Add((pageNumber, rotation));
            }
        }

        if (inkCandidates.Count > 0)
        {
            AnalyzeInk(document, inkCandidates, results, progress, cancellationToken);
        }

        foreach (var pageNumber in selection.Where(pageNumber => !results.ContainsKey(pageNumber)))
        {
            results[pageNumber] = new PdfPageOrientation(
                pageNumber,
                rotations.GetValueOrDefault(pageNumber),
                PdfPageOrientationVerdict.Unknown,
                null,
                0,
                "没有足够的文字层，墨迹也不足以判断");
        }

        return new PdfRotationInspection(selection.Select(pageNumber => results[pageNumber]).ToArray());
    }

    private static void AnalyzeInk(
        PdfDocument document,
        IReadOnlyList<(int PageNumber, int Rotation)> candidates,
        IDictionary<int, PdfPageOrientation> results,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.Report(progress, 45, $"正在分析 {candidates.Count} 页的墨迹分布");
        IReadOnlyList<PdfPageRenderResult> rendered;
        try
        {
            rendered = document.Render.Pages(
                PdfPageSelection.From(candidates.Select(candidate => candidate.PageNumber).ToArray()),
                new PdfPageRenderOptions { ThumbnailMaxDimension = ThumbnailDimension, ContinueOnError = true },
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // 渲染失败不算错误：这些页按“无法判断”处理，绝不影响其余页的结论。
            return;
        }

        foreach (var render in rendered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidate = candidates.FirstOrDefault(item => item.PageNumber == render.PageNumber);
            if (candidate.PageNumber == 0)
            {
                continue;
            }

            var bytes = render.Bytes;
            if (!render.Succeeded || bytes is null || !PngLuminance.TryRead(bytes, out var luminance, out var width, out var height))
            {
                continue;
            }

            var ink = InkProjectionAnalyzer.Analyze(luminance, width, height);
            results[render.PageNumber] = ink.Verdict switch
            {
                InkProjectionVerdict.Sideways => new PdfPageOrientation(
                    render.PageNumber,
                    candidate.Rotation,
                    PdfPageOrientationVerdict.Suspect,
                    PdfOrientationEvidence.Ink,
                    0,
                    "无文字层，墨迹分布疑似侧躺，请确认左转还是右转"),
                InkProjectionVerdict.Upright => new PdfPageOrientation(
                    render.PageNumber,
                    candidate.Rotation,
                    PdfPageOrientationVerdict.Upright,
                    PdfOrientationEvidence.Ink,
                    0,
                    "无文字层，墨迹分布正常"),
                _ => new PdfPageOrientation(
                    render.PageNumber,
                    candidate.Rotation,
                    PdfPageOrientationVerdict.Unknown,
                    PdfOrientationEvidence.Ink,
                    0,
                    "无文字层，墨迹不足以判断方向")
            };
        }
    }

    private static string DescribeTurn(int clockwiseDegrees) => clockwiseDegrees switch
    {
        90 => "顺时针旋转 90°",
        180 => "旋转 180°",
        270 => "逆时针旋转 90°",
        _ => $"顺时针旋转 {clockwiseDegrees}°"
    };

    private static int Normalize(int degrees) => ((degrees % 360) + 360) % 360;
}
