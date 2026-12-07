using System.Text.Json;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Web.Storage;

namespace AvaPDF.Web.Jobs;

/// <summary>
/// Turns a queued ticket into the same request objects the desktop app builds, so every tool behaves
/// identically on both hosts. All parsing lives here; the UI only collects strings and numbers.
/// </summary>
public sealed class JobRequestFactory(LocalFileStore store)
{
    public PdfOperationRequest Create(JobTicket ticket, IPdfOutputTarget output)
    {
        var files = ticket.Files;
        var p = ticket.Parameters;
        var source = files.Count > 0
            ? store.ToSource(files[0])
            : throw new ArgumentException("请先选择文件。");

        return ticket.Kind switch
        {
            PdfOperationKind.Merge => new MergePdfRequest(files.Select(store.ToSource).ToArray(), output),
            PdfOperationKind.ImagesToPdf => new ImagesToPdfRequest(files.Select(store.ToSource).ToArray(), output),
            PdfOperationKind.Split => new SplitPdfRequest(
                source,
                Parse(p.SplitMode, PdfSplitMode.EveryPage),
                p.PagesPerPart,
                Optional(p.PageRanges),
                output,
                p.BookmarkLevel),
            PdfOperationKind.Extract => new ExtractPdfRequest(source, Required(p.PageRanges, "页面范围"), output),
            PdfOperationKind.Delete => new DeletePdfRequest(source, Required(p.PageRanges, "页面范围"), output),
            PdfOperationKind.Rotate => new RotatePdfRequest(
                source,
                Optional(p.PageRanges),
                p.RotationAngle,
                PdfRotationMode.Fixed,
                output),
            PdfOperationKind.Reorder => new ReorderPdfRequest(source, Required(p.PageOrder, "新的页面顺序"), output),
            PdfOperationKind.Optimize => new OptimizePdfRequest(
                source,
                Parse(p.OptimizationLevel, PdfOptimizationLevel.Balanced),
                output),
            PdfOperationKind.Compress => new CompressPdfRequest(
                source,
                Parse(p.CompressionMode, PdfCompressionMode.RebuildPages),
                p.TargetDpi,
                p.JpegQuality,
                p.PreferGrayscale,
                output),
            PdfOperationKind.ExtractText => new ExtractTextPdfRequest(
                source,
                Optional(p.PageRanges),
                output,
                output as IPdfOcrCheckpointStore),
            PdfOperationKind.PdfToImage => new PdfToImageRequest(
                source,
                Optional(p.PageRanges),
                p.ImageDpi,
                Parse(p.ImageFormat, PdfImageExportFormat.Png),
                output),
            PdfOperationKind.ExtractImages => new ExtractImagesRequest(source, Optional(p.PageRanges), output),
            PdfOperationKind.Crop => new CropPdfRequest(
                source,
                Optional(p.PageRanges),
                Parse(p.CropMode, PdfCropMode.Insets),
                p.CropLeft,
                p.CropBottom,
                p.CropRight,
                p.CropTop,
                Parse(p.CropUnit, PdfCropUnit.Millimeters),
                output),
            PdfOperationKind.Redact => new RedactPdfRequest(
                source,
                Optional(p.PageRanges),
                Required(p.RedactionPatterns, "要涂黑的关键词或正则"),
                Parse(p.RedactionMode, PdfRedactionMode.Literal),
                p.RedactionMatchCase,
                output),
            PdfOperationKind.Watermark => BuildWatermark(source, p, output),
            PdfOperationKind.Encrypt => new EncryptPdfRequest(
                source,
                Required(p.UserPassword, "打开密码"),
                Optional(p.OwnerPassword),
                output),
            PdfOperationKind.Decrypt => new DecryptPdfRequest(source, Required(p.OwnerPassword, "所有者密码"), output),
            PdfOperationKind.UpdateMetadata => new UpdateMetadataPdfRequest(
                source,
                Optional(p.Title),
                Optional(p.Author),
                Optional(p.Subject),
                Optional(p.Keywords),
                output),
            PdfOperationKind.FillForm => new FillFormPdfRequest(
                source,
                ParseFormValues(p.FormValuesJson),
                p.FormFlatten,
                output),
            PdfOperationKind.EditBookmarks => new EditBookmarksPdfRequest(
                source,
                Parse(p.BookmarkMode, PdfBookmarkEditMode.RebuildFromHeadings),
                ParseBookmarks(p.BookmarkEntriesJson),
                output),
            PdfOperationKind.VerifySignatures => new VerifySignaturesPdfRequest(source, output),
            PdfOperationKind.SignPdf => BuildSign(source, p, output),
            _ when WebTools.IsConversion(ticket.Kind) => new DocumentToPdfRequest(
                ticket.Kind,
                source,
                Path.GetDirectoryName(files[0].Path),
                output),
            _ => throw new NotSupportedException($"Web 版暂不支持这个操作：{ticket.Kind}。")
        };
    }

