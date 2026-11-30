using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>Exports every selected page as an image file at the requested resolution.</summary>
public sealed class PdfToImageHandler : PdfOperationHandler<PdfToImageRequest>
{
    private const int MinimumDpi = 36;
    private const int MaximumDpi = 600;

    /// <summary>Page renders are exported at this quality; good enough for previews and printing.</summary>
    private const int JpegQuality = 90;

    private readonly IPdfImageEncoder? _encoder;

    /// <param name="encoder">Only needed for JPEG; without it PNG still works.</param>
    public PdfToImageHandler(IPdfImageEncoder? encoder = null) => _encoder = encoder;

    public override PdfOperationKind Kind => PdfOperationKind.PdfToImage;

    protected override async Task<PdfOperationResult> HandleAsync(
        PdfToImageRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        if (request.Dpi is < MinimumDpi or > MaximumDpi)
        {
            throw new ArgumentException($"导出分辨率需在 {MinimumDpi} 到 {MaximumDpi} DPI 之间。 ");
        }

        if (request.Format is not (PdfImageExportFormat.Png or PdfImageExportFormat.Jpeg))
        {
            throw new ArgumentException("不支持的图片格式。 ");
        }

        if (request.Format == PdfImageExportFormat.Jpeg && _encoder is null)
        {
            throw new InvalidOperationException("当前宿主没有提供图片编码器，无法导出 JPEG，请改用 PNG。");
        }

        OfficePdf.Report(progress, 10, "正在读取 PDF");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var pages = PageRangeExpression.Resolve(request.PageRanges, pageCount, allowEmpty: true, distinct: true);
        var selection = string.IsNullOrWhiteSpace(request.PageRanges)
            ? Enumerable.Range(1, pageCount).ToArray()
            : pages.ToArray();

        OfficePdf.Report(progress, 30, $"正在以 {request.Dpi} DPI 渲染 {selection.Length} 页");
        var rendered = document.Render.Pages(
            PdfPageSelection.From(selection),
            new PdfPageRenderOptions { Dpi = request.Dpi, ContinueOnError = false },
            cancellationToken);

        var stem = OfficePdf.Stem(request.Source);
        var outputFiles = new List<string>(rendered.Count);
        for (var index = 0; index < rendered.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = rendered[index];
            if (!page.Succeeded || page.Bytes is null)
            {
                throw new InvalidOperationException($"第 {page.PageNumber} 页渲染失败。");
            }

            var (bytes, extension) = Encode(page.Bytes, request.Format, page.PageNumber);
            var fileName = $"{stem}-page-{page.PageNumber:000}{extension}";
            OfficePdf.Report(progress, 30 + (65.0 * (index + 1) / rendered.Count), $"正在保存第 {index + 1}/{rendered.Count} 页");
            await OfficePdf.SaveBytesAsync(bytes, request.Output, fileName, cancellationToken).ConfigureAwait(false);
            outputFiles.Add(fileName);
        }

        OfficePdf.Report(progress, 100, "导出完成");
        var format = request.Format == PdfImageExportFormat.Jpeg ? "JPEG" : "PNG";
        return new PdfOperationResult(outputFiles, $"已导出 {outputFiles.Count} 页图片（{format}，{request.Dpi} DPI）。");
    }

    private (byte[] Bytes, string Extension) Encode(byte[] renderedPng, PdfImageExportFormat format, int pageNumber)
    {
        if (format == PdfImageExportFormat.Png)
        {
            return (renderedPng, ".png");
        }

        if (!_encoder!.TryEncode(
                new PdfImageEncodeRequest(renderedPng, null, null, PdfImageOutputFormat.Jpeg, JpegQuality, PreferGrayscale: false),
                out var jpeg))
        {
            throw new InvalidOperationException($"第 {pageNumber} 页转换为 JPEG 失败。");
        }

        return (jpeg.Bytes, jpeg.Extension);
    }
}

/// <summary>
/// Exports the images embedded in the document as standalone files.
/// An image referenced by many pages is written once; formats that cannot be delivered as a usable
/// file (raw fax and JPEG2000 streams) are skipped and reported.
/// </summary>
public sealed class ExtractImagesHandler : PdfOperationHandler<ExtractImagesRequest>
{
    public override PdfOperationKind Kind => PdfOperationKind.ExtractImages;

    protected override async Task<PdfOperationResult> HandleAsync(
        ExtractImagesRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        OfficePdf.Report(progress, 15, "正在查找内嵌图片");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var pages = PageRangeExpression.Resolve(request.PageRanges, pageCount, allowEmpty: true, distinct: true)
            .ToHashSet();

        // 同一图片对象可能被几十页引用：按摆放位置算出它出现在哪些页，再按页范围过滤，只导一次。
        var pagesByObject = document.Images.Placements(null)
            .GroupBy(placement => placement.ObjectNumber)
            .ToDictionary(group => group.Key, group => group.Select(placement => placement.PageNumber).ToHashSet());

        var candidates = document.Images.Extract(null)
            .GroupBy(image => image.ObjectNumber)
            .Select(group => group.First())
            .Select(image => (Image: image, UsedPages: pagesByObject.GetValueOrDefault(image.ObjectNumber)))
            .Where(candidate => candidate.UsedPages is not null && candidate.UsedPages.Overlaps(pages))
            .Select(candidate => (candidate.Image, Page: candidate.UsedPages!.Where(pages.Contains).Min()))
            .OrderBy(candidate => candidate.Page)
            .ThenBy(candidate => candidate.Image.ObjectNumber)
            .ToArray();

        var stem = OfficePdf.Stem(request.Source);
        var outputFiles = new List<string>(candidates.Length);
        var skipped = 0;
        foreach (var (image, page) in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!image.IsImageFile || image.Bytes.Length == 0)
            {
                skipped++;
                continue;
            }

            var extension = NormalizeExtension(image.FileExtension);
            var fileName = $"{stem}-p{page:000}-{outputFiles.Count + 1:00}{extension}";
            OfficePdf.Report(progress, 20 + (75.0 * (outputFiles.Count + skipped) / candidates.Length), $"正在导出第 {outputFiles.Count + 1} 张图片");
            await OfficePdf.SaveBytesAsync(image.Bytes, request.Output, fileName, cancellationToken).ConfigureAwait(false);
            outputFiles.Add(fileName);
        }

        OfficePdf.Report(progress, 100, "提取完成");
        var message = outputFiles.Count == 0
            ? skipped > 0
                ? $"文档里没有可直接导出的图片，{skipped} 处内嵌图像格式无法导出。"
                : "文档里没有内嵌图片。"
            : skipped > 0
                ? $"已导出 {outputFiles.Count} 张图片，{skipped} 处格式无法导出已跳过。"
                : $"已导出 {outputFiles.Count} 张图片。";
        return new PdfOperationResult(outputFiles, message);
    }

    private static string NormalizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
        {
            return ".bin";
        }

        var trimmed = extension.Trim();
        return trimmed.StartsWith('.') ? trimmed : "." + trimmed;
    }
}
