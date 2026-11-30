using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Images.Skia;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using SkiaSharp;
using Xunit;

namespace AvaPDF.Tests;

public sealed class CompressPdfTests
{
    [Fact]
    public async Task Rebuilding_pages_shrinks_a_scan_and_keeps_the_page_geometry()
    {
        var source = CreateImageOnlyPdf(dpi: 300);
        var output = new MemoryOutputTarget();

        var result = await CompressAsync(source, PdfCompressionMode.RebuildPages, targetDpi: 150, output: output);

        var compressed = output.Files[result.OutputFiles[0]];
        Assert.True(compressed.Length < source.Length, $"{source.Length} → {compressed.Length}");

        var read = PdfDocument.Load(compressed).Read();
        Assert.Equal(1, read.PageCount);
        Assert.Equal(612, read.Pages[0].Width, 1);
        Assert.Equal(792, read.Pages[0].Height, 1);
        // 重建后的页面是图片，不再有文字层——这是该模式的既定代价。
        Assert.Empty(read.Pages[0].TextBlocks);
        Assert.Contains("图片版", result.Message);
    }

    [Fact]
    public async Task Replacing_images_shrinks_the_file_and_keeps_the_text_layer()
    {
        var source = CreateImageAndTextPdf(dpi: 300);
        var output = new MemoryOutputTarget();

        var result = await CompressAsync(source, PdfCompressionMode.ReplaceImages, targetDpi: 150, output: output);

        var compressed = output.Files[result.OutputFiles[0]];
        Assert.True(compressed.Length < source.Length, $"{source.Length} → {compressed.Length}");

        var read = PdfDocument.Load(compressed).Read();
        Assert.Equal(1, read.PageCount);
        Assert.Contains("Body text on the page", read.Pages[0].TextBlocks.Select(block => block.Text));
        Assert.Contains("已重新编码", result.Message);
    }

    [Fact]
    public async Task Replacing_images_on_an_already_small_image_keeps_the_original()
    {
        // 图片本身只有 72 DPI，重采样无意义：结果不会更小，于是原样保留。
        var source = CreateImageOnlyPdf(dpi: 72);
        var output = new MemoryOutputTarget();

        var result = await CompressAsync(source, PdfCompressionMode.ReplaceImages, targetDpi: 150, output: output);

        var returned = output.Files[result.OutputFiles[0]];
        Assert.Equal(source.Length, returned.Length);
        Assert.Contains("保留原始内容", result.Message);
    }

    [Fact]
    public async Task Rebuilding_covers_every_page_of_a_multi_page_document()
    {
        // 4 页图像文档：确保分批渲染与逐页尺寸映射都不会漏页或串页。
        var jpeg = CreateScanJpeg(dpi: 150);
        var source = PdfDocument.Create(pdf =>
        {
            for (var page = 0; page < 4; page++)
            {
                pdf.Page(builder => builder
                    .Size(612, 792)
                    .Margin(0)
                    .Content(content => content.Image(jpeg, 612, 792)));
            }
        }).ToBytes();
        var output = new MemoryOutputTarget();

        var result = await CompressAsync(source, PdfCompressionMode.RebuildPages, targetDpi: 72, output: output);

        var read = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read();
        Assert.Equal(4, read.PageCount);
        Assert.All(read.Pages, page => Assert.Equal(612, page.Width, 1));
        Assert.Contains("4 页", result.Message);
    }

    [Theory]
    [InlineData(10, 80)]
    [InlineData(900, 80)]
    [InlineData(150, 5)]
    [InlineData(150, 100)]
    public async Task Out_of_range_settings_are_rejected(int dpi, int quality)
    {
        var request = new CompressPdfRequest(
            Source("source.pdf", CreateImageOnlyPdf(dpi: 300)),
            PdfCompressionMode.RebuildPages,
            dpi,
            quality,
            true,
            new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new CompressPdfHandler(new SkiaPdfImageEncoder()).HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task A_host_without_an_encoder_fails_with_a_clear_message()
    {
        var request = new CompressPdfRequest(
            Source("source.pdf", CreateImageOnlyPdf(dpi: 300)),
            PdfCompressionMode.RebuildPages,
            150,
            80,
            true,
            new MemoryOutputTarget());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new CompressPdfHandler().HandleAsync(request, null, CancellationToken.None));

        Assert.Contains("图片编码器", exception.Message);
    }

    private static async Task<PdfOperationResult> CompressAsync(
        byte[] source,
        PdfCompressionMode mode,
        int targetDpi,
        MemoryOutputTarget output)
    {
        var request = new CompressPdfRequest(
            Source("scan.pdf", source),
            mode,
            targetDpi,
            80,
            true,
            output);
        return await new CompressPdfHandler(new SkiaPdfImageEncoder())
            .HandleAsync(request, null, CancellationToken.None);
    }

    /// <summary>300 DPI rendered page pasted full-bleed as a JPEG image: the shape of a scanned page.</summary>
    private static byte[] CreateImageOnlyPdf(int dpi)
    {
        var jpeg = CreateScanJpeg(dpi);
        return PdfDocument.Create(pdf => pdf.Page(page => page
            .Size(612, 792)
            .Margin(0)
            .Content(content => content.Image(jpeg, 612, 792)))).ToBytes();
    }

    private static byte[] CreateImageAndTextPdf(int dpi)
    {
        var jpeg = CreateScanJpeg(dpi);
        return PdfDocument.Create(pdf => pdf.Page(page => page
            .Size(612, 792)
            .Content(content =>
            {
                content.Paragraph(paragraph => paragraph.Text("Body text on the page"));
                content.Image(jpeg, 400, 260);
            }))).ToBytes();
    }

    private static byte[] CreateScanJpeg(int dpi)
    {
        var width = (int)Math.Round(8.5d * dpi, MidpointRounding.AwayFromZero);
        var height = (int)Math.Round(11d * dpi, MidpointRounding.AwayFromZero);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var font = new SKFont(SKTypeface.Default, Math.Max(8, dpi / 6f));
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            for (var line = 0; line < 20; line++)
            {
                canvas.DrawText(
                    $"Scanned document line {line + 1} with enough words to look like real body text",
                    40,
                    60 + (line * font.Size * 1.6f),
                    SKTextAlign.Left,
                    font,
                    paint);
            }
        }

        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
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
