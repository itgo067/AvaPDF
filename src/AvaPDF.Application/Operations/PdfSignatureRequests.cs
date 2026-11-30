using AvaPDF.Application.Abstractions;
using AvaPDF.Domain;

namespace AvaPDF.Application.Operations;

/// <summary>Outcome of one aspect of a signature check; mirrors the PDF library's vocabulary.</summary>
public enum PdfSignatureValidationState
{
    NotPerformed,
    Valid,
    Invalid,
    Indeterminate,
    Error
}

/// <param name="CoversWholeDocument">True when the signature's byte range reaches the end of the file.</param>
/// <param name="Findings">Short Chinese-ready notes collected while checking.</param>
public sealed record PdfSignatureSummary(
    string FieldName,
    string? SignerName,
    string? Reason,
    string? Location,
    DateTimeOffset? SigningTime,
    string? SubFilter,
    bool IsStructurallyValid,
    bool CoversWholeDocument,
    PdfSignatureValidationState MathematicalSignature,
    PdfSignatureValidationState MessageDigest,
    PdfSignatureValidationState CertificateChain,
    PdfSignatureValidationState Revocation,
    string? SignerSubject,
    string? SignerIssuer,
    string? SignerThumbprint,
    IReadOnlyList<string> Findings)
{
    /// <summary>A signature only counts as good when maths, digest and chain all pass.</summary>
    public bool IsTrustworthy =>
        MathematicalSignature == PdfSignatureValidationState.Valid
        && MessageDigest == PdfSignatureValidationState.Valid
        && CertificateChain == PdfSignatureValidationState.Valid;
}

public sealed record PdfSignatureReport(IReadOnlyList<PdfSignatureSummary> Signatures)
{
    public static PdfSignatureReport Empty { get; } = new([]);

    public bool HasSignatures => Signatures.Count > 0;

    public int TrustworthyCount => Signatures.Count(signature => signature.IsTrustworthy);
}

/// <summary>Read-only signature report used by the verify tool and by the signing result message.</summary>
public interface IPdfSignatureInspector
{
    Task<PdfSignatureReport> InspectAsync(IPdfSource source, CancellationToken cancellationToken);
}

public sealed record VerifySignaturesPdfRequest(
    IPdfSource Source,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.VerifySignatures, Source, Output);

public enum PdfSignatureCorner
{
    BottomRight,
    BottomLeft,
    TopRight,
    TopLeft
}

/// <param name="PfxPath">PKCS#12 file holding the certificate and its private key.</param>
/// <param name="Visible">Add a visible signature box; without it the signature is invisible.</param>
/// <param name="SealImagePath">Optional seal image drawn inside the visible box.</param>
public sealed record SignPdfRequest(
    IPdfSource Source,
    string PfxPath,
    string Password,
    string? Reason,
    string? Location,
    bool Visible,
    PdfSignatureCorner Corner,
    int PageNumber,
    double WidthMillimeters,
    double HeightMillimeters,
    string? VisibleText,
    string? SealImagePath,
    IPdfOutputTarget Output) : SinglePdfRequest(PdfOperationKind.SignPdf, Source, Output);
