using System.Text;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class PdfHandlerTests
{
    [Fact]
    public async Task Merge_combines_documents_in_input_order()
    {
        var output = new MemoryOutputTarget();
        var handler = new MergePdfHandler();
        var request = new MergePdfRequest(
            [Source("first.pdf", CreatePdf("Alpha")), Source("second.pdf", CreatePdf("Beta"))],
            output);

        var result = await handler.HandleAsync(request, null, CancellationToken.None);

        var merged = Read(output.Files[result.OutputFiles[0]]);
        Assert.Equal(2, merged.PageCount);
        Assert.Contains("Alpha", merged.Pages[0].TextBlocks.Select(block => block.Text).Single());
        Assert.Contains("Beta", merged.Pages[1].TextBlocks.Select(block => block.Text).Single());
    }

    [Fact]
    public async Task Split_creates_one_pdf_per_page()
    {
        var output = new MemoryOutputTarget();
        var request = new SplitPdfRequest(
            Source("source.pdf", CreatePdf("One", "Two", "Three")),
            PdfSplitMode.EveryPage,
            1,
            null,
            output);

        var result = await new SplitPdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal(3, result.OutputFiles.Count);
        Assert.All(result.OutputFiles, file => Assert.Equal(1, Read(output.Files[file]).PageCount));
    }

    [Fact]
    public async Task Extract_returns_only_selected_pages()
    {
        var output = new MemoryOutputTarget();
        var request = new ExtractPdfRequest(
            Source("source.pdf", CreatePdf("One", "Two", "Three")),
            "3,1",
            output);

        var result = await new ExtractPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var extracted = Read(output.Files[result.OutputFiles[0]]);
        Assert.Equal(2, extracted.PageCount);
        Assert.Equal("Three", extracted.Pages[0].TextBlocks.Single().Text);
        Assert.Equal("One", extracted.Pages[1].TextBlocks.Single().Text);
    }

    [Fact]
    public async Task Delete_rejects_deleting_every_page()
    {
        var request = new DeletePdfRequest(
            Source("source.pdf", CreatePdf("One", "Two")),
            "1-2",
            new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new DeletePdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task Reorder_applies_the_requested_page_order()
    {
        var output = new MemoryOutputTarget();
        var request = new ReorderPdfRequest(
            Source("source.pdf", CreatePdf("One", "Two", "Three")),
            "3,1-2",
            output);

        var result = await new ReorderPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var reordered = Read(output.Files[result.OutputFiles[0]]);
        Assert.Equal(
            ["Three", "One", "Two"],
            reordered.Pages.Select(page => page.TextBlocks.Single().Text).ToArray());
    }

    [Fact]
    public async Task ExtractText_writes_utf8_text_file()
    {
        var output = new MemoryOutputTarget();
        var request = new ExtractTextPdfRequest(
            Source("source.pdf", CreatePdf("Alpha", "Beta")),
            "2",
            output);

        var result = await new ExtractTextPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var text = Encoding.UTF8.GetString(output.Files[result.OutputFiles[0]]);
        Assert.Contains("第 2 页", text);
        Assert.Contains("Beta", text);
        Assert.DoesNotContain("Alpha", text);
    }

    [Fact]
    public async Task Delete_keeps_unselected_pages()
    {
        var output = new MemoryOutputTarget();
        var request = new DeletePdfRequest(
            Source("source.pdf", CreatePdf("One", "Two", "Three")),
            "2",
            output);

        var result = await new DeletePdfHandler().HandleAsync(request, null, CancellationToken.None);

        var deleted = Read(output.Files[result.OutputFiles[0]]);
        Assert.Equal(["One", "Three"], deleted.Pages.Select(page => page.TextBlocks.Single().Text).ToArray());
    }

    [Fact]
    public async Task Rotate_changes_selected_page_rotation()
    {
        var output = new MemoryOutputTarget();
        var request = new RotatePdfRequest(
            Source("source.pdf", CreatePdf("One", "Two")),
            "2",
            90,
            PdfRotationMode.Fixed,
            output);

        var result = await new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None);

        var rotated = Read(output.Files[result.OutputFiles[0]]);
        Assert.Equal(0, rotated.Pages[0].RotationDegrees);
        Assert.Equal(90, rotated.Pages[1].RotationDegrees);
    }

    [Fact]
    public async Task Optimize_returns_a_readable_pdf()
    {
        var output = new MemoryOutputTarget();
        var request = new OptimizePdfRequest(
            Source("source.pdf", CreatePdf("One", "Two")),
            PdfOptimizationLevel.Balanced,
            output);

        var result = await new OptimizePdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal(2, Read(output.Files[result.OutputFiles[0]]).PageCount);
    }

    [Fact]
    public async Task ImagesToPdf_creates_one_page_per_image()
    {
        var output = new MemoryOutputTarget();
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        var request = new ImagesToPdfRequest(
            [Source("one.png", png), Source("two.png", png)],
            output);

        var result = await new ImagesToPdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal(2, Read(output.Files[result.OutputFiles[0]]).PageCount);
    }

    [Fact]
    public async Task Rotate_auto_fixes_only_the_pages_that_are_sideways()
    {
        var output = new MemoryOutputTarget();
        var request = new RotatePdfRequest(
            Source("source.pdf", CreateMixedPdf()),
            null,
            90,
            PdfRotationMode.Auto,
            output);

        var result = await new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal([0, 90], Rotations(output.Files[result.OutputFiles[0]]));
        Assert.Contains("顺时针 90°", result.Message);
        Assert.Contains("第 2 页", result.Message);
    }

    [Fact]
    public async Task Rotate_auto_leaves_upright_pages_untouched()
    {
        var output = new MemoryOutputTarget();
        var request = new RotatePdfRequest(
            Source("source.pdf", CreateMultiLinePdf()),
            null,
            90,
            PdfRotationMode.Auto,
            output);

        var result = await new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal([0], Rotations(output.Files[result.OutputFiles[0]]));
        Assert.Contains("方向正常", result.Message);
    }

    [Fact]
    public async Task Rotate_auto_reports_pages_without_a_text_layer()
    {
        var output = new MemoryOutputTarget();
        var request = new RotatePdfRequest(
            Source("source.pdf", CreatePdf(" ")),
            null,
            90,
            PdfRotationMode.Auto,
            output);

        var result = await new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal([0], Rotations(output.Files[result.OutputFiles[0]]));
        Assert.Contains("无法判断", result.Message);
        Assert.Contains("第 1 页", result.Message);
    }

    [Fact]
    public async Task Rotate_auto_clears_a_stale_page_rotation()
    {
        // 内容本身是正的，但页面带着 90° 的 /Rotate，阅读器里看就是躺着的。
        var stale = PdfDocument.Load(CreateMultiLinePdf()).Pages.RotateBy(90, [1]).ToBytes();
        var output = new MemoryOutputTarget();
        var request = new RotatePdfRequest(
            Source("source.pdf", stale),
            null,
            90,
            PdfRotationMode.Auto,
            output);

        var result = await new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal([0], Rotations(output.Files[result.OutputFiles[0]]));
        Assert.Contains("逆时针 90°", result.Message);
    }

    [Fact]
    public async Task Rotate_auto_only_inspects_the_selected_pages()
    {
        var output = new MemoryOutputTarget();
        var request = new RotatePdfRequest(
            Source("source.pdf", CreateMixedPdf()),
            "1",
            90,
            PdfRotationMode.Auto,
            output);

        var result = await new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal([0, 0], Rotations(output.Files[result.OutputFiles[0]]));
        Assert.DoesNotContain("第 2 页", result.Message);
    }

    [Fact]
    public async Task Rotate_selected_applies_only_the_chosen_pages()
    {
        var output = new MemoryOutputTarget();
        var request = new RotatePdfRequest(
            Source("source.pdf", CreatePdf("One", "Two", "Three")),
            null,
            90,
            PdfRotationMode.Selected,
            output,
            [new PdfPageRotation(1, 90), new PdfPageRotation(3, 270)]);

        var result = await new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Equal([90, 0, 270], Rotations(output.Files[result.OutputFiles[0]]));
        Assert.Contains("已旋转 2 页", result.Message);
    }

    [Fact]
    public async Task Rotate_selected_rejects_pages_outside_the_requested_range()
    {
        var request = new RotatePdfRequest(
            Source("source.pdf", CreatePdf("One", "Two")),
            "1",
            90,
            PdfRotationMode.Selected,
            new MemoryOutputTarget(),
            [new PdfPageRotation(2, 90)]);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task Rotate_selected_rejects_a_turn_that_is_not_a_quarter_rotation()
    {
        var request = new RotatePdfRequest(
            Source("source.pdf", CreatePdf("One")),
            null,
            90,
            PdfRotationMode.Selected,
            new MemoryOutputTarget(),
            [new PdfPageRotation(1, 45)]);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task Rotate_selected_requires_at_least_one_page()
    {
        var request = new RotatePdfRequest(
            Source("source.pdf", CreatePdf("One")),
            null,
            90,
            PdfRotationMode.Selected,
            new MemoryOutputTarget(),
            []);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new RotatePdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    private static IPdfSource Source(string name, byte[] bytes) =>
        new DelegatePdfSource(name, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

    private static byte[] CreatePdf(params string[] pageTexts)
    {
        var document = PdfDocument.Create(pdf =>
        {
            foreach (var text in pageTexts)
            {
                pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(text))));
            }
        });
        return document.ToBytes();
    }

    private static PdfDocumentReadResult Read(byte[] bytes) => PdfDocument.Load(bytes).Read();

    private static int[] Rotations(byte[] bytes) => Read(bytes)
        .Pages.Select(page => ((page.RotationDegrees % 360) + 360) % 360)
        .ToArray();

    /// <summary>页面 1 是正常正文，页面 2 只有一段旋转 90° 的文字（模拟扫歪的一页）。</summary>
    private static byte[] CreateMixedPdf()
    {
        var basePdf = PdfDocument.Create(pdf =>
        {
            pdf.Page(page => page.Content(content =>
            {
                content.Paragraph(paragraph => paragraph.Text("First paragraph line"));
                content.Paragraph(paragraph => paragraph.Text("Second paragraph line"));
                content.Paragraph(paragraph => paragraph.Text("Third paragraph line"));
            }));
            pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(" "))));
        }).ToBytes();

        return PdfDocument.Load(basePdf)
            .Stamp.Content(
                (canvas, context) => canvas.TextBox(
                    "Sideways line one\nSideways line two\nSideways line three",
                    40,
                    200,
                    480,
                    320,
                    new PdfCanvasTextBoxStyle { FontSize = 20, BorderWidth = 0 },
                    90),
                new PdfCanvasStampOptions { TargetPages = PdfPageSelector.Parse("2") })
            .ToBytes();
    }

    private static byte[] CreateMultiLinePdf() => PdfDocument.Create(pdf => pdf.Page(page => page.Content(content =>
    {
        content.Paragraph(paragraph => paragraph.Text("First paragraph line"));
        content.Paragraph(paragraph => paragraph.Text("Second paragraph line"));
        content.Paragraph(paragraph => paragraph.Text("Third paragraph line"));
    }))).ToBytes();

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
