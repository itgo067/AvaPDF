using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

public sealed class ExtractPdfHandler : PdfOperationHandler<ExtractPdfRequest>
{
    public override PdfOperationKind Kind => PdfOperationKind.Extract;

    protected override async Task<PdfOperationResult> HandleAsync(
        ExtractPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pages = PageRangeExpression.Resolve(request.PageRanges, OfficePdf.GetPageCount(document, cancellationToken));
        OfficePdf.Report(progress, 40, $"正在提取 {pages.Count} 页");
        var result = document.Pages.Extract(request.PageRanges, cancellationToken);
        var fileName = $"{OfficePdf.Stem(request.Source)}-extracted.pdf";
        await OfficePdf.SaveAsync(result, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "提取完成");
        return PdfOperationResult.Single(fileName, $"已提取 {pages.Count} 页。");
    }
}

public sealed class DeletePdfHandler : PdfOperationHandler<DeletePdfRequest>
{
    public override PdfOperationKind Kind => PdfOperationKind.Delete;

    protected override async Task<PdfOperationResult> HandleAsync(
        DeletePdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var pages = PageRangeExpression.Resolve(request.PageRanges, pageCount, distinct: true);
        if (pages.Count >= pageCount)
        {
            throw new ArgumentException("不能删除文档的全部页面。 ");
        }

        OfficePdf.Report(progress, 40, $"正在删除 {pages.Count} 页");
        var result = document.Pages.Delete(request.PageRanges, cancellationToken);
        var fileName = $"{OfficePdf.Stem(request.Source)}-pages-deleted.pdf";
        await OfficePdf.SaveAsync(result, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "删除完成");
        return PdfOperationResult.Single(fileName, $"已删除 {pages.Count} 页，保留 {pageCount - pages.Count} 页。");
    }
}

public sealed class ReorderPdfHandler : PdfOperationHandler<ReorderPdfRequest>
{
    public override PdfOperationKind Kind => PdfOperationKind.Reorder;

    protected override async Task<PdfOperationResult> HandleAsync(
        ReorderPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var order = PageRangeExpression.Resolve(request.PageOrder, pageCount);
        if (order.Count != pageCount || order.Distinct().Count() != pageCount)
        {
            throw new ArgumentException($"重排顺序必须且不重复地包含全部 {pageCount} 页，例如 3,1-2。 ");
        }

        OfficePdf.Report(progress, 40, "正在重排页面");
        var result = document.Pages.Reorder(cancellationToken, order.ToArray());
        var fileName = $"{OfficePdf.Stem(request.Source)}-reordered.pdf";
        await OfficePdf.SaveAsync(result, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "重排完成");
        return PdfOperationResult.Single(fileName, $"已重排全部 {pageCount} 页。");
    }
}

public sealed class RotatePdfHandler : PdfOperationHandler<RotatePdfRequest>
{
    private const int ListedPageLimit = 12;

    public override PdfOperationKind Kind => PdfOperationKind.Rotate;

    protected override async Task<PdfOperationResult> HandleAsync(
        RotatePdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (request.Mode is not (PdfRotationMode.Fixed or PdfRotationMode.Auto or PdfRotationMode.Selected))
        {
            throw new ArgumentException("不支持的旋转方式。 ");
        }

        if (request.Mode == PdfRotationMode.Fixed && request.Angle is not (90 or 180 or 270))
        {
            throw new ArgumentException("旋转角度仅支持 90°、180° 或 270°。 ");
        }

        if (request.Mode == PdfRotationMode.Selected && request.PageRotations is not { Count: > 0 })
        {
            throw new ArgumentException("没有需要旋转的页面。 ");
        }

        OfficePdf.RequirePdf(request.Source);
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var pages = PageRangeExpression.Resolve(request.PageRanges, pageCount, allowEmpty: true, distinct: true);
        var selection = string.IsNullOrWhiteSpace(request.PageRanges)
            ? Enumerable.Range(1, pageCount).ToArray()
            : pages.ToArray();

        return request.Mode switch
        {
            PdfRotationMode.Selected => await RotateSelectedAsync(document, request, selection, progress, cancellationToken).ConfigureAwait(false),
            PdfRotationMode.Auto => await AutoRotateAsync(document, request, selection, progress, cancellationToken).ConfigureAwait(false),
            _ => await RotateByAngleAsync(document, request, selection, progress, cancellationToken).ConfigureAwait(false)
        };
    }

    private static async Task<PdfOperationResult> RotateByAngleAsync(
        PdfDocument document,
        RotatePdfRequest request,
        int[] selection,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.Report(progress, 40, $"正在旋转 {selection.Length} 页");
        var result = document.Pages.RotateBy(request.Angle, selection);
        var fileName = $"{OfficePdf.Stem(request.Source)}-rotated.pdf";
        await OfficePdf.SaveAsync(result, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "旋转完成");
        return PdfOperationResult.Single(fileName, $"已将 {selection.Length} 页顺时针旋转 {request.Angle}°。");
    }

