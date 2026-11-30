using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Images.Skia;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using SkiaSharp;
using Xunit;

namespace AvaPDF.Tests;

public sealed class PdfCompressionCoverageTests
{
    [Fact]
    public async Task A_plain_content_image_is_reported_as_compressible()
    {
        var coverage = await AnalyzeAsync(CreateImagePdf(alternativeText: null), verify: false);

        var image = Assert.Single(coverage.Images);
        Assert.True(image.Plan.ShouldCompress);
        Assert.Equal(1, coverage.CompressibleImages);
        // 未验证时不给结论，避免把"策略上可压"当成"库一定接受"。
        Assert.Null(image.Replaceable);
        Assert.False(coverage.Verified);
    }

    [Fact]
    public async Task Verification_confirms_a_plain_content_image_can_be_replaced()
    {
        var coverage = await AnalyzeAsync(CreateImagePdf(alternativeText: null), verify: true);

        var image = Assert.Single(coverage.Images);
        Assert.True(image.Replaceable);
        Assert.Equal(1, coverage.ReplaceableImages);
        Assert.Equal(0, coverage.RejectedByStructure);
        Assert.Equal(1, coverage.UsableShare, 2);
    }

    [Fact]
    public async Task Verification_catches_images_the_editor_refuses()
    {
        // 带替代文字的图片会被写进结构化内容；策略看不出这一点，只能靠真的试一次。
        var coverage = await AnalyzeAsync(CreateImagePdf("scanned page"), verify: true);

        var image = Assert.Single(coverage.Images);
        Assert.True(image.Plan.ShouldCompress);
        Assert.False(image.Replaceable);
        Assert.Equal(1, coverage.CompressibleImages);
        Assert.Equal(1, coverage.RejectedByStructure);
        Assert.Equal(0, coverage.UsableShare, 2);
    }

    [Fact]
    public async Task Low_resolution_images_are_reported_with_a_reason()
    {
        var coverage = await AnalyzeAsync(CreateImagePdf(alternativeText: null, dpi: 72), verify: false);

        var image = Assert.Single(coverage.Images);
        Assert.False(image.Plan.ShouldCompress);
        Assert.Equal(PdfImageSkipReason.AlreadyLowResolution, image.Plan.SkipReason);
        Assert.Equal(1, coverage.SkippedByReason[PdfImageSkipReason.AlreadyLowResolution]);
        Assert.Equal(0, coverage.CompressibleImages);
    }

    [Fact]
    public async Task The_same_image_referenced_twice_is_counted_once()
    {
        var jpeg = CreateJpeg(dpi: 300);
        var twoPages = PdfDocument.Create(pdf =>
        {
            for (var page = 0; page < 2; page++)
            {
                pdf.Page(builder => builder
                    .Size(612, 792)
                    .Margin(0)
                    .Content(content => content.Image(jpeg, 612, 792)));
            }
        }).ToBytes();

        var coverage = await AnalyzeAsync(twoPages, verify: false);

        Assert.Single(coverage.Images);
        Assert.Equal(1, coverage.TotalImages);
    }

    [Fact]
    public async Task A_text_only_document_has_no_images_to_report()
    {
        var textPdf = PdfDocument.Create(pdf => pdf.Page(page =>
            page.Content(content => content.Paragraph(paragraph => paragraph.Text("Body"))))).ToBytes();

        var coverage = await AnalyzeAsync(textPdf, verify: false);

        Assert.Empty(coverage.Images);
        Assert.Equal(0, coverage.TotalImages);
        Assert.Equal(0, coverage.UsableShare);
    }

    [Fact]
    public async Task The_handler_reports_why_images_were_left_alone()
    {
        // 72 DPI 的图不需要重采样，handler 会保留原文件并在消息里给出原因分布。
        var source = CreateImagePdf(alternativeText: null, dpi: 72);
        var output = new MemoryOutputTarget();
        var request = new CompressPdfRequest(
            Source("scan.pdf", source),
            PdfCompressionMode.ReplaceImages,
            150,
            80,
            true,
            output);

        var result = await new CompressPdfHandler(new SkiaPdfImageEncoder())
            .HandleAsync(request, null, CancellationToken.None);

        Assert.Contains("保持原样", result.Message);
        Assert.Contains("分辨率已达标", result.Message);
        Assert.Contains("保留原始内容", result.Message);
    }

    private static async Task<PdfCompressionCoverage> AnalyzeAsync(byte[] pdf, bool verify) =>
        await new PdfCompressionCoverageAnalyzer().AnalyzeAsync(
            Source("sample.pdf", pdf),
            150,
            verify,
            CancellationToken.None);

    private static byte[] CreateImagePdf(string? alternativeText, int dpi = 300)
    {
        var jpeg = CreateJpeg(dpi);
        return PdfDocument.Create(pdf => pdf.Page(page => page
            .Size(612, 792)
            .Margin(0)
            .Content(content =>
            {
                if (alternativeText is null)
                {
                    content.Image(jpeg, 612, 792);
                }
                else
                {
                    content.Image(jpeg, 612, 792, alternativeText);
                }
            }))).ToBytes();
    }

    private static byte[] CreateJpeg(int dpi)
    {
        var width = (int)Math.Round(8.5d * dpi, MidpointRounding.AwayFromZero);
        var height = (int)Math.Round(11d * dpi, MidpointRounding.AwayFromZero);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var font = new SKFont(SKTypeface.Default, Math.Max(8, dpi / 6f));
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            for (var line = 0; line < 18; line++)
            {
                canvas.DrawText($"Scanned line {line + 1}", 40, 60 + (line * font.Size * 1.7f), SKTextAlign.Left, font, paint);
            }
        }

        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 88);
        return encoded.ToArray();
    }

    private static IPdfSource Source(string name, byte[] bytes) =>
        new DelegatePdfSource(name, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

    private sealed class MemoryOutputTarget : IPdfOutputTarget
    {
        private readonly Dictionary<string, MemoryStream> _streams = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, byte[]> Files => _streams.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToArray(),
            StringComparer.OrdinalIgnoreCase);

        public ValueTask<Stream> OpenWriteAsync(string fileName, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stream = new MemoryStream();
            _streams[fileName] = stream;
            return ValueTask.FromResult<Stream>(stream);
        }
    }
}
