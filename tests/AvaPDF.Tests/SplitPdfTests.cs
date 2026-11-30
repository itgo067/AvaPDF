using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class SplitPdfTests
{
    [Fact]
    public async Task Split_by_bookmarks_creates_one_file_per_top_level_chapter()
    {
        var output = await SplitAsync(CreateBookmarkedPdf(), PdfSplitMode.Bookmarks);

        Assert.Equal(3, output.Files.Count);
        Assert.Equal([2, 2, 2], output.Files.Values.Select(bytes => Read(bytes).PageCount).ToArray());
        Assert.Contains("Chapter 1", output.Names[0]);
        Assert.Contains("Chapter 2", output.Names[1]);
        Assert.Contains("Chapter 3", output.Names[2]);
    }

    [Fact]
    public async Task Split_by_bookmarks_keeps_nested_bookmarks_inside_their_chapter()
    {
        var output = await SplitAsync(CreateBookmarkedPdf(), PdfSplitMode.Bookmarks);

        // 第 2 章覆盖 3-4 页，其中的三级书签不应把章节切断。
        var second = Read(output.Files[output.Names[1]]);
        Assert.Equal(2, second.PageCount);
        Assert.Equal("Page 3 body", FirstText(second));
    }

    [Fact]
    public async Task Split_by_bookmarks_can_target_a_nested_level()
    {
        var output = await SplitAsync(CreateBookmarkedPdf(), PdfSplitMode.Bookmarks, level: 2);

        // 两个二级书签都在第 4 页，无法各占一份，合并成一份；前 3 页成为前置页。
        Assert.Equal(2, output.Files.Count);
        Assert.Equal([3, 3], output.Files.Values.Select(bytes => Read(bytes).PageCount).ToArray());
        Assert.Contains("前置页", output.Names[0]);
        Assert.Contains("Chapter 2.1", output.Names[1]);
    }

    [Fact]
    public async Task Split_by_bookmarks_covers_pages_before_the_first_bookmark()
    {
        var basePdf = CreateTextPdf(6);
        var bookmarked = PdfDocument.Load(basePdf).Bookmarks.Edit(session =>
            session.Add("Chapter", 3, null, null, true)).ToBytes();

        var output = await SplitAsync(bookmarked, PdfSplitMode.Bookmarks);

        Assert.Equal(2, output.Files.Count);
        Assert.Contains("前置页", output.Names[0]);
        Assert.Equal(2, Read(output.Files[output.Names[0]]).PageCount);
        Assert.Equal(4, Read(output.Files[output.Names[1]]).PageCount);
    }

    [Fact]
    public async Task Split_by_bookmarks_fails_when_the_document_has_no_bookmarks()
    {
        var request = BuildRequest(CreateTextPdf(3), PdfSplitMode.Bookmarks);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            new SplitPdfHandler().HandleAsync(request, null, CancellationToken.None));

        Assert.Contains("没有第 1 级书签", exception.Message);
    }

    [Fact]
    public async Task Split_by_bookmarks_rejects_an_invalid_level()
    {
        var request = BuildRequest(CreateBookmarkedPdf(), PdfSplitMode.Bookmarks, level: 0);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new SplitPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task Split_by_bookmarks_sanitizes_titles_for_file_names()
    {
        var bookmarked = PdfDocument.Load(CreateTextPdf(4)).Bookmarks.Edit(session =>
        {
            session.Add("A/B: \"quoted\" <part>", 1, null, null, true);
            session.Add("Second|chapter", 3, null, null, true);
        }).ToBytes();

        var output = await SplitAsync(bookmarked, PdfSplitMode.Bookmarks);

        Assert.Equal(2, output.Files.Count);
        foreach (var name in output.Names)
        {
            // '/' 在所有平台上都是非法字符，标题里的斜杠绝不能带进文件名。
            Assert.DoesNotContain('/', name);
        }

        Assert.Contains("quoted", output.Names[0]);
    }

    [Fact]
    public async Task Split_by_page_count_creates_expected_parts()
    {
        var request = new SplitPdfRequest(
            Source("source.pdf", CreateTextPdf(5)),
            PdfSplitMode.PageCount,
            2,
            null,
            new MemoryOutputTarget());

        var result = await new SplitPdfHandler().HandleAsync(request, null, CancellationToken.None);
        var output = (MemoryOutputTarget)request.Output;

        Assert.Equal(3, result.OutputFiles.Count);
        Assert.Equal([2, 2, 1], result.OutputFiles.Select(name => Read(output.Files[name]).PageCount).ToArray());
    }

    [Fact]
    public async Task Split_by_custom_ranges_creates_one_file_per_range()
    {
        var request = new SplitPdfRequest(
            Source("source.pdf", CreateTextPdf(5)),
            PdfSplitMode.CustomRanges,
            1,
            "1-2,3,4-5",
            new MemoryOutputTarget());

        var result = await new SplitPdfHandler().HandleAsync(request, null, CancellationToken.None);
        var output = (MemoryOutputTarget)request.Output;

        Assert.Equal(3, result.OutputFiles.Count);
        Assert.Equal([2, 1, 2], result.OutputFiles.Select(name => Read(output.Files[name]).PageCount).ToArray());
    }

    private static async Task<MemoryOutputTarget> SplitAsync(byte[] pdf, PdfSplitMode mode, int level = 1)
    {
        var request = BuildRequest(pdf, mode, level);
        await new SplitPdfHandler().HandleAsync(request, null, CancellationToken.None);
        var output = (MemoryOutputTarget)request.Output;
        output.Names = [.. output.Files.Keys.OrderBy(name => name, StringComparer.Ordinal)];
        return output;
    }

    private static SplitPdfRequest BuildRequest(byte[] pdf, PdfSplitMode mode, int level = 1) =>
        new(Source("source.pdf", pdf), mode, 2, null, new MemoryOutputTarget(), level);

    private static IPdfSource Source(string name, byte[] bytes) =>
        new DelegatePdfSource(name, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

    private static byte[] CreateTextPdf(int pages) => PdfDocument.Create(pdf =>
    {
        for (var page = 1; page <= pages; page++)
        {
            pdf.Page(builder => builder.Content(content => content.Paragraph(paragraph => paragraph.Text($"Page {page} body"))));
        }
    }).ToBytes();

    /// <summary>6 pages; top-level chapters on pages 1, 3 and 5, with two nested entries on page 4.</summary>
    private static byte[] CreateBookmarkedPdf() => PdfDocument.Load(CreateTextPdf(6)).Bookmarks.Edit(session =>
    {
        session.Add("Chapter 1", 1, null, null, true);
        var chapter2 = session.Add("Chapter 2", 3, null, null, true);
        session.Add("Chapter 2.1", 4, chapter2.Id, null, true);
        session.Add("Chapter 2.2", 4, chapter2.Id, null, true);
        session.Add("Chapter 3", 5, null, null, true);
    }).ToBytes();

    private static PdfDocumentReadResult Read(byte[] bytes) => PdfDocument.Load(bytes).Read();

    private static string FirstText(PdfDocumentReadResult document) =>
        document.Pages[0].TextBlocks.Select(block => block.Text).First();

    private sealed class MemoryOutputTarget : IPdfOutputTarget
    {
        private readonly Dictionary<string, MemoryStream> _streams = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, byte[]> Files => _streams.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToArray(),
            StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<string> Names { get; set; } = [];

        public ValueTask<Stream> OpenWriteAsync(string fileName, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stream = new MemoryStream();
            _streams[fileName] = stream;
            return ValueTask.FromResult<Stream>(stream);
        }
    }
}
