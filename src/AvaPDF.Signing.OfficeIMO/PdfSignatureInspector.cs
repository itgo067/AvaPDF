using AvaPDF.Application.Abstractions;
using AvaPDF.Pdf.OfficeIMO;
using AvaPDF.Application.Operations;
using OfficeIMO.Pdf;

namespace AvaPDF.Signing.OfficeIMO;

/// <summary>Turns the library's signature validation report into the summary the UI shows.</summary>
public sealed class PdfSignatureInspector : IPdfSignatureInspector
{
    private readonly IPdfSignatureCryptographyProvider? _provider;

    public PdfSignatureInspector(IPdfSignatureCryptographyProvider? provider = null) => _provider = provider;

    public async Task<PdfSignatureReport> InspectAsync(IPdfSource source, CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(source);
        var document = await OfficePdf.LoadAsync(source, cancellationToken).ConfigureAwait(false);
        return Read(document, _provider, cancellationToken);
    }

    internal static PdfSignatureReport Read(
        PdfDocument document,
        IPdfSignatureCryptographyProvider? provider,
        CancellationToken cancellationToken)
    {
        var report = provider is null
            ? document.Security.ValidateSignatures(null)
            : document.Security.ValidateSignatures(provider, null);
        _ = cancellationToken;

        var signatures = report.Signatures
            .Select(result => ToSummary(result, report))
            .ToArray();
        return new PdfSignatureReport(signatures);
    }

    private static PdfSignatureSummary ToSummary(PdfSignatureValidationResult result, PdfSignatureValidationReport report)
    {
        var signature = result.Signature;
        var crypto = result.CryptographicResult;
        var findings = new List<string>();

        if (result.HasCryptographicResult && crypto is not null)
        {
            findings.AddRange(crypto.Findings
                .Where(finding => !string.IsNullOrWhiteSpace(finding.Message))
                .Select(finding => finding.Message));
        }
        else
        {
            findings.Add("未执行密码学验证（宿主没有提供验证器），只做了结构检查。");
        }

        if (result.ByteRangeCoversEndOfFile == false)
        {
            findings.Add("签名未覆盖文件末尾，签名之后可能追加了内容。");
        }

        findings.AddRange(result.Findings
            .Where(finding => !string.IsNullOrWhiteSpace(finding.Message))
            .Select(finding => finding.Message));

        if (report.HasErrors)
        {
            findings.AddRange(report.Findings
                .Where(finding => !string.IsNullOrWhiteSpace(finding.Message))
                .Select(finding => finding.Message)
                .Take(5));
        }

        return new PdfSignatureSummary(
            string.IsNullOrWhiteSpace(signature.FieldName) ? "(未命名字段)" : signature.FieldName,
            signature.SignerName,
            signature.Reason,
            signature.Location,
            crypto?.SigningTime,
            signature.SubFilter,
            result.IsStructurallyValid,
            result.ByteRangeCoversEndOfFile,
            Map(crypto?.MathematicalSignatureStatus),
            Map(crypto?.MessageDigestStatus),
            Map(crypto?.CertificateChainStatus),
            Map(crypto?.RevocationStatus),
            crypto?.SignerSubject,
            crypto?.SignerIssuer,
            crypto?.SignerThumbprint,
            findings.Distinct().Take(8).ToArray());
    }

    private static PdfSignatureValidationState Map(PdfCryptographicValidationStatus? status) => status switch
    {
        PdfCryptographicValidationStatus.Valid => PdfSignatureValidationState.Valid,
        PdfCryptographicValidationStatus.Invalid => PdfSignatureValidationState.Invalid,
        PdfCryptographicValidationStatus.Error => PdfSignatureValidationState.Error,
        PdfCryptographicValidationStatus.Indeterminate => PdfSignatureValidationState.Indeterminate,
        _ => PdfSignatureValidationState.NotPerformed
    };
}
