using System.Text;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using AvaPDF.Pdf.OfficeIMO;
using OfficeIMO.Pdf;

namespace AvaPDF.Signing.OfficeIMO;

/// <summary>Checks every signature and writes a readable report next to the source file.</summary>
public sealed class VerifySignaturesPdfHandler : PdfOperationHandler<VerifySignaturesPdfRequest>
{
    private readonly IPdfSignatureInspector? _inspector;

    public VerifySignaturesPdfHandler(IPdfSignatureInspector? inspector = null) => _inspector = inspector;

    public override PdfOperationKind Kind => PdfOperationKind.VerifySignatures;

    protected override async Task<PdfOperationResult> HandleAsync(
        VerifySignaturesPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var inspector = _inspector
            ?? throw new InvalidOperationException("当前宿主没有提供签名验证器，无法验证签名。");

        OfficePdf.Report(progress, 20, "正在读取签名信息");
        var report = await inspector.InspectAsync(request.Source, cancellationToken).ConfigureAwait(false);
        if (!report.HasSignatures)
        {
            OfficePdf.Report(progress, 100, "没有发现签名");
            return new PdfOperationResult([], "没有发现数字签名，未生成报告。");
        }

        OfficePdf.Report(progress, 60, "正在写出验证报告");
        var fileName = $"{OfficePdf.Stem(request.Source)}-signature-report.txt";
        var text = Describe(request.Source.Name, report);
        await OfficePdf.SaveTextAsync(text, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "验证完成");

        var trusted = report.TrustworthyCount;
        var message = trusted == report.Signatures.Count
            ? $"共 {report.Signatures.Count} 个签名，全部通过验证。"
            : $"共 {report.Signatures.Count} 个签名，{trusted} 个通过，{report.Signatures.Count - trusted} 个需要关注。";
        return PdfOperationResult.Single(fileName, message + "详情见报告。");
    }

    private static string Describe(string sourceName, PdfSignatureReport report)
    {
        var text = new StringBuilder();
        text.AppendLine($"===== 数字签名验证报告：{sourceName} =====");
        text.AppendLine($"生成时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        text.AppendLine($"签名数量：{report.Signatures.Count}（通过 {report.TrustworthyCount}）");
        text.AppendLine();

        for (var index = 0; index < report.Signatures.Count; index++)
        {
            var signature = report.Signatures[index];
            text.AppendLine($"--- 签名 {index + 1}：{signature.FieldName} ---");
            text.AppendLine($"结论：{(signature.IsTrustworthy ? "通过（数学有效、摘要一致、证书链有效）" : "需要关注")}");
            text.AppendLine($"签名人：{signature.SignerName ?? "(未提供)"}");
            text.AppendLine($"签名时间：{(signature.SigningTime is null ? "(未提供)" : signature.SigningTime.Value.ToString("yyyy-MM-dd HH:mm:ss zzz"))}");
            text.AppendLine($"用途/地点：{signature.Reason ?? "(未填写)"} / {signature.Location ?? "(未填写)"}");
            text.AppendLine($"签名字格式：{signature.SubFilter ?? "(未知)"}");
            text.AppendLine($"结构有效：{Yes(signature.IsStructurallyValid)}；覆盖整个文件：{Yes(signature.CoversWholeDocument)}");
            text.AppendLine($"数学签名：{Label(signature.MathematicalSignature)}");
            text.AppendLine($"摘要一致：{Label(signature.MessageDigest)}");
            text.AppendLine($"证书链：{Label(signature.CertificateChain)}");
            text.AppendLine($"吊销检查：{Label(signature.Revocation)}");
            text.AppendLine($"证书主题：{signature.SignerSubject ?? "(未内嵌证书)"}");
            text.AppendLine($"证书颁发者：{signature.SignerIssuer ?? "(未知)"}");
            text.AppendLine($"证书指纹：{signature.SignerThumbprint ?? "(未知)"}");
            if (signature.Findings.Count > 0)
            {
                text.AppendLine("诊断信息：");
                foreach (var finding in signature.Findings)
                {
                    text.AppendLine($"  - {finding}");
                }
            }

            text.AppendLine();
        }

        text.AppendLine("说明：本报告只验证签名值、摘要与证书链，未联网检查证书吊销状态，也未验证可信时间戳。");
        return text.ToString();
    }

    private static string Yes(bool value) => value ? "是" : "否";

    private static string Label(PdfSignatureValidationState state) => state switch
    {
        PdfSignatureValidationState.Valid => "通过",
        PdfSignatureValidationState.Invalid => "失败",
        PdfSignatureValidationState.Indeterminate => "无法判定",
        PdfSignatureValidationState.Error => "出错",
        _ => "未检查"
    };
}
