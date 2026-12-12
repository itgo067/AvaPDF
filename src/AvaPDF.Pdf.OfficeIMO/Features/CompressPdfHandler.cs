using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>
/// Lossy compression driven by image resampling, in two engines:
/// <list type="bullet">
///   <item><see cref="PdfCompressionMode.RebuildPages"/> re-renders pages and rebuilds an image-only PDF: always works, loses the text layer.</item>
///   <item><see cref="PdfCompressionMode.ReplaceImages"/> re-encodes embedded images in place: keeps text and vectors, but the library refuses some placements.</item>
/// </list>
/// Whatever the engine, a result that is not smaller than the source is discarded in favour of the original.
/// </summary>
public sealed class CompressPdfHandler : PdfOperationHandler<CompressPdfRequest>
{
    private const int MinimumDpi = 36;
    private const int MaximumDpi = 600;
    private const int MinimumQuality = 20;
    private const int MaximumQuality = 95;

    /// <summary>Pages rendered per batch; keeps memory bounded on long scans and stays under renderer limits.</summary>
    private const int RenderBatchSize = 20;

    private readonly IPdfImageEncoder? _encoder;

    /// <param name="encoder">Optional so hosts without an image codec can still load the other handlers.</param>
    public CompressPdfHandler(IPdfImageEncoder? encoder = null) => _encoder = encoder;

    public override PdfOperationKind Kind => PdfOperationKind.Compress;

    protected override async Task<PdfOperationResult> HandleAsync(
        CompressPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        Validate(request);
        var encoder = _encoder
            ?? throw new InvalidOperationException("当前宿主没有提供图片编码器，无法执行压缩。");

        var originalLength = await ReadLengthAsync(request.Source, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 10, "正在读取 PDF");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        if (originalLength <= 0)
        {
            // 无法窥察大小的来源（如流式上传）退而求其次，用序列化后的长度做对比基准。
            originalLength = document.ToBytes().LongLength;
        }
        var selection = Enumerable.Range(1, pageCount).ToArray();

        var outcome = request.Mode == PdfCompressionMode.RebuildPages
            ? RebuildPages(document, request, selection, pageCount, originalLength, encoder, progress, cancellationToken)
            : ReplaceImages(document, request, pageCount, originalLength, encoder, progress, cancellationToken);

        var fileName = $"{OfficePdf.Stem(request.Source)}-compressed.pdf";
        if (!outcome.Smaller)
        {
            // 压不下去就交回原始内容，绝不给用户一个更大又更差的文件。
            OfficePdf.Report(progress, 90, "压缩后体积未下降，保留原始内容");
            await OfficePdf.SaveAsync(document, request.Output, fileName, cancellationToken).ConfigureAwait(false);
            OfficePdf.Report(progress, 100, "压缩结束");
            return PdfOperationResult.Single(fileName, Describe(outcome) + "压缩结果未变小，已保留原始内容。");
        }

        OfficePdf.Report(progress, 90, "正在写入压缩结果");
        await OfficePdf.SaveBytesAsync(outcome.Bytes, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "压缩完成");
        return PdfOperationResult.Single(fileName, Describe(outcome));
    }

