using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using OfficeIMO.Pdf;

namespace AvaPDF.Signing.OfficeIMO;

/// <summary>Signs the detached content with a certificate kept in a PKCS#12 file.</summary>
public sealed class PfxExternalSigner : IPdfExternalSigner, IDisposable
{
    private readonly X509Certificate2 _certificate;

    private PfxExternalSigner(X509Certificate2 certificate) => _certificate = certificate;

    public string Name => _certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);

    public X509Certificate2 Certificate => _certificate;

    /// <summary>Loads a PFX and validates that it can actually produce signatures.</summary>
    /// <exception cref="ArgumentException">The file is unreadable, has no private key, or the certificate is not yet valid.</exception>
    /// <exception cref="InvalidOperationException">The certificate has already expired.</exception>
    public static PfxExternalSigner Load(string path, string password)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            throw new ArgumentException("请选择证书文件（.pfx / .p12）。 ");
        }

        X509Certificate2 certificate;
        try
        {
            certificate = X509CertificateLoader.LoadPkcs12FromFile(
                path,
                password,
                X509KeyStorageFlags.EphemeralKeySet);
        }
        catch (CryptographicException exception)
        {
            throw new ArgumentException($"证书无法打开：{exception.Message}（请检查文件与密码）", exception);
        }

        if (!certificate.HasPrivateKey)
        {
            certificate.Dispose();
            throw new ArgumentException("这张证书不包含私钥，无法用于签名。 ");
        }

        var now = DateTimeOffset.Now;
        if (certificate.NotBefore.ToUniversalTime() > now.UtcDateTime)
        {
            certificate.Dispose();
            throw new ArgumentException($"证书尚未生效（生效时间 {certificate.NotBefore:yyyy-MM-dd}）。 ");
        }

        if (certificate.NotAfter.ToUniversalTime() < now.UtcDateTime)
        {
            var expired = certificate.NotAfter;
            certificate.Dispose();
            throw new InvalidOperationException($"证书已于 {expired:yyyy-MM-dd} 过期，签名将无法通过验证。");
        }

        return new PfxExternalSigner(certificate);
    }

    public byte[] Sign(PdfExternalSignatureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var cms = new SignedCms(new ContentInfo(request.SignedContent), detached: true);
        var signer = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, _certificate)
        {
            IncludeOption = X509IncludeOption.EndCertOnly,
            DigestAlgorithm = new Oid(DigestOid(request.DigestAlgorithmName))
        };
        signer.SignedAttributes.Add(new Pkcs9SigningTime(DateTime.Now));
        cms.ComputeSignature(signer);
        return cms.Encode();
    }

    public void Dispose() => _certificate.Dispose();

    /// <summary>Maps the digest the PDF layer asked for; SHA-256 is the only one we offer.</summary>
    private static string DigestOid(string? algorithmName) => algorithmName?.ToUpperInvariant() switch
    {
        "SHA256" or "SHA-256" or "2.16.840.1.101.3.4.2.1" => "2.16.840.1.101.3.4.2.1",
        null or "" => "2.16.840.1.101.3.4.2.1",
        _ => throw new NotSupportedException($"不支持摘要算法：{algorithmName}")
    };
}
