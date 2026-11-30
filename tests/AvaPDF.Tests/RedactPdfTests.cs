using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class RedactPdfTests
{
    [Fact]
    public async Task Redacting_a_keyword_removes_it_and_self_verifies()
    {
        var output = new MemoryOutputTarget();
        var request = Request(CreatePdf("Customer SECRET-42 signed", "Other page text"), "SECRET-42", output);

        var result = await new RedactPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var read = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read();
        var text = string.Join('\n', read.Pages.SelectMany(page => page.TextBlocks).Select(block => block.Text));
        Assert.DoesNotContain("SECRET-42", text);
        Assert.Contains("Other page text", text);
        Assert.Contains("未发现残留匹配", result.Message);
    }

    [Fact]
    public async Task Redacting_multiple_patterns_separated_by_lines_or_semicolons()
    {
        var output = new MemoryOutputTarget();
        var request = Request(CreatePdf("Alice met Bob; code 7788"), "Alice\nBob；7788", output);

        var result = await new RedactPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var text = string.Join('\n', PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read()
            .Pages.SelectMany(page => page.TextBlocks).Select(block => block.Text));
        Assert.DoesNotContain("Alice", text);
        Assert.DoesNotContain("Bob", text);
        Assert.DoesNotContain("7788", text);
        Assert.Contains("3 条规则", result.Message);
    }

    [Fact]
    public async Task Redacting_with_a_regular_expression_matches_patterns()
    {
        var output = new MemoryOutputTarget();
        // 涂黑会移除命中所在的整行文字，所以另起一行确认其余内容不受影响。
        var request = Request(CreatePdf("Call 13812345678 now", "Second line stays"), "1[3-9]\\d{9}", output, PdfRedactionMode.Regex);

        var result = await new RedactPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var text = string.Join('\n', PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read()
            .Pages.SelectMany(page => page.TextBlocks).Select(block => block.Text));
        Assert.DoesNotContain("13812345678", text);
        Assert.Contains("Second line stays", text);
    }

    [Fact]
    public async Task Redacting_only_searches_the_selected_pages()
    {
        var output = new MemoryOutputTarget();
        var request = Request(CreatePdf("target here", "target there"), "target", output, pageRanges: "2");

        var result = await new RedactPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var read = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read();
        Assert.Contains("target", string.Join('\n', read.Pages[0].TextBlocks.Select(block => block.Text)));
        Assert.DoesNotContain("target", string.Join('\n', read.Pages[1].TextBlocks.Select(block => block.Text)));
    }

    [Fact]
    public async Task A_document_without_matches_produces_no_file()
    {
        var output = new MemoryOutputTarget();
        var request = Request(CreatePdf("nothing to see"), "not-present", output);

        var result = await new RedactPdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Empty(result.OutputFiles);
        Assert.Empty(output.Files);
        Assert.Contains("没有找到需要涂黑的内容", result.Message);
    }

    [Fact]
    public async Task An_invalid_regular_expression_is_reported_clearly()
    {
        var request = Request(CreatePdf("text"), "([unclosed", new MemoryOutputTarget(), PdfRedactionMode.Regex);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            new RedactPdfHandler().HandleAsync(request, null, CancellationToken.None));

        Assert.Contains("正则表达式", exception.Message);
    }

    [Fact]
    public async Task Redacting_without_patterns_is_rejected()
    {
        var request = Request(CreatePdf("text"), "   ", new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new RedactPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    private static RedactPdfRequest Request(
        byte[] pdf,
        string patterns,
        MemoryOutputTarget output,
        PdfRedactionMode mode = PdfRedactionMode.Literal,
        string? pageRanges = null) =>
        new(Source("doc.pdf", pdf), pageRanges, patterns, mode, false, output);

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