    private static CompressionOutcome RebuildPages(
        PdfDocument document,
        CompressPdfRequest request,
        int[] selection,
        int pageCount,
        long originalLength,
        IPdfImageEncoder encoder,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        // 页面尺寸只需要结构信息，不读文字层：字体映射坏掉的 PDF 也能正常重建。
        var sizes = OfficePdf.GetPageGeometry(document, cancellationToken)
            .Where(page => selection.Contains(page.PageNumber))
            .ToDictionary(page => page.PageNumber, page => (page.Width, page.Height));
        if (sizes.Count == 0)
        {
            throw new ArgumentException("没有可压缩的页面。 ");
        }

        OfficePdf.Report(progress, 20, $"正在以 {request.TargetDpi} DPI 渲染 {sizes.Count} 页");
        var images = new List<(byte[] Bytes, double Width, double Height)>(sizes.Count);
        var fallbackPages = 0;

        // 分批渲染：一次几百页会撞上渲染器的单次上限，也会把整份文档的位图同时留在内存里。
        foreach (var batch in selection.Chunk(RenderBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rendered = document.Render.Pages(
                PdfPageSelection.From(batch),
                // 字体映射坏掉的页只让这一页失败；下面用整页扫描图兜底，不再整单取消。
                new PdfPageRenderOptions { Dpi = request.TargetDpi, ContinueOnError = true },
                cancellationToken);

            foreach (var page in rendered)
            {
                if (!sizes.TryGetValue(page.PageNumber, out var size))
                {
                    throw new InvalidOperationException($"第 {page.PageNumber} 页的页面尺寸缺失，已取消压缩。");
                }

                if (page.Succeeded && page.Bytes is { Length: > 0 })
                {
                    images.Add((EncodePage(page.Bytes, request, encoder, page.PageNumber), size.Width, size.Height));
                    continue;
                }

                if (!IsUnsupportedTextMapping(page.Diagnostics))
                {
                    var reason = page.Diagnostics.Count == 0 ? "未知原因" : string.Join("；", page.Diagnostics);
                    throw new InvalidOperationException($"第 {page.PageNumber} 页渲染失败（{reason}），已取消压缩。");
                }

                images.Add((
                    EncodeScanFallback(document, page.PageNumber, size, request, encoder, page.Diagnostics),
                    size.Width,
                    size.Height));
                fallbackPages++;
            }

            OfficePdf.Report(
                progress,
                20 + (70.0 * images.Count / sizes.Count),
                $"正在压缩第 {images.Count}/{sizes.Count} 页");
        }

        var rebuilt = PdfDocument.Create(pdf =>
        {
            foreach (var (bytes, width, height) in images)
            {
                // 图片不带替代文字：输出因此不被结构化标记，后续仍可走"原地替换"引擎。
                pdf.Page(page => page
                    .Size(width, height)
                    .Margin(0)
                    .Content(content => content.Image(bytes, width, height)));
            }
        });

        return new CompressionOutcome(
            rebuilt.ToBytes(),
            originalLength,
            images.Count,
            0,
            PdfCompressionCoverage.Empty,
            0,
            PdfCompressionMode.RebuildPages,
            images.Count,
            fallbackPages);
    }

    private static bool IsUnsupportedTextMapping(IReadOnlyList<string> diagnostics) =>
        diagnostics.Any(diagnostic =>
            diagnostic.Contains("UnsupportedTextMapping", StringComparison.Ordinal)
            || diagnostic.Contains("usable mapping", StringComparison.Ordinal)
            || diagnostic.Contains("UniGB-UCS2-H", StringComparison.Ordinal));

    /// <summary>
    /// Renders a page whose text layer cannot be decoded from its full-page scan image. OfficeIMO
    /// cannot draw such a page (the glyph text run has no Unicode mapping), but scanned PDFs keep
    /// the visible page as one image placement, which is exactly what the image-only rebuild needs.
    /// </summary>
    private static byte[] EncodeScanFallback(
        PdfDocument document,
        int pageNumber,
        (double Width, double Height) pageSize,
        CompressPdfRequest request,
        IPdfImageEncoder encoder,
        IReadOnlyList<string> diagnostics)
    {
        PdfExtractedImage? image = null;
        try
        {
            image = OfficePdf.FindFullPageImage(document, pageNumber, pageSize.Width, pageSize.Height);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"第 {pageNumber} 页渲染失败（{exception.Message}），且无法读取整页扫描图，已取消压缩。", exception);
        }

        if (image is not null)
        {
            var targetWidth = Math.Max(1, (int)Math.Round(pageSize.Width * request.TargetDpi / 72.0));
            var targetHeight = Math.Max(1, (int)Math.Round(pageSize.Height * request.TargetDpi / 72.0));
            if (encoder.TryEncode(
                    new PdfImageEncodeRequest(
                        image.Bytes,
                        targetWidth,
                        targetHeight,
                        PdfImageOutputFormat.Jpeg,
                        request.JpegQuality,
                        request.PreferGrayscale),
                    out var encoded))
            {
                return encoded.Bytes;
            }
        }

        var reason = diagnostics.Count == 0 ? "未知原因" : string.Join("；", diagnostics);
        throw new InvalidOperationException(
            $"第 {pageNumber} 页渲染失败（{reason}），且没有可用的整页扫描图可替代，已取消压缩。");
    }

