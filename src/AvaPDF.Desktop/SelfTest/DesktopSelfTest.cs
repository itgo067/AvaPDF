using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Desktop.IO;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Desktop.SelfTest;

/// <summary>
/// Runs a battery of real PDF operations inside the shipped binary.
/// <para>
/// Native AOT can break operations even when the window opens fine: reflection-based
/// serialization, trimmed members, native interop. Unit tests run on CoreCLR and cannot
/// see that, so release verification drives this list through the same handlers the UI uses
/// (resolved from the DI container, including the Skia encoder and the certificate provider).
/// </para>
/// </summary>
public static class DesktopSelfTest
{
    private const string PfxPassword = "avapdf-self-test";
    private const string SecretToken = "SECRET-MARKER";

    public static string DefaultDirectory { get; } = Path.Combine(
        Path.GetTempPath(),
        "AvaPDF",
        "SelfTest");

    /// <returns>Total number of failed checks; zero means everything passed.</returns>
    public static async Task<int> RunAsync(
        IReadOnlyList<IPdfOperationHandler> handlers,
        string? outputDirectory,
        CancellationToken cancellationToken = default)
    {
        var directory = string.IsNullOrWhiteSpace(outputDirectory)
            ? DefaultDirectory
            : Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(directory);

        var byKind = new Dictionary<PdfOperationKind, IPdfOperationHandler>();
        foreach (var handler in handlers)
        {
            byKind.TryAdd(handler.Kind, handler);
        }

        var log = new List<string>();
        var failures = 0;
        var total = 0;
        var reports = new List<string>();

        log.Add($"AvaPDF 自检 · {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        log.Add($"输出目录：{directory}");
        log.Add($".NET 运行时：{System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");
        log.Add($"版本：{AppInfo.Version}");
        log.Add(string.Empty);

        async Task CheckAsync(
            string name,
            PdfOperationKind kind,
            Func<LocalPdfOutputTarget, PdfOperationRequest> build,
            Func<IReadOnlyList<string>, bool>? verify = null)
        {
            total++;
            if (!byKind.TryGetValue(kind, out var handler))
            {
                failures++;
                log.Add($"  [FAIL] {name,-16} 未注册 {kind} 处理器");
                return;
            }

            var output = new LocalPdfOutputTarget(directory);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                var result = await handler.HandleAsync(build(output), null, cancellationToken).ConfigureAwait(false);
                stopwatch.Stop();
                var created = output.CreatedPaths;
                if (created.Count == 0)
                {
                    failures++;
                    log.Add($"  [FAIL] {name,-16} 未生成任何文件：{result.Message}");
                    return;
                }

                var empty = created.FirstOrDefault(path => !File.Exists(path) || new FileInfo(path).Length == 0);
                if (empty is not null)
                {
                    failures++;
                    log.Add($"  [FAIL] {name,-16} 输出为空：{Path.GetFileName(empty)}");
                    return;
                }

                if (verify is not null && !verify(created))
                {
                    failures++;
                    log.Add($"  [FAIL] {name,-16} 结果校验未通过");
                    return;
                }

                log.Add($"  [ OK ] {name,-16} {stopwatch.ElapsedMilliseconds,5} ms · {string.Join(", ", created.Select(Path.GetFileName))}");
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures++;
                stopwatch.Stop();
                log.Add($"  [FAIL] {name,-16} {exception.GetType().Name}: {exception.Message}");
                log.Add(exception.ToString());
            }
        }

        var pdfPath = CreateFixture(directory, "fixture.pdf", "Alpha page", "Beta page", $"Line with {SecretToken} inside");
        var pdf = new LocalPdfSource(pdfPath);

        // SkiaSharp re-encodes every page here; trimming or native load failures show up immediately.
        await CheckAsync("compress", PdfOperationKind.Compress, output => new CompressPdfRequest(
            pdf,
            PdfCompressionMode.RebuildPages,
            TargetDpi: 72,
            JpegQuality: 60,
            PreferGrayscale: false,
            output)).ConfigureAwait(false);

        await CheckAsync("pdf-to-image", PdfOperationKind.PdfToImage, output => new PdfToImageRequest(
            pdf,
            PageRanges: "1",
            Dpi: 72,
            PdfImageExportFormat.Png,
            output)).ConfigureAwait(false);

        await CheckAsync("crop", PdfOperationKind.Crop, output => new CropPdfRequest(
            pdf,
            PageRanges: null,
            PdfCropMode.Insets,
            Left: 10,
            Bottom: 10,
            Right: 10,
            Top: 10,
            PdfCropUnit.Millimeters,
            output)).ConfigureAwait(false);

        await CheckAsync("redact", PdfOperationKind.Redact, output => new RedactPdfRequest(
            pdf,
            PageRanges: null,
            SecretToken,
            PdfRedactionMode.Literal,
            MatchCase: true,
            output), created => !AllText(created[0]).Contains(SecretToken, StringComparison.Ordinal));

        await CheckAsync("watermark", PdfOperationKind.Watermark, output => new WatermarkPdfRequest(
            pdf,
            PdfWatermarkKind.Text,
            Text: "AvaPDF",
            ImageSource: null,
            PageRanges: null,
            Opacity: 0.3,
            RotationDegrees: 45,
            FontSize: 36,
            Width: null,
            Height: null,
            PdfWatermarkLayout.Diagonal,
            PdfWatermarkColor.Gray,
            BehindContent: false,
            output)).ConfigureAwait(false);

        await CheckAsync("bookmarks", PdfOperationKind.EditBookmarks, output => new EditBookmarksPdfRequest(
            pdf,
            PdfBookmarkEditMode.Replace,
            [new PdfBookmarkEntry("第一章", 1, 1), new PdfBookmarkEntry("第二章", 1, 2)],
            output)).ConfigureAwait(false);

        await CheckAsync("extract-text", PdfOperationKind.ExtractText, output => new ExtractTextPdfRequest(
            pdf,
            PageRanges: null,
            output), created => File.ReadAllText(created[0]).Contains("Alpha", StringComparison.Ordinal));

        string? encryptedPath = null;
        await CheckAsync("encrypt", PdfOperationKind.Encrypt, output => new EncryptPdfRequest(
            pdf,
            UserPassword: "user-pass",
            OwnerPassword: "owner-pass",
            output));

        encryptedPath = FindOutput(directory, "fixture-encrypted.pdf");
        if (encryptedPath is null)
        {
            failures++;
            total++;
            log.Add("  [FAIL] decrypt          缺少加密产物");
        }
        else
        {
            await CheckAsync("decrypt", PdfOperationKind.Decrypt, output => new DecryptPdfRequest(
                new LocalPdfSource(encryptedPath),
                OwnerPassword: "owner-pass",
                output), created => AllText(created[0]).Contains("Alpha", StringComparison.Ordinal));
        }

        var pfxPath = CreateSelfSignedPfx(directory);
        await CheckAsync("sign", PdfOperationKind.SignPdf, output => new SignPdfRequest(
            pdf,
            pfxPath,
            PfxPassword,
            Reason: "自检",
            Location: "本机",
            Visible: false,
            PdfSignatureCorner.BottomRight,
            PageNumber: 1,
            WidthMillimeters: 40,
            HeightMillimeters: 20,
            VisibleText: null,
            SealImagePath: null,
            output));

        var signedPath = FindOutput(directory, "fixture-signed.pdf");
        if (signedPath is null)
        {
            failures++;
            total++;
            log.Add("  [FAIL] verify          缺少签名产物");
        }
        else
        {
            await CheckAsync("verify", PdfOperationKind.VerifySignatures, output => new VerifySignaturesPdfRequest(
                new LocalPdfSource(signedPath),
                output), created => File.ReadAllText(created[0]).Contains("签名数量：1", StringComparison.Ordinal));
        }

        log.Add(string.Empty);
        log.Add(failures == 0
            ? $"自检通过：{total} 项全部成功。"
            : $"自检失败：{total} 项中 {failures} 项未通过。");
        // ASCII marker so release scripts can match on it without dealing with console encoding.
        log.Add(failures == 0
            ? $"Result: PASS ({total}/{total})"
            : $"Result: FAIL ({failures} of {total})");

        var report = string.Join(Environment.NewLine, log);
        var reportPath = Path.Combine(directory, "self-test-report.txt");
        File.WriteAllText(reportPath, report, new UTF8Encoding(false));
        reports.Add(reportPath);
        Console.WriteLine(report);

        return failures;
    }

    private static string CreateFixture(string directory, string fileName, params string[] pageTexts)
    {
        var path = Path.Combine(directory, fileName);
        File.WriteAllBytes(path, CreatePdf(pageTexts));
        return path;
    }

    private static byte[] CreatePdf(params string[] pageTexts)
    {
        var document = PdfDocument.Create(pdf =>
        {
            foreach (var text in pageTexts)
            {
                pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(text))));
            }
        });
        return document.ToBytes();
    }

    private static string AllText(string path) =>
        string.Join(
            '\n',
            PdfDocument.Load(File.ReadAllBytes(path))
                .Read()
                .Pages
                .SelectMany(page => page.TextBlocks)
                .Select(block => block.Text));

    private static string? FindOutput(string directory, string fileName)
    {
        var exact = Path.Combine(directory, fileName);
        if (File.Exists(exact))
        {
            return exact;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        return Directory.EnumerateFiles(directory, $"{stem}*{extension}")
            .OrderByDescending(path => new FileInfo(path).LastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string CreateSelfSignedPfx(string directory)
    {
        var path = Path.Combine(directory, "self-test.pfx");
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=AvaPDF Self Test",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation,
            critical: false));
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(7));
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, PfxPassword));
        return path;
    }
}