    /// <summary>Applies the per-page turns the preview list produced.</summary>
    private static async Task<PdfOperationResult> RotateSelectedAsync(
        PdfDocument document,
        RotatePdfRequest request,
        int[] selection,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var available = selection.ToHashSet();
        var clockwiseByPage = new SortedDictionary<int, List<int>>();
        foreach (var rotation in request.PageRotations!)
        {
            if (rotation.ClockwiseDegrees is not (90 or 180 or 270))
            {
                throw new ArgumentException($"第 {rotation.PageNumber} 页的旋转角度仅支持 90°、180° 或 270°。 ");
            }

            if (!available.Contains(rotation.PageNumber))
            {
                throw new ArgumentException($"旋转清单里的第 {rotation.PageNumber} 页不在本次处理的页面范围内。 ");
            }

            if (!clockwiseByPage.TryGetValue(rotation.ClockwiseDegrees, out var turns))
            {
                clockwiseByPage[rotation.ClockwiseDegrees] = turns = [];
            }

            turns.Add(rotation.PageNumber);
        }

        return await ApplyAndSaveAsync(document, request, clockwiseByPage, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 自动转正：文字层先判向，没有文字层的扫描页再用墨迹投影兜底。
    /// 只有文字层能给出明确角度的页才会被自动旋转；墨迹只能说明"疑似侧躺"，方向交给预览列表里的人来选。
    /// </summary>
    private static async Task<PdfOperationResult> AutoRotateAsync(
        PdfDocument document,
        RotatePdfRequest request,
        int[] selection,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var inspection = PageOrientationInspector.Inspect(document, selection, progress, cancellationToken);
        var clockwiseByPage = new SortedDictionary<int, List<int>>();
        var upright = new List<int>();
        var suspect = new List<int>();
        var unknown = new List<int>();

        foreach (var page in inspection.Pages)
        {
            switch (page.Verdict)
            {
                case PdfPageOrientationVerdict.Rotate:
                    if (!clockwiseByPage.TryGetValue(page.SuggestedClockwiseDegrees, out var turns))
                    {
                        clockwiseByPage[page.SuggestedClockwiseDegrees] = turns = [];
                    }

                    turns.Add(page.PageNumber);
                    break;
                case PdfPageOrientationVerdict.Upright:
                    upright.Add(page.PageNumber);
                    break;
                case PdfPageOrientationVerdict.Suspect:
                    suspect.Add(page.PageNumber);
                    break;
                default:
                    unknown.Add(page.PageNumber);
                    break;
            }
        }

        var saved = await ApplyAndSaveAsync(document, request, clockwiseByPage, progress, cancellationToken).ConfigureAwait(false);
        return PdfOperationResult.Single(
            saved.OutputFiles[0],
            DescribeAuto(clockwiseByPage, upright, suspect, unknown));
    }

    private static async Task<PdfOperationResult> ApplyAndSaveAsync(
        PdfDocument document,
        RotatePdfRequest request,
        IReadOnlyDictionary<int, List<int>> clockwiseByPage,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var result = document;
        foreach (var (degrees, turnedPages) in clockwiseByPage)
        {
            OfficePdf.Report(progress, 70, $"正在旋转 {turnedPages.Count} 页（{DescribeTurn(degrees)}）");
            result = result.Pages.RotateBy(degrees, turnedPages.ToArray());
        }

        var fileName = $"{OfficePdf.Stem(request.Source)}-rotated.pdf";
        OfficePdf.Report(progress, 90, "正在写入旋转结果");
        await OfficePdf.SaveAsync(result, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "旋转完成");

        var turned = clockwiseByPage.Sum(pair => pair.Value.Count);
        var message = turned == 0
            ? "没有需要旋转的页面，已生成副本。"
            : $"已旋转 {turned} 页：{string.Join("；", clockwiseByPage.Select(pair => $"{DescribeTurn(pair.Key)}（{FormatPages(pair.Value)}）"))}。";
        return PdfOperationResult.Single(fileName, message);
    }

    private static string DescribeAuto(
        IReadOnlyDictionary<int, List<int>> clockwiseByPage,
        IReadOnlyList<int> upright,
        IReadOnlyList<int> suspect,
        IReadOnlyList<int> unknown)
    {
        var turned = clockwiseByPage.Sum(pair => pair.Value.Count);
        var message = turned == 0
            ? "没有需要自动旋转的页面。"
            : $"已自动旋转 {turned} 页：{string.Join("；", clockwiseByPage.Select(pair => $"{DescribeTurn(pair.Key)}（{FormatPages(pair.Value)}）"))}。";

        if (upright.Count > 0)
        {
            message += $"{upright.Count} 页方向正常。";
        }

        if (suspect.Count > 0)
        {
            message += $"{suspect.Count} 页疑似侧躺（{FormatPages(suspect)}），左右方向无法自动判断，已保留原样。";
        }

        if (unknown.Count > 0)
        {
            message += $"{unknown.Count} 页无法判断（{FormatPages(unknown)}），已保留原样。";
        }

        return message;
    }

    private static string DescribeTurn(int clockwiseDegrees) => clockwiseDegrees switch
    {
        90 => "顺时针 90°",
        180 => "180°",
        270 => "逆时针 90°",
        _ => $"顺时针 {clockwiseDegrees}°"
    };

    private static string FormatPages(IReadOnlyList<int> pages)
    {
        if (pages.Count == 0)
        {
            return string.Empty;
        }

        var head = pages.Take(ListedPageLimit).Select(page => $"第 {page} 页");
        return pages.Count > ListedPageLimit
            ? $"{string.Join("、", head)} 等 {pages.Count} 页"
            : string.Join("、", head);
    }
}