    /// <summary>Encodes one rendered page; keeps whichever of JPEG and the renderer's PNG is smaller.</summary>
    private static byte[] EncodePage(byte[] renderedPng, CompressPdfRequest request, IPdfImageEncoder encoder, int pageNumber)
    {
        if (!encoder.TryEncode(
                new PdfImageEncodeRequest(
                    renderedPng,
                    null,
                    null,
                    PdfImageOutputFormat.Jpeg,
                    request.JpegQuality,
                    request.PreferGrayscale),
                out var jpeg))
        {
            throw new InvalidOperationException($"第 {pageNumber} 页的图像编码失败，已取消压缩。");
        }

        // 纯文字/高对比页面 JPEG 反而更大，这时保留无损 PNG。
        return jpeg.Bytes.LongLength < renderedPng.LongLength ? jpeg.Bytes : renderedPng;
    }

    private static CompressionOutcome ReplaceImages(
        PdfDocument document,
        CompressPdfRequest request,
        int pageCount,
        long originalLength,
        IPdfImageEncoder encoder,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.Report(progress, 20, "正在查找可压缩的图片");
        var coverage = PdfCompressionCoverageReader.Read(document, request.TargetDpi);
        var placements = document.Images.Placements(null);
        var byObject = document.Images.Extract(null)
            .GroupBy(image => image.ObjectNumber)
            .ToDictionary(group => group.Key, group => group.First());

        var current = document;
        var handled = new HashSet<int>();
        var compressed = 0;
        var skipped = 0;
        var refused = 0;

        foreach (var placement in placements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!handled.Add(placement.ObjectNumber))
            {
                // 同一个图片对象可能被几十页引用，只处理一次。
                continue;
            }

            if (!byObject.TryGetValue(placement.ObjectNumber, out var image))
            {
                skipped++;
                continue;
            }

            var plan = PdfImageCompressionPolicy.Evaluate(
                PdfCompressionCoverageReader.ToCandidate(image, placement),
                request.TargetDpi);
            if (!plan.ShouldCompress
                || !encoder.TryEncode(
                    new PdfImageEncodeRequest(
                        image.Bytes,
                        plan.TargetWidth,
                        plan.TargetHeight,
                        PdfImageOutputFormat.Jpeg,
                        request.JpegQuality,
                        request.PreferGrayscale),
                    out var encoded))
            {
                skipped++;
                continue;
            }

            var live = current.Images.Placements(null)
                .FirstOrDefault(candidate => candidate.ObjectNumber == placement.ObjectNumber);
            if (live is null)
            {
                skipped++;
                continue;
            }

            try
            {
                current = current.Images.Replace(live, encoded.Bytes, new PdfImageEditOptions(), null).Document;
                compressed++;
                OfficePdf.Report(
                    progress,
                    20 + (70.0 * handled.Count / Math.Max(1, placements.Count)),
                    $"已处理 {handled.Count}/{placements.Count} 张图片");
            }
            catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException)
            {
                // 图片位于裁剪路径或结构化内容中：库拒绝替换，如实计为跳过。
                refused++;
            }
        }

        return new CompressionOutcome(
            current.ToBytes(),
            originalLength,
            compressed,
            skipped + refused,
            coverage,
            refused,
            PdfCompressionMode.ReplaceImages,
            pageCount,
            0);
    }

    private static async Task<long> ReadLengthAsync(IPdfSource source, CancellationToken cancellationToken)
    {
        await using var stream = await source.OpenReadAsync(cancellationToken).ConfigureAwait(false);
        return stream.CanSeek ? stream.Length : 0;
    }

    private static string Describe(CompressionOutcome outcome)
    {
        var saved = outcome.OriginalBytes - outcome.Bytes.LongLength;
        var percent = outcome.OriginalBytes <= 0 ? 0 : 100.0 * saved / outcome.OriginalBytes;
        var head = outcome.Smaller
            ? $"{FormatSize(outcome.OriginalBytes)} → {FormatSize(outcome.Bytes.LongLength)}（减少 {percent:F0}%）。"
            : $"{FormatSize(outcome.OriginalBytes)} → {FormatSize(outcome.Bytes.LongLength)}。";

        var body = outcome.Mode == PdfCompressionMode.RebuildPages
            ? $"{outcome.PageCount} 页已重建为图片版，文字层不再可搜索。"
            : outcome.CompressedImages > 0
                ? $"已重新编码 {outcome.CompressedImages} 张图片。"
                : "没有可安全重新编码的图片。";

        if (outcome.Mode == PdfCompressionMode.RebuildPages && outcome.FallbackPages > 0)
        {
            body += $"{outcome.FallbackPages} 页的文字层无法解码，已按原始整页扫描图重建。";
        }

        if (outcome.Mode == PdfCompressionMode.ReplaceImages && outcome.SkippedImages > 0)
        {
            body += $"{outcome.SkippedImages} 张图片保持原样（{DescribeReasons(outcome)}）。";
        }

        return head + body;
    }

    private static string DescribeReasons(CompressionOutcome outcome)
    {
        var parts = outcome.Coverage.SkippedByReason
            .Where(pair => pair.Value > 0)
            .OrderByDescending(pair => pair.Value)
            .Select(pair => $"{DescribeReason(pair.Key)} {pair.Value}")
            .ToList();

        if (outcome.RefusedImages > 0)
        {
            parts.Add($"裁剪或结构化内容 {outcome.RefusedImages}");
        }

        return parts.Count == 0 ? "未知原因" : string.Join("、", parts);
    }

    private static string DescribeReason(PdfImageSkipReason reason) => reason switch
    {
        PdfImageSkipReason.UnsupportedFilter => "格式无法重编码",
        PdfImageSkipReason.MaskOrTransparency => "含蒙版或透明",
        PdfImageSkipReason.DecodeParameters => "采样映射特殊",
        PdfImageSkipReason.UnsupportedColorSpace => "色彩空间不支持",
        PdfImageSkipReason.TooSmall => "尺寸过小",
        PdfImageSkipReason.AlreadyLowResolution => "分辨率已达标",
        _ => "其他"
    };

    private static string FormatSize(long bytes) => bytes >= 1024 * 1024
        ? $"{bytes / 1024.0 / 1024.0:F1} MB"
        : $"{Math.Max(1, bytes / 1024.0):F0} KB";

    private static void Validate(CompressPdfRequest request)
    {
        if (request.TargetDpi is < MinimumDpi or > MaximumDpi)
        {
            throw new ArgumentException($"目标分辨率需在 {MinimumDpi} 到 {MaximumDpi} DPI 之间。 ");
        }

        if (request.JpegQuality is < MinimumQuality or > MaximumQuality)
        {
            throw new ArgumentException($"JPEG 质量需在 {MinimumQuality} 到 {MaximumQuality} 之间。 ");
        }

        if (request.Mode is not (PdfCompressionMode.RebuildPages or PdfCompressionMode.ReplaceImages))
        {
            throw new ArgumentException("不支持的压缩方式。 ");
        }
    }

    private sealed record CompressionOutcome(
        byte[] Bytes,
        long OriginalBytes,
        int CompressedImages,
        int SkippedImages,
        PdfCompressionCoverage Coverage,
        int RefusedImages,
        PdfCompressionMode Mode,
        int PageCount,
        int FallbackPages)
    {
        public bool Smaller => Bytes.LongLength < OriginalBytes;
    }
}
