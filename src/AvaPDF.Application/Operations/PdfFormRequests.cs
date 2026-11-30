using AvaPDF.Application.Abstractions;
using AvaPDF.Domain;

namespace AvaPDF.Application.Operations;

/// <summary>Field kinds we surface to a host; deliberately independent of any PDF library type.</summary>
public enum PdfFormFieldType
{
    Text,
    CheckBox,
    Choice,
    Signature,
    Other
}

/// <param name="Options">Choices for pick lists; empty for other kinds.</param>
public sealed record PdfFormFieldDescriptor(
    string Name,
    PdfFormFieldType Type,
    string CurrentValue,
    IReadOnlyList<string> Options);

public sealed record PdfFormSchema(IReadOnlyList<PdfFormFieldDescriptor> Fields)
{
    public bool HasFields => Fields.Count > 0;
}

/// <summary>Read-only look at the fillable fields of a document, used to build the form.</summary>
public interface IPdfFormInspector
{
    Task<PdfFormSchema> InspectAsync(IPdfSource source, CancellationToken cancellationToken);
}

/// <param name="Values">Field name to value; checkbox fields accept yes/no style words.</param>
/// <param name="Flatten">Bake the values into the page content so the form can no longer be edited.</param>
public sealed record FillFormPdfRequest(
    IPdfSource Source,
    IReadOnlyDictionary<string, string> Values,
    bool Flatten,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.FillForm, Source, Output);
