using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class BookmarkPdfTests
{
    [Fact]
    public async Task The_inspector_flattens_the_outline_with_levels()
    {
        var outline = await new PdfBookmarkInspector().InspectAsync(Source("doc.pdf", CreatePdf()), CancellationToken.None);

        Assert.Equal(
            [("Part A", 1, 1), ("Section A.1", 2, 2)],
            outline.Entries.Select(entry => (entry.Title, entry.Level, entry.PageNumber)).ToArray());
    }

    [Fact]
    public async Task Replacing_bookmarks_writes_the_supplied_outline()
    {
        var output = new MemoryOutputTarget();
        var request = new EditBookmarksPdfRequest(
            Source("doc.pdf", CreatePdf()),
            PdfBookmarkEditMode.Replace,
            [
                new PdfBookmarkEntry("Chapter 1", 1, 1),
                new PdfBookmarkEntry("Chapter 2", 1, 2),
                new PdfBookmarkEntry("Chapter 2.1", 2, 2)
            ],
            output);

        var result = await new EditBookmarksPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var outline = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read().Outlines;
        Assert.Equal(["Chapter 1", "Chapter 2"], outline.Select(item => item.Title).ToArray());
        Assert.Equal(["Chapter 2.1"], outline[1].Children.Select(item => item.Title).ToArray());
        Assert.Contains("已写入 3 条书签", result.Message);
    }

    [Fact]
    public async Task A_level_jump_attaches_the_entry_to_the_nearest_smaller_level()
    {
        var output = new MemoryOutputTarget();
        var request = new EditBookmarksPdfRequest(
            Source("doc.pdf", CreatePdf()),
            PdfBookmarkEditMode.Replace,
            [
                new PdfBookmarkEntry("Root", 1, 1),
                new PdfBookmarkEntry("Deep", 3, 2)
            ],
            output);

        var result = await new EditBookmarksPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var outline = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read().Outlines;
        var root = Assert.Single(outline);
        Assert.Equal("Deep", Assert.Single(root.Children).Title);
    }

    [Fact]
    public async Task Removing_all_bookmarks_leaves_an_empty_outline()
    {
        var output = new MemoryOutputTarget();
        var request = new EditBookmarksPdfRequest(Source("doc.pdf", CreatePdf()), PdfBookmarkEditMode.RemoveAll, [], output);

        var result = await new EditBookmarksPdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Empty(PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read().Outlines);
        Assert.Contains("已删除全部书签", result.Message);
    }

    [Fact]
    public async Task Rebuilding_from_headings_creates_bookmarks_from_titles()
    {
        var headingPdf = PdfDocument.Create(pdf =>
        {
            pdf.Page(page => page.Content(content => { content.Heading(1, "Chapter One"); content.Paragraph(p => p.Text("Body")); }));
            pdf.Page(page => page.Content(content => { content.Heading(1, "Chapter Two"); content.Paragraph(p => p.Text("More")); }));
        }).ToBytes();
        var output = new MemoryOutputTarget();
        var request = new EditBookmarksPdfRequest(Source("doc.pdf", headingPdf), PdfBookmarkEditMode.RebuildFromHeadings, [], output);

        var result = await new EditBookmarksPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var outline = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read().Outlines;
        Assert.Equal(["Chapter One", "Chapter Two"], outline.Select(item => item.Title).ToArray());
        Assert.Contains("重建 2 条书签", result.Message);
    }

    [Fact]
    public async Task Replacing_without_entries_is_rejected()
    {
        var request = new EditBookmarksPdfRequest(Source("doc.pdf", CreatePdf()), PdfBookmarkEditMode.Replace, [], new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new EditBookmarksPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task The_first_entry_must_be_level_one()
    {
        var request = new EditBookmarksPdfRequest(
            Source("doc.pdf", CreatePdf()),
            PdfBookmarkEditMode.Replace,
            [new PdfBookmarkEntry("Nested", 2, 1)],
            new MemoryOutputTarget());

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            new EditBookmarksPdfHandler().HandleAsync(request, null, CancellationToken.None));

        Assert.Contains("第一条书签必须是第 1 级", exception.Message);
    }

    [Fact]
    public async Task Page_numbers_beyond_the_document_are_rejected()
    {
        var request = new EditBookmarksPdfRequest(
            Source("doc.pdf", CreatePdf()),
            PdfBookmarkEditMode.Replace,
            [new PdfBookmarkEntry("Too far", 1, 99)],
            new MemoryOutputTarget());

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            new EditBookmarksPdfHandler().HandleAsync(request, null, CancellationToken.None));

        Assert.Contains("页码需在 1 到 2 之间", exception.Message);
    }

    [Fact]
    public async Task Empty_titles_are_rejected()
    {
        var request = new EditBookmarksPdfRequest(
            Source("doc.pdf", CreatePdf()),
            PdfBookmarkEditMode.Replace,
            [new PdfBookmarkEntry("  ", 1, 1)],
            new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new EditBookmarksPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    /// <summary>Two pages with an existing two-level outline: Part A (page 1) → Section A.1 (page 2).</summary>
    private static byte[] CreatePdf()
    {
        var basePdf = PdfDocument.Create(pdf =>
        {
            for (var page = 1; page <= 2; page++)
            {
                pdf.Page(builder => builder.Content(content => content.Paragraph(paragraph => paragraph.Text($"Page {page}"))));
            }
        }).ToBytes();

        return PdfDocument.Load(basePdf).Bookmarks.Edit(session =>
        {
            var part = session.Add("Part A", 1, null, null, true);
            session.Add("Section A.1", 2, part.Id, null, true);
        }).ToBytes();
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
