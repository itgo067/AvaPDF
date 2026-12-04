using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Web;
using AvaPDF.Web.Jobs;
using AvaPDF.Web.Storage;
using Xunit;

namespace AvaPDF.Tests;

/// <summary>
/// The web host rebuilds desktop requests from strings coming out of the browser. These tests pin the
/// mapping for every supported tool, including the two JSON-shaped editors (form values and bookmarks),
/// which is where a silent default (level 0, empty dictionary) used to slip through.
/// </summary>
public sealed class WebJobFactoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"avapdf-web-{Guid.NewGuid():N}");
    private readonly LocalFileStore _store;
    private readonly JobRequestFactory _factory;

    public WebJobFactoryTests()
    {
        Directory.CreateDirectory(_root);
        var options = new WebOptions { RootDirectory = _root };
        _store = new LocalFileStore(options);
        _factory = new JobRequestFactory(_store);
    }

    [Fact]
    public async Task Bookmarks_accept_lowercase_json_and_keep_every_entry()
    {
        var file = await StoreAsync("doc.pdf");

        var request = Assert.IsType<EditBookmarksPdfRequest>(Create(
            PdfOperationKind.EditBookmarks,
            [file],
            new JobParameters
            {
                BookmarkMode = nameof(PdfBookmarkEditMode.Replace),
                BookmarkEntriesJson = """
                    [{"title":"第一章","level":1,"page":1},{"title":"1.1 背景","level":2,"page":2}]
                    """
            }));

        Assert.Equal(PdfBookmarkEditMode.Replace, request.Mode);
        Assert.Equal(2, request.Bookmarks.Count);
        Assert.Equal("第一章", request.Bookmarks[0].Title);
        Assert.Equal(2, request.Bookmarks[1].Level);
        Assert.Equal(2, request.Bookmarks[1].PageNumber);
    }

    [Fact]
    public async Task Form_values_are_read_from_the_json_object()
    {
        var file = await StoreAsync("form.pdf");

        var request = Assert.IsType<FillFormPdfRequest>(Create(
            PdfOperationKind.FillForm,
            [file],
            new JobParameters
            {
                FormValuesJson = """{"Name":"张三","Agree":"是"}""",
                FormFlatten = true
            }));

        Assert.True(request.Flatten);
        Assert.Equal("张三", request.Values["Name"]);
        Assert.Equal("是", request.Values["Agree"]);
    }

    [Fact]
    public async Task Every_supported_tool_builds_a_request_from_plain_parameters()
    {
        var pdf = await StoreAsync("doc.pdf");
        var image = await StoreAsync("image.png");

        foreach (var kind in WebTools.Supported)
        {
            // 这些工具需要额外上传（证书/水印图）或特定输入，单独覆盖。
            if (kind is PdfOperationKind.SignPdf)
            {
                continue;
            }

            var files = kind switch
            {
                PdfOperationKind.ImagesToPdf => new[] { image },
                PdfOperationKind.Merge => new[] { pdf, pdf },
                _ => new[] { pdf }
            };

            var request = Create(kind, files, Defaults(kind));
            Assert.Equal(kind, request.Kind);
        }
    }

    [Fact]
    public async Task Signing_without_a_certificate_explains_what_is_missing()
    {
        var file = await StoreAsync("doc.pdf");

        var failure = Assert.Throws<ArgumentException>(() => Create(
            PdfOperationKind.SignPdf,
            [file],
            new JobParameters { PfxPassword = "secret" }));

        Assert.Contains("PKCS#12", failure.Message);
    }

    private static JobParameters Defaults(PdfOperationKind kind) => kind switch
    {
        PdfOperationKind.Extract or PdfOperationKind.Delete => new JobParameters { PageRanges = "1" },
        PdfOperationKind.Reorder => new JobParameters { PageOrder = "1" },
        PdfOperationKind.Redact => new JobParameters { RedactionPatterns = "秘密" },
        PdfOperationKind.Encrypt => new JobParameters { UserPassword = "abc" },
        PdfOperationKind.Decrypt => new JobParameters { OwnerPassword = "abc" },
        PdfOperationKind.Watermark => new JobParameters { WatermarkKind = nameof(PdfWatermarkKind.Text) },
        _ => new JobParameters()
    };

    private AvaPDF.Application.Operations.PdfOperationRequest Create(
        PdfOperationKind kind,
        IReadOnlyList<StoredUpload> files,
        JobParameters parameters) =>
        _factory.Create(new JobTicket("job", kind, files, parameters), new MemoryOutput());

    private async Task<StoredUpload> StoreAsync(string name)
    {
        await using var content = new MemoryStream([1, 2, 3, 4]);
        return await _store.SaveAsync(name, content, CancellationToken.None);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class MemoryOutput : AvaPDF.Application.Abstractions.IPdfOutputTarget
    {
        public ValueTask<Stream> OpenWriteAsync(string fileName, CancellationToken cancellationToken) =>
            ValueTask.FromResult<Stream>(new MemoryStream());
    }
}
