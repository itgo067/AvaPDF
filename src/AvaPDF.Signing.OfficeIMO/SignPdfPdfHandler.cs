using AvaPDF.Application.Common;
using AvaPDF.Pdf.OfficeIMO;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Drawing;
using OfficeIMO.Pdf;

namespace AvaPDF.Signing.OfficeIMO;

/// <summary>
/// Signs a PDF with a PKCS#12 certificate, optionally drawing a visible signature box (with an optional
/// seal image) in a page corner. After writing, the result is verified again and that verdict is reported,
/// so a signature that would not validate never silently ships.
/// </summary>
public sealed class SignPdfPdfHandler : PdfOperationHandler<SignPdfRequest>
{
    private const double PointsPerMillimeter = 72.0 / 25.4;
    private const double CornerMarginPoints = 15 * PointsPerMillimeter;
    private const long MaximumSealBytes = 8L * 1024 * 1024;

    private readonly IPdfSignatureCryptographyProvider? _provider;

    public SignPdfPdfHandler(IPdfSignatureCryptographyProvider? provider = null) => _provider = provider;

    public override PdfOperationKind Kind => PdfOperationKind.SignPdf;

    protected override async Task<PdfOperationResult> HandleAsync(
        SignPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        if (string.IsNullOrWhiteSpace(request.PfxPath))
        {
            throw new ArgumentException("请选择签名用的证书文件（.pfx / .p12）。 ");
        }

        if (request.Visible)
        {
            if (request.PageNumber < 1)
            {
                throw new ArgumentException("可见签字框的页码必须大于 0。 ");
            }

            if (request.WidthMillimeters is < 10 or > 300 || request.HeightMillimeters is < 5 or > 300)
            {
                throw new ArgumentException("可见签字框的尺寸不合理（宽 10–300 毫米，高 5–300 毫米）。 ");
            }
        }

        OfficePdf.Report(progress, 10, "正在读取证书");
        using var signer = PfxExternalSigner.Load(request.PfxPath, request.Password);

        OfficePdf.Report(progress, 25, "正在读取 PDF");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);

        var options = new PdfExternalSignatureOptions
        {
            Profile = PdfSignatureProfile.Approval,
            SubFilter = PdfExternalSignatureSubFilter.DetachedCms,
            Name = signer.Name,
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
            Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim(),
            SigningTime = DateTimeOffset.Now,
            CancellationToken = cancellationToken
        };

        if (request.Visible)
        {
            if (request.PageNumber > pageCount)
            {
                throw new ArgumentException($"可见签字框的页码需在 1 到 {pageCount} 之间。 ");
            }

            options.VisibleAppearance = BuildAppearance(document, request, signer, cancellationToken);
        }

        OfficePdf.Report(progress, 45, "正在生成签名");
        PdfExternalSignatureCompletion completion;
        try
        {
            completion = document.Security.SignExternal(signer, options);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            throw new InvalidOperationException($"签名失败：{exception.Message}", exception);
        }

        OfficePdf.Report(progress, 75, "正在自检签名结果");
        var verdict = SelfCheck(completion.Pdf, cancellationToken);

        var fileName = $"{OfficePdf.Stem(request.Source)}-signed.pdf";
        OfficePdf.Report(progress, 90, "正在写入签名文件");
        await OfficePdf.SaveBytesAsync(completion.Pdf, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "签名完成");

        var message = $"已用「{signer.Name}」签名";
        if (request.Visible)
        {
            message += $"，第 {request.PageNumber} 页带可见签字框";
            if (!string.IsNullOrWhiteSpace(request.SealImagePath))
            {
                message += "（含印章图）";
            }
        }

