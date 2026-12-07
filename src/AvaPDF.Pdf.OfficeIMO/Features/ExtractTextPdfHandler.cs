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
            .ToHashSet();
        var pages = document.Read(cancellationToken: cancellationToken)
            .Pages
            .Where(page => selectedPages.Contains(page.PageNumber))
            .OrderBy(page => page.PageNumber)
            .Select(page => new PageText(page.PageNumber, ReadNativeText(page), OcrDpiFor(page)))
            .ToList();

        var warnings = new List<string>();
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

        var fileName = $"{OfficePdf.Stem(request.Source)}-text.txt";
        OfficePdf.Report(progress, 90, "正在写入 TXT");
        await using var output = await request.Output.OpenWriteAsync(fileName, cancellationToken).ConfigureAwait(false);
        await output.WriteAsync(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text.ToString()), cancellationToken)
            .ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "文本提取完成");
        return PdfOperationResult.Single(
            fileName,
            Describe(pages.Count, scanned.Count, recognized, unavailable, warnings.Count > 0),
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
                $"正在识别第 {index + 1}/{pending.Count} 页未处理的扫描页");

            var image = RenderPage(document, page.PageNumber, page.OcrDpi, warnings, cancellationToken);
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
        List<string> warnings,
        CancellationToken cancellationToken)
    {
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

            warnings.Add($"第 {pageNumber} 页渲染失败，未做 OCR。");
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            warnings.Add($"第 {pageNumber} 页渲染失败，未做 OCR：{exception.Message}");
            return null;
        }
    }

    private static string ReadNativeText(PdfLogicalPage page) =>
        string.Join(
            Environment.NewLine,
            page.TextBlocks.Select(block => block.Text).Where(text => !string.IsNullOrWhiteSpace(text)));

    /// <summary>
    /// A3 and poster-sized pages would otherwise produce tens of megapixels and dominate the memory
    /// of the whole run; cap the raster and let the recogniser downscale instead.
    /// </summary>
    private static int OcrDpiFor(PdfLogicalPage page)
    {
        var area = page.Width * page.Height;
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
        int recognized,
        string? unavailable,
        bool hasWarnings)
    {
        if (scannedCount == 0)
        {
            return $"原生文本已提取（{pageTotal} 页）。";
        }

        if (unavailable is not null)
        {
            return $"已提取 {pageTotal} 页文本；{scannedCount} 页没有文字层，未做 OCR（{unavailable}）。";
        }

        var message = $"已提取 {pageTotal} 页文本；{scannedCount} 页没有文字层，其中 {recognized} 页由 OCR 识别";
        return hasWarnings ? $"{message}，其余页见警告。" : $"{message}。";
    }

    private sealed class PageText(int pageNumber, string text, int ocrDpi)
    {
        public int PageNumber { get; } = pageNumber;

        public int OcrDpi { get; } = ocrDpi;

        public string Text { get; set; } = text;

        public bool Recognized { get; set; }

        public bool NeedsOcr => string.IsNullOrWhiteSpace(Text);
    }
}
