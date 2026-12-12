using System.Text;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Pdf.OfficeIMO.Features;
using Xunit;

namespace AvaPDF.Tests;

/// <summary>
/// Regression coverage for real-world PDFs whose Type0 font declares a predefined CMap (for
/// example UniGB-UCS2-H) but has no usable Unicode mapping. OfficeIMO refuses to guess, so the
/// tools must isolate the bad page instead of failing the whole job.
/// </summary>
public sealed class UnmappedFontTests
{
    [Fact]
    public async Task Extraction_reports_the_bad_font_and_keeps_the_other_pages()
    {
        using var workspace = new TestWorkspace();
        var source = workspace.CreateSource(BuildPdfWithUnmappedFont());
        var handler = new ExtractTextPdfHandler();

        var result = await handler.HandleAsync(
            new ExtractTextPdfRequest(source, null, workspace.Output()),
            null,
            CancellationToken.None);

        Assert.Single(result.OutputFiles);
        Assert.Contains("字体编码无法解码", result.Message);
        Assert.Contains(result.Warnings ?? [], warning => warning.Contains("UniGB-UCS2-H"));
        Assert.NotEmpty(File.ReadAllText(Path.Combine(workspace.OutputDirectory, result.OutputFiles[0])));
    }

    [Fact]
    public async Task Compression_rebuilds_a_bad_font_page_from_its_full_page_image()
    {
        using var workspace = new TestWorkspace();
        var source = workspace.CreateSource(BuildPdfWithUnmappedFont());
        var handler = new CompressPdfHandler(new FakeImageEncoder());

        var result = await handler.HandleAsync(
            new CompressPdfRequest(source, PdfCompressionMode.RebuildPages, 150, 80, false, workspace.Output()),
            null,
            CancellationToken.None);

        Assert.Single(result.OutputFiles);
        Assert.Contains("按原始整页扫描图重建", result.Message);
        Assert.True(File.Exists(Path.Combine(workspace.OutputDirectory, result.OutputFiles[0])));
    }

    private static byte[] BuildPdfWithUnmappedFont()
    {
        // A valid 1x1 JPEG; the test must not depend on a native image codec just to build the fixture.
        var jpeg = Convert.FromBase64String(
            "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/2wBDAQkJCQwLDBgNDRgyIRwhMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjL/wAARCAABAAEDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD3+iiigD//2Q==");

        var objects = new List<byte[]>();
        void Text(string body) => objects.Add(Encoding.ASCII.GetBytes(body));
        void Stream(string dictionary, byte[] payload)
        {
            using var body = new MemoryStream();
            body.Write(Encoding.ASCII.GetBytes($"<< {dictionary} /Length {payload.Length} >>\nstream\n"));
            body.Write(payload);
            body.Write(Encoding.ASCII.GetBytes("\nendstream"));
            objects.Add(body.ToArray());
        }

        Text("<< /Type /Catalog /Pages 2 0 R >>");
        Text("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Text("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << /Font << /F2 4 0 R >> /XObject << /Im1 6 0 R >> >> /Contents 5 0 R >>");
        Text("<< /Type /Font /Subtype /Type0 /BaseFont /STSong-Light /Encoding /UniGB-UCS2-H /DescendantFonts [7 0 R] >>");
        Stream(string.Empty, Encoding.ASCII.GetBytes("q 200 0 0 200 0 0 cm /Im1 Do Q\nBT /F2 12 Tf 10 10 Td <FFFF> Tj ET"));
        Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode", jpeg);
        Text("<< /Type /Font /Subtype /CIDFontType2 /BaseFont /STSong-Light /CIDSystemInfo << /Registry (Adobe) /Ordering (GB1) /Supplement 0 >> /FontDescriptor 8 0 R /DW 1000 >>");
        Text("<< /Type /FontDescriptor /FontName /STSong-Light /Flags 4 /FontBBox [0 -200 1000 800] /ItalicAngle 0 /Ascent 800 /Descent -200 /CapHeight 700 /StemV 80 >>");

        using var pdf = new MemoryStream();
        pdf.Write(Encoding.ASCII.GetBytes("%PDF-1.7\n"));
        var offsets = new List<long>(objects.Count);
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(pdf.Position);
            pdf.Write(Encoding.ASCII.GetBytes($"{index + 1} 0 obj\n"));
            pdf.Write(objects[index]);
            pdf.Write(Encoding.ASCII.GetBytes("\nendobj\n"));
        }

        var xref = pdf.Position;
        pdf.Write(Encoding.ASCII.GetBytes($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        foreach (var offset in offsets)
        {
            pdf.Write(Encoding.ASCII.GetBytes($"{offset:0000000000} 00000 n \n"));
        }

        pdf.Write(Encoding.ASCII.GetBytes($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        return pdf.ToArray();
    }

    private sealed class FakeImageEncoder : IPdfImageEncoder
    {
        public bool TryEncode(PdfImageEncodeRequest request, out PdfEncodedImage image)
        {
            image = new PdfEncodedImage(
                request.Source,
                request.TargetWidth ?? 1,
                request.TargetHeight ?? 1,
                ".jpg",
                "image/jpeg");
            return true;
        }
    }

    private sealed class TestWorkspace : IDisposable
    {
        public TestWorkspace()
        {
            OutputDirectory = Path.Combine(Path.GetTempPath(), "avapdf-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(OutputDirectory);
        }

        public string OutputDirectory { get; }

        public DelegatePdfSource CreateSource(byte[] bytes) =>
            new("bad-font.pdf", _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

        public IPdfOutputTarget Output() => new DelegatePdfOutputTarget((fileName, _) =>
            ValueTask.FromResult<Stream>(File.Create(Path.Combine(OutputDirectory, fileName))));

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(OutputDirectory))
                {
                    Directory.Delete(OutputDirectory, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort test cleanup on Windows file locks.
            }
        }
    }
}