    private WatermarkPdfRequest BuildWatermark(IPdfSource source, JobParameters p, IPdfOutputTarget output)
    {
        var kind = Parse(p.WatermarkKind, PdfWatermarkKind.Text);
        IPdfSource? image = null;
        if (kind == PdfWatermarkKind.Image)
        {
            var upload = string.IsNullOrWhiteSpace(p.WatermarkImageUploadId)
                ? null
                : store.Find(p.WatermarkImageUploadId);
            image = upload is null
                ? throw new ArgumentException("图片水印需要先选择一张图片。")
                : store.ToSource(upload);
        }

        return new WatermarkPdfRequest(
            source,
            kind,
            Optional(p.WatermarkText),
            image,
            Optional(p.PageRanges),
            p.WatermarkOpacity,
            p.WatermarkRotation,
            p.WatermarkFontSize,
            null,
            null,
            Parse(p.WatermarkLayout, PdfWatermarkLayout.Diagonal),
            Parse(p.WatermarkColor, PdfWatermarkColor.Gray),
            p.WatermarkBehindContent,
            output);
    }

    private SignPdfRequest BuildSign(IPdfSource source, JobParameters p, IPdfOutputTarget output)
    {
        var pfx = string.IsNullOrWhiteSpace(p.PfxUploadId) ? null : store.Find(p.PfxUploadId);
        if (pfx is null)
        {
            throw new ArgumentException("签名需要先上传 PKCS#12 证书（.pfx / .p12）。");
        }

        var seal = string.IsNullOrWhiteSpace(p.SealImageUploadId) ? null : store.Find(p.SealImageUploadId);
        return new SignPdfRequest(
            source,
            pfx.Path,
            p.PfxPassword,
            Optional(p.SignatureText),
            null,
            p.SignatureVisible,
            Parse(p.SignatureCorner, PdfSignatureCorner.BottomRight),
            p.SignaturePage,
            p.SignatureWidthMm,
            p.SignatureHeightMm,
            Optional(p.SignatureText),
            seal?.Path,
            output);
    }

    private static Dictionary<string, string> ParseFormValues(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
        }
        catch (JsonException exception)
        {
            throw new ArgumentException($"表单值需要是 JSON 对象，例如 {{\"Name\": \"张三\"}}。{exception.Message}");
        }
    }

    private static List<PdfBookmarkEntry> ParseBookmarks(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var entries = JsonSerializer.Deserialize<List<BookmarkDto>>(
                json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            return entries
                .Select(entry => new PdfBookmarkEntry(entry.Title ?? string.Empty, entry.Level, entry.Page))
                .ToList();
        }
        catch (JsonException exception)
        {
            throw new ArgumentException(
                "书签需要是 JSON 数组，例如 [{\"title\":\"第一章\",\"level\":1,\"page\":1}]。" + exception.Message);
        }
    }

    /// <summary>书签 JSON 的线上形状：page 对应 PdfBookmarkEntry.PageNumber。</summary>
    private sealed class BookmarkDto
    {
        public string? Title { get; set; }

        public int Level { get; set; }

        public int Page { get; set; }
    }

    private static T Parse<T>(string? value, T fallback) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var parsed) ? parsed : fallback;

    private static string Required(string? value, string name) =>
        string.IsNullOrWhiteSpace(value) ? throw new ArgumentException($"请填写{name}。") : value.Trim();

    /// <summary>Blank means "all pages" (or "keep the current value") for the handlers.</summary>
    private static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
