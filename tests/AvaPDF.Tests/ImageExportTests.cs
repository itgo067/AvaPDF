using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Images.Skia;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using SkiaSharp;
using Xunit;

namespace AvaPDF.Tests;

public sealed class ImageExportTests
{
    [Fact]
    public async Task Exporting_pages_writes_one_png_per_page()
    {
        var output = new MemoryOutputTarget();
        var request = new PdfToImageRequest(
            Source("report.pdf", CreateTextPdf("One", "Two")),
            null,
            150,
            PdfImageExportFormat.Png,
            output);

        var result = await new PdfToImageHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal(2, result.OutputFiles.Count);
        Assert.Equal(["report-page-001.png", "report-page-002.png"], result.OutputFiles);
        Assert.All(output.Files.Values, bytes => Assert.Equal([0x89, 0x50, 0x4E, 0x47], bytes[..4]));
        Assert.Contains("PNG", result.Message);
        Assert.Contains("150 DPI", result.Message);
    }

    [Fact]
    public async Task Exporting_pages_honours_the_page_range()
    {
        var output = new MemoryOutputTarget();
        var request = new PdfToImageRequest(
            Source("report.pdf", CreateTextPdf("One", "Two", "Three")),
            "3",
            72,
            PdfImageExportFormat.Png,
            output);

        var result = await new PdfToImageHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal(["report-page-003.png"], result.OutputFiles);
    }

    [Fact]
    public async Task Jpeg_export_uses_the_image_encoder()
    {
        var output = new MemoryOutputTarget();
        var request = new PdfToImageRequest(
            Source("report.pdf", CreateTextPdf("One")),
            null,
            100,
            PdfImageExportFormat.Jpeg,
            output);

        var result = await new PdfToImageHandler(new SkiaPdfImageEncoder())
            .HandleAsync(request, null, CancellationToken.None);

        var bytes = output.Files[result.OutputFiles[0]];
        Assert.EndsWith(".jpg", result.OutputFiles[0]);
        Assert.Equal([0xFF, 0xD8], bytes[..2]);
    }

    [Fact]
    public async Task Jpeg_export_without_an_encoder_fails_with_a_clear_message()
    {
        var request = new PdfToImageRequest(
            Source("report.pdf", CreateTextPdf("One")),
            null,
            100,
            PdfImageExportFormat.Jpeg,
            new MemoryOutputTarget());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new PdfToImageHandler().HandleAsync(request, null, CancellationToken.None));

        Assert.Contains("图片编码器", exception.Message);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(900)]
    public async Task Exporting_pages_rejects_out_of_range_dpi(int dpi)
    {
        var request = new PdfToImageRequest(
            Source("report.pdf", CreateTextPdf("One")),
            null,
            dpi,
            PdfImageExportFormat.Png,
            new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new PdfToImageHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task Extracting_images_writes_each_embedded_image_once()
    {
        // 同一张图放在两页上：只应导出一份。
        var jpeg = CreateJpeg(400, 300);
        var pdf = PdfDocument.Create(document =>
        {
            for (var page = 0; page < 2; page++)
            {
                document.Page(builder => builder
                    .Size(612, 792)
                    .Content(content =>
                    {
                        content.Paragraph(paragraph => paragraph.Text($"Page {page + 1}"));
                        content.Image(jpeg, 200, 150);
                    }));
            }
        }).ToBytes();

        var output = new MemoryOutputTarget();
        var result = await new ExtractImagesHandler()
            .HandleAsync(new ExtractImagesRequest(Source("album.pdf", pdf), null, output), null, CancellationToken.None);

        var file = Assert.Single(result.OutputFiles);
        Assert.Equal("album-p001-01.jpg", file);
        Assert.Equal([0xFF, 0xD8], output.Files[file][..2]);
        Assert.Contains("已导出 1 张图片", result.Message);
    }

    [Fact]
    public async Task Extracting_images_keeps_the_source_format()
    {
        var pdf = PdfDocument.Create(document => document.Page(builder => builder
            .Size(612, 792)
            .Content(content =>
            {
                content.Paragraph(paragraph => paragraph.Text("Body"));
                content.Image(CreateJpeg(320, 240), 160, 120);
            }))).ToBytes();

        var output = new MemoryOutputTarget();
        var result = await new ExtractImagesHandler()
            .HandleAsync(new ExtractImagesRequest(Source("mixed.pdf", pdf), null, output), null, CancellationToken.None);

        Assert.Single(result.OutputFiles);
        Assert.EndsWith(".jpg", result.OutputFiles[0]);
    }

    [Fact]
    public async Task Extracting_images_from_a_page_range_skips_the_rest()
    {
        var jpeg = CreateJpeg(300, 200);
        var pdf = PdfDocument.Create(document =>
        {
            for (var page = 0; page < 2; page++)
            {
                document.Page(builder => builder
                    .Size(612, 792)
                    .Content(content => content.Image(jpeg, 200, 150)));
            }
        }).ToBytes();
        var output = new MemoryOutputTarget();
        var result = await new ExtractImagesHandler()
            .HandleAsync(new ExtractImagesRequest(Source("album.pdf", pdf), "2", output), null, CancellationToken.None);

        var file = Assert.Single(result.OutputFiles);
        Assert.StartsWith("album-p002-", file);
    }

    [Fact]
    public async Task Extracting_images_from_a_text_only_document_reports_nothing_found()
    {
        var output = new MemoryOutputTarget();
        var result = await new ExtractImagesHandler()
            .HandleAsync(
                new ExtractImagesRequest(Source("text.pdf", CreateTextPdf("Only text")), null, output),
                null,
                CancellationToken.None);

        Assert.Empty(result.OutputFiles);
        Assert.Contains("没有内嵌图片", result.Message);
    }

    private static byte[] CreateTextPdf(params string[] pageTexts) => PdfDocument.Create(pdf =>
    {
        foreach (var text in pageTexts)
        {
            pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(text))));
        }
    }).ToBytes();

    private static byte[] CreateJpeg(int width, int height)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.LightYellow);
            using var paint = new SKPaint { Color = SKColors.DarkBlue, IsAntialias = true };
            canvas.DrawCircle(width / 2f, height / 2f, Math.Min(width, height) / 3f, paint);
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
