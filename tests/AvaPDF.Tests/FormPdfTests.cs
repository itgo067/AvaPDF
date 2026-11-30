using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class FormPdfTests
{
    [Fact]
    public async Task The_inspector_lists_the_fillable_fields()
    {
        var schema = await new PdfFormInspector().InspectAsync(Source("form.pdf", CreateFormPdf()), CancellationToken.None);

        Assert.Equal(3, schema.Fields.Count);
        var name = schema.Fields.Single(field => field.Name == "fullName");
        Assert.Equal(PdfFormFieldType.Text, name.Type);

        var agree = schema.Fields.Single(field => field.Name == "agree");
        Assert.Equal(PdfFormFieldType.CheckBox, agree.Type);

        var country = schema.Fields.Single(field => field.Name == "country");
        Assert.Equal(PdfFormFieldType.Choice, country.Type);
        Assert.Equal(["China", "Japan", "Germany"], country.Options);
    }

    [Fact]
    public async Task Filling_writes_the_values_and_keeps_the_form_editable()
    {
        var output = new MemoryOutputTarget();
        var request = new FillFormPdfRequest(
            Source("form.pdf", CreateFormPdf()),
            new Dictionary<string, string>
            {
                ["fullName"] = "Ada Lovelace",
                ["agree"] = "yes",
                ["country"] = "Japan"
            },
            Flatten: false,
            output);

        var result = await new FillFormPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var read = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read();
        Assert.Equal("Ada Lovelace", read.FormFieldsByName["fullName"].Value);
        Assert.Equal("Yes", read.FormFieldsByName["agree"].Value);
        Assert.Equal("Japan", read.FormFieldsByName["country"].Value);
        Assert.Contains("仍可继续编辑", result.Message);
    }

    [Fact]
    public async Task Filling_and_flattening_removes_the_fields()
    {
        var output = new MemoryOutputTarget();
        var request = new FillFormPdfRequest(
            Source("form.pdf", CreateFormPdf()),
            new Dictionary<string, string> { ["fullName"] = "Ada Lovelace" },
            Flatten: true,
            output);

        var result = await new FillFormPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var read = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read();
        Assert.Empty(read.FormFields);
        Assert.Contains("Ada Lovelace", read.Pages.SelectMany(page => page.TextBlocks).Select(block => block.Text));
        Assert.Contains("扁平化", result.Message);
    }

    [Fact]
    public async Task Checkbox_values_accept_no_style_words()
    {
        var output = new MemoryOutputTarget();
        var request = new FillFormPdfRequest(
            Source("form.pdf", CreateFormPdf()),
            new Dictionary<string, string> { ["agree"] = "否" },
            Flatten: false,
            output);

        var result = await new FillFormPdfHandler().HandleAsync(request, null, CancellationToken.None);

        var read = PdfDocument.Load(output.Files[result.OutputFiles[0]]).Read();
        Assert.Equal("Off", read.FormFieldsByName["agree"].Value);
    }

    [Fact]
    public async Task Unknown_field_names_are_skipped_and_reported()
    {
        var output = new MemoryOutputTarget();
        var request = new FillFormPdfRequest(
            Source("form.pdf", CreateFormPdf()),
            new Dictionary<string, string> { ["fullName"] = "Ada", ["notThere"] = "x" },
            Flatten: false,
            output);

        var result = await new FillFormPdfHandler().HandleAsync(request, null, CancellationToken.None);

        Assert.Contains("1 个字段被跳过", result.Message);
    }

    [Fact]
    public async Task A_document_without_a_form_is_rejected()
    {
        var request = new FillFormPdfRequest(
            Source("plain.pdf", CreatePlainPdf()),
            new Dictionary<string, string> { ["anything"] = "x" },
            Flatten: false,
            new MemoryOutputTarget());

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            new FillFormPdfHandler().HandleAsync(request, null, CancellationToken.None));

        Assert.Contains("没有可填写的表单字段", exception.Message);
    }

    [Fact]
    public async Task An_empty_value_set_is_rejected()
    {
        var request = new FillFormPdfRequest(
            Source("form.pdf", CreateFormPdf()),
            new Dictionary<string, string>(),
            Flatten: false,
            new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new FillFormPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    internal static byte[] CreateFormPdf() => PdfDocument.Create(pdf => pdf.Page(page => page.Content(content =>
    {
        content.Paragraph(paragraph => paragraph.Text("Application form"));
        content.TextField("fullName", value: "Enter name");
        content.CheckBox("agree", isChecked: false);
        content.ChoiceField("country", ["China", "Japan", "Germany"], value: "China");
    }))).ToBytes();

    internal static byte[] CreatePlainPdf() => PdfDocument.Create(pdf => pdf.Page(page =>
        page.Content(content => content.Paragraph(paragraph => paragraph.Text("Body"))))).ToBytes();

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
