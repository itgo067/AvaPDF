using System.Text;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>
/// Extracts the text layer as UTF-8 TXT. Pages without a text layer (scans, photos, flattened
/// exports) are rendered and handed to the OCR engine when the host provides one.
/// </summary>
public sealed class ExtractTextPdfHandler : PdfOperationHandler<ExtractTextPdfRequest>
{
    /// <summary>Rendering DPI for scans: A4 lands around 1654×2339 pixels, enough for body text.</summary>
    private const int OcrDpi = 200;

    /// <summary>Raster budget per page (about A3 at 200 DPI); larger pages fall back to a lower DPI.</summary>
    private const double MaximumOcrPixels = 9_000_000;

    private const int MinimumOcrDpi = 100;

    private readonly IPdfOcrEngine? _ocrEngine;

    /// <param name="ocrEngine">Optional: without it scanned pages are reported instead of recognised.</param>
    public ExtractTextPdfHandler(IPdfOcrEngine? ocrEngine = null) => _ocrEngine = ocrEngine;

    public override PdfOperationKind Kind => PdfOperationKind.ExtractText;

    protected override async Task<PdfOperationResult> HandleAsync(
        ExtractTextPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        OfficePdf.Report(progress, 10, "正在读取文本");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var selectedPages = PageRangeExpression.Resolve(request.PageRanges, pageCount, allowEmpty: true, distinct: true)
            .Distinct()
            .ToArray();
        var pages = ReadPages(document, selectedPages, cancellationToken, out var mappingFailures, out var unsupportedPages);
        var warnings = new List<string>();
        AddReadWarnings(mappingFailures, unsupportedPages, _ocrEngine is not null, warnings);
        var scanned = pages.Where(page => page.NeedsOcr).ToList();
        var checkpoints = request.Checkpoints;
        var pending = new List<PageText>();
        var recognized = 0;
        foreach (var page in scanned)
        {
            if (checkpoints?.TryGetPage(page.PageNumber) is { } cached)
            {
                // 上次跑到一半的页：直接用已保存的识别结果，不再渲染和推理。
                page.Text = cached;
                if (cached.Length > 0)
                {
                    page.Recognized = true;
                    recognized++;
                }

                continue;
            }

            pending.Add(page);
        }

        string? unavailable = null;
        if (pending.Count > 0)
        {
            if (_ocrEngine is null)
            {
                unavailable = "当前宿主没有 OCR 组件";
            }
            else
            {
                (recognized, unavailable) = RecognizeScans(
                    document,
                    pending,
                    recognized,
                    scanned.Count,
                    checkpoints,
                    progress,
                    warnings,
                    cancellationToken);
            }
        }

        var text = new StringBuilder();
        foreach (var page in pages)
        {
            text.Append($"===== 第 {page.PageNumber} 页");
            text.Append(page.Recognized ? "（OCR）" : string.Empty);
            text.AppendLine(" =====");
            if (page.Text.Length > 0)
            {
                text.AppendLine(page.Text);
            }

            text.AppendLine();
        }

        var unmappableCount = pages.Count(page => page.Unmappable);
        var fileName = $"{OfficePdf.Stem(request.Source)}-text.txt";
        OfficePdf.Report(progress, 90, "正在写入 TXT");
        await using var output = await request.Output.OpenWriteAsync(fileName, cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text.ToString()), cancellationToken)
            .ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "文本提取完成");
        return PdfOperationResult.Single(
            fileName,
            Describe(pages.Count, scanned.Count, unmappableCount, recognized, unavailable, warnings.Count > 0),
            warnings);
    }

    /// <summary>Renders one scan at a time so a long scan never holds every page bitmap at once.</summary>
    private (int Recognized, string? Unavailable) RecognizeScans(
        PdfDocument document,
        List<PageText> pending,
        int alreadyRecognized,
        int totalScanned,
        IPdfOcrCheckpointStore? checkpoints,
        IProgress<PdfOperationProgress>? progress,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var recognized = alreadyRecognized;
        for (var index = 0; index < pending.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = pending[index];
            OfficePdf.Report(
                progress,
                20 + (65.0 * (totalScanned - pending.Count + index) / totalScanned),
                $"正在识别第 {index + 1}/{pending.Count} 页");

            var image = RenderPage(document, page.PageNumber, page.OcrDpi, page.PageWidth, page.PageHeight, warnings, cancellationToken);
            if (image is null)
            {
                continue;
            }

            try
            {
                var result = _ocrEngine!.Recognize(image, cancellationToken);
                // 空白页也记下来，否则重启后会重复渲染和推理这一页。
                checkpoints?.SavePage(page.PageNumber, result.Text);
                if (string.IsNullOrWhiteSpace(result.Text))
                {
                    warnings.Add($"第 {page.PageNumber} 页没有识别到文字。");
                    continue;
                }

                page.Text = result.Text;
                page.Recognized = true;
                recognized++;
            }
            catch (PdfOcrUnavailableException exception)
            {
                return (recognized, exception.Message);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                warnings.Add($"第 {page.PageNumber} 页 OCR 失败：{exception.Message}");
            }
        }

        return (recognized, null);
    }

    private static byte[]? RenderPage(
        PdfDocument document,
        int pageNumber,
        int dpi,
        double pageWidth,
        double pageHeight,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        string? failure = null;
        try
        {
            var rendered = document.Render.Pages(
                PdfPageSelection.From(pageNumber),
                new PdfPageRenderOptions { Dpi = dpi, ContinueOnError = false },
                cancellationToken);
            var page = rendered.Count == 1 ? rendered[0] : null;
            if (page is { Succeeded: true, Bytes: { Length: > 0 } bytes })
            {
                return bytes;
            }

            failure = "渲染器没有返回位图";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            failure = exception.Message;
        }

        // 字体映射坏掉的页连渲染器都画不出来；扫描件的可见内容就是那张整页图，直接交给 OCR。
        PdfExtractedImage? scan = null;
        try
        {
            scan = OfficePdf.FindFullPageImage(document, pageNumber, pageWidth, pageHeight);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            failure ??= exception.Message;
        }

        if (scan is not null)
        {
            return scan.Bytes;
        }

        warnings.Add(failure is null
            ? $"第 {pageNumber} 页渲染失败，未做 OCR。"
            : $"第 {pageNumber} 页渲染失败，未做 OCR：{failure}");
        return null;
    }

    private static List<PageText> ReadPages(
        PdfDocument document,
        IReadOnlyList<int> selectedPages,
        CancellationToken cancellationToken,
        out List<(int PageNumber, PdfUnsupportedTextMappingException? Error)> mappingFailures,
        out List<(int PageNumber, IReadOnlyList<string> Filters)> unsupportedPages)
    {
        mappingFailures = [];
        unsupportedPages = [];
        var pages = new List<PageText>(selectedPages.Count);
        if (selectedPages.Count == 0)
        {
            return pages;
        }

        IReadOnlyList<PdfPageInfo> geometry;
        try
        {
            var inspection = OfficePdf.ReadPages(document, selectedPages, cancellationToken);
            geometry = inspection.SourceInfo.Pages;
            var sizes = geometry.ToDictionary(page => page.PageNumber, page => (page.Width, page.Height));
            foreach (var outcome in inspection.PageOutcomes.OrderBy(outcome => outcome.PageNumber))
            {
                if (outcome.Succeeded && outcome.Page is { } page)
                {
                    pages.Add(new PageText(page.PageNumber, ReadNativeText(page), OcrDpiFor(page), page.Width, page.Height));
                    continue;
                }

                var size = sizes.GetValueOrDefault(outcome.PageNumber);
                pages.Add(new PageText(
                    outcome.PageNumber,
                    string.Empty,
                    OcrDpiFor(size.Width, size.Height),
                    size.Width,
                    size.Height,
                    unmappable: outcome.Status == PdfPageReadStatus.UnmappableText));
                if (outcome.Status == PdfPageReadStatus.UnmappableText)
                {
                    mappingFailures.Add((outcome.PageNumber, outcome.MappingFailure));
                }
                else if (outcome.Status == PdfPageReadStatus.UnsupportedContentStreamFilter)
                {
                    unsupportedPages.Add((outcome.PageNumber, outcome.UnsupportedFilters));
                }
            }
        }
        catch (PdfUnsupportedTextMappingException exception)
        {
            // ReadForInspection 本身按页隔离；这里再兜一层，保证无论库版本如何，
            // 一个坏字体都不会让整次提取失败，而是把这些页交给 OCR。
            geometry = OfficePdf.GetPageGeometry(document, cancellationToken);
            var sizes = geometry.ToDictionary(page => page.PageNumber, page => (page.Width, page.Height));
            foreach (var pageNumber in selectedPages)
            {
                var size = sizes.GetValueOrDefault(pageNumber);
                pages.Add(new PageText(pageNumber, string.Empty, OcrDpiFor(size.Width, size.Height), size.Width, size.Height, unmappable: true));
                mappingFailures.Add((pageNumber, exception));
            }
        }

        return pages;
    }

    private static void AddReadWarnings(
        IReadOnlyList<(int PageNumber, PdfUnsupportedTextMappingException? Error)> mappingFailures,
        IReadOnlyList<(int PageNumber, IReadOnlyList<string> Filters)> unsupportedPages,
        bool ocrAvailable,
        List<string> warnings)
    {
        foreach (var group in mappingFailures.GroupBy(failure => (
                     Font: failure.Error?.FontResource,
                     Encoding: failure.Error?.EncodingName)))
        {
            var error = group.First().Error;
            var font = string.IsNullOrWhiteSpace(error?.FontResource) ? "未知字体" : $"/{error.FontResource}";
            var encoding = string.IsNullOrWhiteSpace(error?.EncodingName) ? "未知编码" : error.EncodingName;
            var outcome = ocrAvailable ? "已改用 OCR。" : "无法提取文字层。";
            warnings.Add($"第 {FormatPageList(group.Select(failure => failure.PageNumber))} 页的字体 {font}（{encoding}）没有可用的 Unicode 映射，{outcome}");
        }

        foreach (var (pageNumber, filters) in unsupportedPages)
        {
            var list = filters.Count == 0 ? "未知过滤器" : string.Join("、", filters);
            warnings.Add($"第 {pageNumber} 页包含不支持的流过滤器（{list}），已跳过。");
        }
    }

    private static string FormatPageList(IEnumerable<int> pageNumbers)
    {
        var ordered = pageNumbers.Distinct().OrderBy(pageNumber => pageNumber).ToArray();
        return ordered.Length <= 8
            ? string.Join("、", ordered)
            : $"{string.Join("、", ordered.Take(8))} 等 {ordered.Length}";
    }

    private static string ReadNativeText(PdfLogicalPage page) =>
        string.Join(
            Environment.NewLine,
            page.TextBlocks.Select(block => block.Text).Where(text => !string.IsNullOrWhiteSpace(text)));

    /// <summary>
    /// A3 and poster-sized pages would otherwise produce tens of megapixels and dominate the memory
    /// of the whole run; cap the raster and let the recogniser downscale instead.
    /// </summary>
    private static int OcrDpiFor(PdfLogicalPage page) => OcrDpiFor(page.Width, page.Height);

    private static int OcrDpiFor(double width, double height)
    {
        var area = width * height;
        if (area <= 0)
        {
            return OcrDpi;
        }

        var capped = Math.Sqrt(MaximumOcrPixels * 72.0 * 72.0 / area);
        return (int)Math.Clamp(Math.Floor(capped), MinimumOcrDpi, OcrDpi);
    }

    private static string Describe(
        int pageTotal,
        int scannedCount,
        int unmappableCount,
        int recognized,
        string? unavailable,
        bool hasWarnings)
    {
        if (scannedCount == 0)
        {
            return $"原生文本已提取（{pageTotal} 页）。";
        }

        var detail = unmappableCount switch
        {
            0 => $"{scannedCount} 页没有文字层",
            var count when count == scannedCount => $"{count} 页字体编码无法解码",
            var count => $"{scannedCount} 页没有可提取的文字（其中 {count} 页字体编码无法解码）"
        };
        if (unavailable is not null)
        {
            return $"已提取 {pageTotal} 页文本；{detail}，未做 OCR（{unavailable}）。";
        }

        var message = $"已提取 {pageTotal} 页文本；{detail}，其中 {recognized} 页由 OCR 识别";
        return hasWarnings ? $"{message}，其余页见警告。" : $"{message}。";
    }

    private sealed class PageText(
        int pageNumber,
        string text,
        int ocrDpi,
        double pageWidth,
        double pageHeight,
        bool unmappable = false)
    {
        public int PageNumber { get; } = pageNumber;

        public int OcrDpi { get; } = ocrDpi;

        public double PageWidth { get; } = pageWidth;

        public double PageHeight { get; } = pageHeight;

        public string Text { get; set; } = text;

        public bool Recognized { get; set; }

        public bool Unmappable { get; } = unmappable;

        public bool NeedsOcr => string.IsNullOrWhiteSpace(Text);
    }
}