        message += $"；自检：{verdict}。签名后任何修改都会使签名失效。";
        return PdfOperationResult.Single(fileName, message);
    }

    private PdfVisibleSignatureAppearanceOptions BuildAppearance(
        PdfDocument document,
        SignPdfRequest request,
        PfxExternalSigner signer,
        CancellationToken cancellationToken)
    {
        // 可见签字框只需要页面尺寸，不读文字层；字体映射不支持的 PDF 也能签名。
        var page = OfficePdf.GetPageGeometry(document, cancellationToken)
            .First(candidate => candidate.PageNumber == request.PageNumber);
        var width = request.WidthMillimeters * PointsPerMillimeter;
        var height = request.HeightMillimeters * PointsPerMillimeter;
        var (x, y) = request.Corner switch
        {
            PdfSignatureCorner.BottomLeft => (CornerMarginPoints, CornerMarginPoints),
            PdfSignatureCorner.TopRight => (page.Width - CornerMarginPoints - width, page.Height - CornerMarginPoints - height),
            PdfSignatureCorner.TopLeft => (CornerMarginPoints, page.Height - CornerMarginPoints - height),
            _ => (page.Width - CornerMarginPoints - width, CornerMarginPoints)
        };

        var text = string.IsNullOrWhiteSpace(request.VisibleText) ? signer.Name : request.VisibleText.Trim();
        var font = ResolveSignatureFont();
        var hasSeal = !string.IsNullOrWhiteSpace(request.SealImagePath);
        if (font is null && string.IsNullOrWhiteSpace(text) == false && !hasSeal)
        {
            throw new InvalidOperationException("可见签字框需要系统字体来绘制文字，当前系统没有找到可用字体；请改用只放印章图的方式，或安装一个中文字体。");
        }

        var appearance = new PdfVisibleSignatureAppearanceOptions
        {
            PageNumber = request.PageNumber,
            X = Math.Max(0, x),
            Y = Math.Max(0, y),
            Width = width,
            Height = height,
            Text = text,
            ShowText = font is not null && !string.IsNullOrWhiteSpace(text),
            Font = font,
            FontSize = Math.Min(10, Math.Max(6, height / 4)),
            ShowBackground = true,
            BackgroundColor = PdfColor.White,
            ShowBorder = true,
            BorderColor = PdfColor.FromRgb(90, 90, 90),
            TextColor = PdfColor.FromRgb(40, 40, 40)
        };

        if (!string.IsNullOrWhiteSpace(request.SealImagePath))
        {
            if (!File.Exists(request.SealImagePath))
            {
                throw new ArgumentException("找不到印章图片。 ");
            }

            var info = new FileInfo(request.SealImagePath);
            if (info.Length > MaximumSealBytes)
            {
                throw new ArgumentException("印章图片超过 8 MiB。 ");
            }

            appearance.ImageBytes = File.ReadAllBytes(request.SealImagePath);
            appearance.ImageFit = OfficeImageFit.Contain;
        }

        return appearance;
    }

    private static PdfEmbeddedFont? ResolveSignatureFont()
    {
        foreach (var family in new[] { "Microsoft YaHei", "SimHei", "DengXian", "Noto Sans CJK SC", "WenQuanYi Zen Hei", "Arial", "DejaVu Sans" })
        {
            if (PdfEmbeddedFontFamily.TryFromSystem(family, out var resolved) && resolved?.Regular is { Length: > 0 })
            {
                return new PdfEmbeddedFont(PdfStandardFont.Helvetica, resolved.Regular, resolved.FamilyName);
            }
        }

        return null;
    }

    private string SelfCheck(byte[] signedPdf, CancellationToken cancellationToken)
    {
        if (_provider is null)
        {
            return "未配置验证器，未做自检";
        }

        try
        {
            var report = PdfSignatureInspector.Read(PdfDocument.Load(signedPdf), _provider, cancellationToken);
            if (!report.HasSignatures)
            {
                return "未找到刚写入的签名";
            }

            return report.TrustworthyCount == report.Signatures.Count
                ? "签名验证通过"
                : "签名验证未完全通过，请人工复核";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return $"自检失败（{exception.Message}）";
        }
    }
}
