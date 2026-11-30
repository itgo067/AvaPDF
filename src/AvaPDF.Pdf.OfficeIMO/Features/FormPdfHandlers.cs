using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>Lists the fillable fields of a document so the host can render an input per field.</summary>
public sealed class PdfFormInspector : IPdfFormInspector
{
    public async Task<PdfFormSchema> InspectAsync(IPdfSource source, CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(source);
        var document = await OfficePdf.LoadAsync(source, cancellationToken).ConfigureAwait(false);
        return ReadSchema(document);
    }

    internal static PdfFormSchema ReadSchema(PdfDocument document)
    {
        var fields = document.Forms.GetForInteraction().Fields
            .Select(field => new PdfFormFieldDescriptor(
                field.Name ?? string.Empty,
                MapKind(field.Kind),
                field.Value ?? string.Empty,
                field.Options?.Select(option => option.HasSeparateDisplayText ? option.DisplayText : option.ExportValue).ToArray() ?? []))
            .ToArray();
        return new PdfFormSchema(fields);
    }

    private static PdfFormFieldType MapKind(PdfFormFieldKind kind) => kind switch
    {
        PdfFormFieldKind.Text => PdfFormFieldType.Text,
        PdfFormFieldKind.Button => PdfFormFieldType.CheckBox,
        PdfFormFieldKind.Choice => PdfFormFieldType.Choice,
        PdfFormFieldKind.Signature => PdfFormFieldType.Signature,
        _ => PdfFormFieldType.Other
    };
}

/// <summary>
/// Fills form fields and optionally flattens the result. Values are normalised per field kind:
/// checkboxes accept yes/no style words, signed fields are refused instead of being silently skipped.
/// </summary>
public sealed class FillFormPdfHandler : PdfOperationHandler<FillFormPdfRequest>
{
    private static readonly string[] Truthy = ["yes", "true", "on", "1", "是", "√", "checked", "x"];
    private static readonly string[] Falsy = ["no", "false", "off", "0", "否", "×", "unchecked", ""];

    public override PdfOperationKind Kind => PdfOperationKind.FillForm;

    protected override async Task<PdfOperationResult> HandleAsync(
        FillFormPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        OfficePdf.Report(progress, 10, "正在读取表单");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var schema = PdfFormInspector.ReadSchema(document);
        if (!schema.HasFields)
        {
            throw new ArgumentException("这份 PDF 没有可填写的表单字段。 ");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var skipped = 0;
        foreach (var (name, value) in request.Values)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var field = schema.Fields.FirstOrDefault(candidate => string.Equals(candidate.Name, name, StringComparison.Ordinal));
            if (field is null || field.Type == PdfFormFieldType.Signature)
            {
                skipped++;
                continue;
            }

            values[name] = field.Type == PdfFormFieldType.CheckBox ? NormalizeCheckBox(value) : value;
        }

        if (values.Count == 0)
        {
            throw new ArgumentException("没有需要写入的字段值。 ");
        }

        OfficePdf.Report(progress, 40, $"正在填写 {values.Count} 个字段");
        PdfDocument filled;
        try
        {
            filled = document.Forms.Fill(values, new PdfFormFillerOptions { CancellationToken = cancellationToken });
        }
        catch (ArgumentException exception)
        {
            throw new ArgumentException($"字段值无法写入：{exception.Message}", exception);
        }

        var message = $"已填写 {values.Count} 个字段";
        if (skipped > 0)
        {
            message += $"，{skipped} 个字段被跳过（不存在或为签名字段）";
        }

        if (request.Flatten)
        {
            OfficePdf.Report(progress, 70, "正在扁平化表单");
            var flattened = filled.FlattenInteractiveContent(new PdfInteractiveContentFlattenOptions());
            var fileName = $"{OfficePdf.Stem(request.Source)}-form-filled.pdf";
            OfficePdf.Report(progress, 90, "正在写入结果");
            await OfficePdf.SaveBytesAsync(flattened.Bytes, request.Output, fileName, cancellationToken).ConfigureAwait(false);
            OfficePdf.Report(progress, 100, "填写完成");
            message += flattened.Applied
                ? $"，并已扁平化（{flattened.FlattenedFormFieldCount} 个字段不再可编辑）。"
                : "，但扁平化未生效，表单仍可编辑。";
            return PdfOperationResult.Single(fileName, message);
        }

        var outputName = $"{OfficePdf.Stem(request.Source)}-form-filled.pdf";
        OfficePdf.Report(progress, 90, "正在写入结果");
        await OfficePdf.SaveAsync(filled, request.Output, outputName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "填写完成");
        return PdfOperationResult.Single(outputName, message + "，表单仍可继续编辑。");
    }

    private static string NormalizeCheckBox(string value)
    {
        var trimmed = value.Trim();
        if (Falsy.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
        {
            return "Off";
        }

        return Truthy.Contains(trimmed, StringComparer.OrdinalIgnoreCase) ? "Yes" : trimmed;
    }
}
