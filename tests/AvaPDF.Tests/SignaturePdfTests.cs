using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Signing.OfficeIMO;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class SignaturePdfTests
{
    private const string CertificatePassword = "pwd-123";

    [Fact]
    public async Task Signing_produces_a_signature_that_verifies_mathematically()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var pfx = CreatePfx(directory.FullName);
            var signed = await SignAsync(pfx, CreateUnsignedPdf(), visible: false);

            var report = await InspectAsync(signed);
            var signature = Assert.Single(report.Signatures);
            Assert.Equal(PdfSignatureValidationState.Valid, signature.MathematicalSignature);
            Assert.Equal(PdfSignatureValidationState.Valid, signature.MessageDigest);
            Assert.True(signature.IsStructurallyValid);
            Assert.True(signature.CoversWholeDocument);
            // 自签名证书不在系统信任列表里：链路判定为失败是正确行为，但数学与摘要必须通过。
            Assert.Equal(PdfSignatureValidationState.Invalid, signature.CertificateChain);
            Assert.False(signature.IsTrustworthy);
            Assert.Contains(signature.Findings, finding => finding.Contains("信任列表"));
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Editing_the_file_after_signing_is_detected()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var pfx = CreatePfx(directory.FullName);
            var signed = await SignAsync(pfx, CreateUnsignedPdf(), visible: false);

            // 签名值本身占用的那段字节（Contents 占位）不在签名覆盖范围内，
            // 所以要在第一段已签内容里改字节才能检测到篡改。
            var byteRange = PdfDocument.Load(signed).Security.ValidateSignatures().Signatures[0]
                .Signature.ByteRangeValues;
            var tampered = (byte[])signed.Clone();
            var position = (int)(byteRange[0] + (byteRange[1] / 2));
            tampered[position] = (byte)(tampered[position] == 0x20 ? 0x21 : 0x20);

            var report = await InspectAsync(tampered);
            var signature = Assert.Single(report.Signatures);
            Assert.Equal(PdfSignatureValidationState.Invalid, signature.MathematicalSignature);
            Assert.Equal(PdfSignatureValidationState.Invalid, signature.MessageDigest);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task A_visible_signature_box_is_drawn_on_the_page()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var pfx = CreatePfx(directory.FullName);
            var unsigned = CreateUnsignedPdf();
            var signed = await SignAsync(pfx, unsigned, visible: true, text: "AvaPDF Signature");

            var read = PdfDocument.Load(signed).Read();
            Assert.Equal(1, read.PageCount);

            // 可见签字框画在表单外观流里，不在页面正文中；用渲染结果证明它真的出现了。
            var before = Render(unsigned);
            var after = Render(signed);
            Assert.False(before.AsSpan().SequenceEqual(after), "签字框没有改变页面渲染结果");
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    private static byte[] Render(byte[] pdf) =>
        PdfDocument.Load(pdf)
            .Render.Pages(PdfPageSelection.From([1]), new PdfPageRenderOptions { Dpi = 72 })[0]
            .Bytes!;

    [Fact]
    public async Task An_expired_certificate_is_refused()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var pfx = CreatePfx(directory.FullName, DateTimeOffset.Now.AddYears(-2), DateTimeOffset.Now.AddYears(-1));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                SignAsync(pfx, CreateUnsignedPdf(), visible: false));

            Assert.Contains("过期", exception.Message);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task A_wrong_password_is_reported_clearly()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var pfx = CreatePfx(directory.FullName);
            var request = new SignPdfRequest(
                Source("doc.pdf", CreateUnsignedPdf()),
                pfx,
                "wrong-password",
                null,
                null,
                false,
                PdfSignatureCorner.BottomRight,
                1,
                45,
                20,
                null,
                null,
                new MemoryOutputTarget());

            var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
                new SignPdfPdfHandler(new X509SignatureCryptographyProvider())
                    .HandleAsync(request, null, CancellationToken.None));

            Assert.Contains("证书无法打开", exception.Message);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task A_missing_certificate_file_is_refused()
    {
        var request = new SignPdfRequest(
            Source("doc.pdf", CreateUnsignedPdf()),
            Path.Combine(Path.GetTempPath(), "does-not-exist.pfx"),
            CertificatePassword,
            null,
            null,
            false,
            PdfSignatureCorner.BottomRight,
            1,
            45,
            20,
            null,
            null,
            new MemoryOutputTarget());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new SignPdfPdfHandler().HandleAsync(request, null, CancellationToken.None));
    }

    [Fact]
    public async Task Signing_rejects_a_page_number_beyond_the_document()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var pfx = CreatePfx(directory.FullName);
            var request = new SignPdfRequest(
                Source("doc.pdf", CreateUnsignedPdf()),
                pfx,
                CertificatePassword,
                null,
                null,
                Visible: true,
                PdfSignatureCorner.BottomRight,
                9,
                45,
                20,
                "Signer",
                null,
                new MemoryOutputTarget());

            var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
                new SignPdfPdfHandler(new X509SignatureCryptographyProvider())
                    .HandleAsync(request, null, CancellationToken.None));

            Assert.Contains("页码", exception.Message);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task The_verify_tool_writes_a_report()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var pfx = CreatePfx(directory.FullName);
            var signed = await SignAsync(pfx, CreateUnsignedPdf(), visible: false);
            var output = new MemoryOutputTarget();

            var result = await new VerifySignaturesPdfHandler(new PdfSignatureInspector(new X509SignatureCryptographyProvider()))
                .HandleAsync(
                    new VerifySignaturesPdfRequest(Source("signed.pdf", signed), output),
                    null,
                    CancellationToken.None);

            var report = System.Text.Encoding.UTF8.GetString(output.Files[result.OutputFiles[0]]);
            Assert.Contains("数字签名验证报告", report);
            Assert.Contains("数学签名：通过", report);
            Assert.Contains("签名人：", report);
            Assert.Contains("1 个签名", result.Message);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task A_document_without_signatures_produces_no_report()
    {
        var output = new MemoryOutputTarget();
        var result = await new VerifySignaturesPdfHandler(new PdfSignatureInspector(new X509SignatureCryptographyProvider()))
            .HandleAsync(
                new VerifySignaturesPdfRequest(Source("plain.pdf", CreateUnsignedPdf()), output),
                null,
                CancellationToken.None);

        Assert.Empty(result.OutputFiles);
        Assert.Empty(output.Files);
        Assert.Contains("没有发现数字签名", result.Message);
    }

    [Fact]
    public async Task Verification_without_a_provider_still_reports_structure()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var pfx = CreatePfx(directory.FullName);
            var signed = await SignAsync(pfx, CreateUnsignedPdf(), visible: false);

            var report = await new PdfSignatureInspector().InspectAsync(
                Source("signed.pdf", signed),
                CancellationToken.None);

            var signature = Assert.Single(report.Signatures);
            Assert.Equal(PdfSignatureValidationState.NotPerformed, signature.MathematicalSignature);
            Assert.Contains(signature.Findings, finding => finding.Contains("未执行密码学验证"));
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    internal static string CreatePfx(
        string directory,
        DateTimeOffset? notBefore = null,
        DateTimeOffset? notAfter = null)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=AvaPDF Test Signer, O=AvaPDF",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: false));

        using var certificate = request.CreateSelfSigned(
            notBefore ?? DateTimeOffset.Now.AddDays(-1),
            notAfter ?? DateTimeOffset.Now.AddYears(1));
        var path = Path.Combine(directory, "signer.pfx");
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, CertificatePassword));
        return path;
    }

    internal static async Task<byte[]> SignAsync(string pfx, byte[] pdf, bool visible, string? text = null)
    {
        var output = new MemoryOutputTarget();
        var request = new SignPdfRequest(
            Source("doc.pdf", pdf),
            pfx,
            CertificatePassword,
            "Approved",
            "Shanghai",
            visible,
            PdfSignatureCorner.BottomRight,
            1,
            45,
            20,
            text,
            null,
            output);

        var result = await new SignPdfPdfHandler(new X509SignatureCryptographyProvider())
            .HandleAsync(request, null, CancellationToken.None);
        return output.Files[result.OutputFiles[0]];
    }

    private static async Task<PdfSignatureReport> InspectAsync(byte[] signed) =>
        await new PdfSignatureInspector(new X509SignatureCryptographyProvider())
            .InspectAsync(Source("signed.pdf", signed), CancellationToken.None);

    internal static byte[] CreateUnsignedPdf() => PdfDocument.Create(pdf => pdf.Page(page => page.Content(content =>
    {
        content.Heading(1, "Contract");
        content.Paragraph(paragraph => paragraph.Text("This document will be signed."));
    }))).ToBytes();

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
