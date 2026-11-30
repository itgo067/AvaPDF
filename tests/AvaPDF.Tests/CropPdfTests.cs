using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class CropPdfTests
{
    [Fact]
    public async Task Cropping_trims_the_visible_area_without_losing_content()
    {
        var output = new MemoryOutputTarget();
        var request = new CropPdfRequest(
            Source("report.pdf", CreatePdf("Body text")),
            null,
            PdfCropMode.Insets,
            10,
            10,
            10,
            10,
            PdfCropUnit.Millimeters,
            output);

        var result = await new CropPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var page = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read().Pages[0];
        // 10 毫米 ≈ 28.35 点，两侧共去 56.7 点。
        Assert.Equal(612 - 56.7, page.Width, 1);
        Assert.Equal(792 - 56.7, page.Height, 1);
        // 裁剪只改变可见区域：文字还在文件里。
        Assert.Contains("Body text", page.TextBlocks.Select(block => block.Text));
        Assert.Contains("裁剪", result.Message);
    }

    [Fact]
    public async Task Cropping_can_target_points_instead_of_millimetres()
    {
        var output = new MemoryOutputTarget();
        var request = new CropPdfRequest(
            Source("report.pdf", CreatePdf("Body")),
            null,
            PdfCropMode.Insets,
            36,
            18,
            36,
            18,
            PdfCropUnit.Points,
            output);

        var result = await new CropPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var page = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read().Pages[0];
        Assert.Equal(612 - 72, page.Width, 1);
        Assert.Equal(792 - 36, page.Height, 1);
    }

    [Fact]
    public async Task Cropping_only_touches_the_selected_pages()
    {
        var output = new MemoryOutputTarget();
        var request = new CropPdfRequest(
            Source("report.pdf", CreatePdf("One", "Two")),
            "2",
            PdfCropMode.Insets,
            50,
            0,
            0,
            0,
            PdfCropUnit.Points,
            output);

        var result = await new CropPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var read = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read();
        Assert.Equal(612, read.Pages[0].Width, 1);
        Assert.Equal(562, read.Pages[1].Width, 1);
    }

    [Fact]
    public async Task Reset_brings_the_full_page_back()
    {
        var cropped = PdfDocument.Load(CreatePdf("Body"))
            .Pages.ApplyAttributes([PdfPageAttributeEdit.CropMargins(72, 72, 72, 72, PdfPageSelection.From([1]))])
            .ToBytes();
        var output = new MemoryOutputTarget();
        var request = new CropPdfRequest(
            Source("report.pdf", cropped),
            null,
            PdfCropMode.Reset,
            0,
            0,
            0,
            0,
            PdfCropUnit.Points,
            output);

        var result = await new CropPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var page = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read().Pages[0];
        Assert.Equal(612, page.Width, 1);
        Assert.Equal(792, page.Height, 1);
        Assert.Contains("恢复", result.Message);
    }

    [Fact]
    public async Task Cropping_rejects_negative_insets()
    {
        var request = new CropPdfRequest(
            Source("report.pdf", CreatePdf("Body")),
            null,
            PdfCropMode.Insets,
            -1,
            0,
            0,
            0,
            PdfCropUnit.Millimeters,
            new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new CropPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task Cropping_rejects_insets_that_leave_nothing_visible()
    {
        var request = new CropPdfRequest(
            Source("report.pdf", CreatePdf("Body")),
            null,
            PdfCropMode.Insets,
            400,
            0,
            400,
            0,
            PdfCropUnit.Points,
            new MemoryOutputTarget());

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            new CropPdfHandler().HandleAsync(request, null, CancellationToken.None));

        Assert.Contains("可见区域过小", exception.Message);
    }

    [Fact]
    public async Task Cropping_without_any_inset_is_rejected()
    {
        var request = new CropPdfRequest(
            Source("report.pdf", CreatePdf("Body")),
            null,
            PdfCropMode.Insets,
            0,
            0,
            0,
            0,
            PdfCropUnit.Points,
            new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new CropPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    private static byte[] CreatePdf(params string[] pageTexts) => PdfDocument.Create(pdf =>
    {
        foreach (var text in pageTexts)
        {
            pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(text))));
        }
    }).ToBytes();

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
