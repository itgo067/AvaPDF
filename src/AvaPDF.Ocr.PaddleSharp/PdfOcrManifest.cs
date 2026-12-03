using System.Text.Json.Serialization;

namespace AvaPDF.Ocr.PaddleSharp;

/// <summary>
/// Contents of the published archive: which files belong to the component and what they must hash to.
/// Written by <c>eng/build-ocr-component.ps1</c>, verified again before the archive is unpacked.
/// </summary>
internal sealed class PdfOcrManifest
{
    public string Component { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string Runtime { get; set; } = string.Empty;

    /// <summary>Relative path → SHA-256 (lower-case hex).</summary>
    public Dictionary<string, string> Files { get; set; } = new(StringComparer.Ordinal);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(PdfOcrManifest))]
internal sealed partial class PdfOcrJsonContext : JsonSerializerContext;
