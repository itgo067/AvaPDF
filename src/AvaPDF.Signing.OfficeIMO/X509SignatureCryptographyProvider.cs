using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using OfficeIMO.Pdf;

namespace AvaPDF.Signing.OfficeIMO;

/// <summary>
/// Verifies detached CMS signatures with the platform crypto stack.
/// The maths and the digest are decided by <see cref="SignedCms.CheckSignature(bool)"/>; the certificate
/// chain is built locally without network revocation checks, and that limitation is reported as such.
/// </summary>
public sealed class X509SignatureCryptographyProvider : IPdfSignatureCryptographyProvider
{
    public string Name => "X509/SignedCms";

    public PdfSignatureCryptographicResult Verify(PdfSignatureCryptographyInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var findings = new List<PdfSignatureCryptographicFinding>();
        X509Certificate2? certificate = null;
        SignedCms cms;
        try
        {
            cms = new SignedCms(new ContentInfo(input.SignedContent), detached: true);
            cms.Decode(input.SignatureContents);
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException)
        {
            findings.Add(Finding($"签名数据无法解析：{exception.Message}"));
            return Result(PdfCryptographicValidationStatus.Error, PdfCryptographicValidationStatus.Error, findings);
        }

        if (cms.SignerInfos.Count == 0)
        {
            findings.Add(Finding("签名中没有签名者信息。"));
            return Result(PdfCryptographicValidationStatus.Invalid, PdfCryptographicValidationStatus.Invalid, findings);
        }

        var signer = cms.SignerInfos[0];
        certificate = signer.Certificate;
        var mathematical = PdfCryptographicValidationStatus.Valid;
        var digest = PdfCryptographicValidationStatus.Valid;
        try
        {
            // verifySignatureOnly: 只验签名值，证书链单独判定，避免把"过期"误报成"伪造"。
            signer.CheckSignature(verifySignatureOnly: true);
        }
        catch (CryptographicException exception)
        {
            mathematical = PdfCryptographicValidationStatus.Invalid;
            digest = PdfCryptographicValidationStatus.Invalid;
            findings.Add(Finding($"签名值校验失败：{exception.Message}"));
        }

        var chain = PdfCryptographicValidationStatus.Indeterminate;
        if (certificate is null)
        {
            findings.Add(Finding("签名未内嵌签名者证书，无法验证证书链。"));
        }
        else
        {
            (chain, var chainFinding) = CheckChain(certificate);
            findings.Add(chainFinding);
        }

        var timestamp = PdfCryptographicValidationStatus.NotPerformed;
        if (signer.UnsignedAttributes.Count > 0)
        {
            findings.Add(Finding("签名包含未签名属性（例如时间戳），未做可信时间验证。"));
        }

        var signingTime = ReadSigningTime(signer, findings);
        return new PdfSignatureCryptographicResult(
            Name,
            mathematical,
            digest,
            chain,
            PdfCryptographicValidationStatus.NotPerformed,
            timestamp,
            certificate?.Subject,
            certificate?.Issuer,
            certificate?.SerialNumber,
            certificate?.Thumbprint,
            signingTime,
            null,
            findings);
    }

    private static (PdfCryptographicValidationStatus Status, PdfSignatureCryptographicFinding Finding) CheckChain(X509Certificate2 certificate)
    {
        using var chain = new X509Chain();
        // 离线环境无法查 CRL/OCSP，这里明确标注"未检查吊销"，而不是假装通过。
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;

        if (chain.Build(certificate))
        {
            return (PdfCryptographicValidationStatus.Valid, Finding($"证书链校验通过（吊销状态未检查）：{Short(certificate.Subject)}"));
        }

        var statuses = string.Join("；", chain.ChainStatus.Select(status => Explain(status)));
        return (PdfCryptographicValidationStatus.Invalid, Finding($"证书链校验未通过：{statuses}"));
    }

    private static DateTimeOffset? ReadSigningTime(SignerInfo signer, ICollection<PdfSignatureCryptographicFinding> findings)
    {
        foreach (var attribute in signer.SignedAttributes)
        {
            if (attribute.Oid?.Value != "1.2.840.113549.1.9.5")
            {
                continue;
            }

            try
            {
                return new Pkcs9SigningTime(attribute.Values[0].RawData).SigningTime;
            }
            catch (Exception exception) when (exception is CryptographicException or ArgumentException)
            {
                findings.Add(Finding("签名时间属性无法解析。"));
                return null;
            }
        }

        return null;
    }

    private static PdfSignatureCryptographicResult Result(
        PdfCryptographicValidationStatus mathematical,
        PdfCryptographicValidationStatus digest,
        IReadOnlyList<PdfSignatureCryptographicFinding> findings) =>
        new(
            "X509/SignedCms",
            mathematical,
            digest,
            PdfCryptographicValidationStatus.Indeterminate,
            PdfCryptographicValidationStatus.NotPerformed,
            PdfCryptographicValidationStatus.NotPerformed,
            null,
            null,
            null,
            null,
            null,
            null,
            findings);

    private static string Explain(X509ChainStatus status) => status.Status switch
    {
        X509ChainStatusFlags.UntrustedRoot => "根证书不在本机信任列表（自签名证书属于这种情况）",
        X509ChainStatusFlags.NotTimeValid => "证书不在有效期内",
        X509ChainStatusFlags.NotTimeNested => "证书有效期与上级证书不匹配",
        X509ChainStatusFlags.Revoked => "证书已被吊销",
        X509ChainStatusFlags.NotSignatureValid => "证书签名无效",
        X509ChainStatusFlags.PartialChain => "证书链不完整（缺少中间证书）",
        X509ChainStatusFlags.InvalidBasicConstraints => "证书缺少签发子证书的权限",
        X509ChainStatusFlags.HasNotSupportedCriticalExtension => "证书含不支持的关键扩展",
        _ => $"{status.Status}：{status.StatusInformation.Trim()}"
    };

    private static PdfSignatureCryptographicFinding Finding(string message) =>
        new(PdfDiagnosticSeverity.Info, "AvaPDF.Signature", message);

    private static string Short(string subject)
    {
        var commonName = subject.Split(',', StringSplitOptions.TrimEntries)
            .FirstOrDefault(part => part.StartsWith("CN=", StringComparison.OrdinalIgnoreCase));
        return commonName ?? subject;
    }
}
