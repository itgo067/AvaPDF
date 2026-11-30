using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class WatermarkPdfTests
{
    [Fact]
    public async Task Watermark_only_changes_the_pages_in_range()
    {
        var source = CreatePdf("Page one", "Page two");
        var output = await RunAsync(source, new WatermarkOptions(PageRanges: "2"));

        var stamped = output.Files["source-watermarked.pdf"];
        Assert.Equal(2, PdfDocument.Load(stamped).Read().PageCount);

        // 第 1 页不在范围内，渲染结果应当与源文件逐字节一致；第 2 页必须发生变化。
        Assert.Equal(Render(source, 1), Render(stamped, 1));
        Assert.NotEqual(Render(source, 2), Render(stamped, 2));
    }

    [Fact]
    public async Task Watermark_tile_layout_repeats_the_text()
    {
        var source = CreatePdf("Body text");
        var output = await RunAsync(source, new WatermarkOptions(Layout: PdfWatermarkLayout.Tile, FontSize: 18));

        var text = Text(output.Files["source-watermarked.pdf"]);

        // 平铺会在同一页写入多份文字，居中布局只会写入一份。
        Assert.True(CountOccurrences(text, "内部资料") >= 3, text);
    }

    [Fact]
    public async Task Watermark_center_layout_keeps_text_extractable()
    {
        var source = CreatePdf("Body text");
        var output = await RunAsync(source, new WatermarkOptions(Layout: PdfWatermarkLayout.Center));

        var text = Text(output.Files["source-watermarked.pdf"]);

        Assert.Contains("Body text", text);
        Assert.Equal(1, CountOccurrences(text, "内部资料"));
    }

    [Fact]
    public async Task Watermark_above_body_still_keeps_source_content()
    {
        var source = CreatePdf("Body text");
        var output = await RunAsync(source, new WatermarkOptions(BehindContent: false));

        var text = Text(output.Files["source-watermarked.pdf"]);

        Assert.Contains("Body text", text);
        Assert.Contains("内部资料", text);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("")]
    public async Task Watermark_requires_text_for_text_mode(string text)
    {
        var request = BuildRequest(CreatePdf("Body"), new WatermarkOptions(Text: text), new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new WatermarkPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(1.5d)]
    public async Task Watermark_rejects_opacity_outside_zero_to_one(double opacity)
    {
        var request = BuildRequest(CreatePdf("Body"), new WatermarkOptions(Opacity: opacity), new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new WatermarkPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task Watermark_rejects_overlong_text()
    {
        var request = BuildRequest(CreatePdf("Body"), new WatermarkOptions(Text: new string('x', 81)), new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new WatermarkPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task Watermark_rejects_page_range_beyond_document()
    {
        var request = BuildRequest(CreatePdf("Body"), new WatermarkOptions(PageRanges: "5"), new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new WatermarkPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    private sealed record WatermarkOptions(
        string Text = "内部资料",
        PdfWatermarkLayout Layout = PdfWatermarkLayout.Diagonal,
        PdfWatermarkColor Color = PdfWatermarkColor.Gray,
        double Opacity = 0.35,
        double FontSize = 36,
        double Rotation = -30,
        bool BehindContent = true,
        string? PageRanges = null);

    private static async Task<MemoryOutputTarget> RunAsync(byte[] source, WatermarkOptions options)
    {
        var output = new MemoryOutputTarget();
        await new WatermarkPdfHandler().HandleAsync(
            BuildRequest(source, options, output),
            null,
            CancellationToken.None);
        return output;
    }

    private static WatermarkPdfRequest BuildRequest(byte[] source, WatermarkOptions options, IPdfOutputTarget output) =>
        new(
            Source("source.pdf", source),
            PdfWatermarkKind.Text,
            options.Text,
            null,
            options.PageRanges,
            options.Opacity,
            options.Rotation,
            options.FontSize,
            null,
            null,
            options.Layout,
            options.Color,
            options.BehindContent,
            output);

    private static IPdfSource Source(string name, byte[] bytes) =>
        new DelegatePdfSource(name, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

    private static byte[] CreatePdf(params string[] pageTexts) =>
        PdfDocument.Create(pdf =>
        {
            foreach (var text in pageTexts)
            {
                pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(text))));
            }
        }).ToBytes();

    private static byte[] Render(byte[] pdf, int pageNumber)
    {
        var page = PdfDocument.Load(pdf)
            .Render.Pages(PdfPageSelection.From([pageNumber]), new PdfPageRenderOptions { Dpi = 48 })[0];
        return page.Bytes ?? throw new InvalidOperationException($"无法渲染第 {pageNumber} 页：{page.Succeeded}");
    }

    private static string Text(byte[] pdf) => string.Join(
        '\n',
        PdfDocument.Load(pdf).Read().Pages.SelectMany(page => page.TextBlocks).Select(block => block.Text));

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = text.IndexOf(value, StringComparison.Ordinal);
        while (index >= 0)
        {
            count++;
            index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal);
        }

        return count;
    }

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
