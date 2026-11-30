using System.Text.RegularExpressions;
using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>
/// Finds text with keywords or regular expressions and paints it out.
/// The visual black box alone does not remove anything, so the handler uses the verified apply path:
/// the library re-inspects the produced bytes and the result carries that verdict into the message.
/// </summary>
public sealed class RedactPdfHandler : PdfOperationHandler<RedactPdfRequest>
{
    private const int MaximumPatterns = 50;
    private const int MaximumPatternLength = 200;

    public override PdfOperationKind Kind => PdfOperationKind.Redact;

    protected override async Task<PdfOperationResult> HandleAsync(
        RedactPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        if (request.Match is not (PdfRedactionMode.Literal or PdfRedactionMode.Regex))
        {
            throw new ArgumentException("不支持的匹配方式。 ");
        }

        var patterns = ParsePatterns(request.Patterns);
        if (patterns.Count == 0)
        {
            throw new ArgumentException("请输入要涂黑的关键词，每行一个。 ");
        }

        OfficePdf.Report(progress, 10, "正在读取 PDF");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var pages = PageRangeExpression.Resolve(request.PageRanges, pageCount, allowEmpty: true, distinct: true);

        var search = new PdfRedactionSearchOptions
        {
            MatchCase = request.MatchCase,
            CancellationToken = cancellationToken
        };
        if (!string.IsNullOrWhiteSpace(request.PageRanges))
        {
            foreach (var page in pages)
            {
                search.PageNumbers.Add(page);
            }
        }

        if (request.Match == PdfRedactionMode.Regex)
        {
            // 先自己编译一遍，正则写错时给出明确提示而不是让搜索阶段抛底层异常。
            foreach (var pattern in patterns)
            {
                try
                {
                    _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
                }
                catch (ArgumentException exception)
                {
                    throw new ArgumentException($"正则表达式“{pattern}”无效：{exception.Message}", exception);
                }
            }

            search.AddRegex(patterns.ToArray());
        }
        else
        {
            search.AddLiteral(patterns.ToArray());
        }

        OfficePdf.Report(progress, 30, "正在查找匹配内容");
        var plan = document.Redactions.Search(search, null, null);
        if (!plan.HasMatches)
        {
            OfficePdf.Report(progress, 100, "没有找到匹配内容");
            return new PdfOperationResult([], $"没有找到需要涂黑的内容（{patterns.Count} 条规则），未生成文件。");
        }

        OfficePdf.Report(progress, 55, $"正在涂黑 {plan.Areas.Count} 处匹配");
        var applied = document.Redactions.ApplyWithEvidence(
            plan,
            new PdfRedactionApplyOptions { FillColor = PdfColor.Black, CancellationToken = cancellationToken },
            null,
            null,
            null);

        var fileName = $"{OfficePdf.Stem(request.Source)}-redacted.pdf";
        OfficePdf.Report(progress, 85, "正在写入脱敏结果");
        await OfficePdf.SaveBytesAsync(applied.Pdf, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "脱敏完成");

        var areaCount = plan.Areas.Count;
        var verdict = applied.IsVerified
            ? "写入后复核：未发现残留匹配。"
            : "写入后复核未通过，请人工检查产物。";
        return PdfOperationResult.Single(fileName, $"已涂黑 {areaCount} 处匹配（{patterns.Count} 条规则）。{verdict}");
    }

    /// <summary>One pattern per line; semicolons and commas also separate entries.</summary>
    private static List<string> ParsePatterns(string patterns)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in patterns.Split(['\r', '\n', ';', '；', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (candidate.Length > MaximumPatternLength)
            {
                throw new ArgumentException($"单条规则不能超过 {MaximumPatternLength} 个字符。 ");
            }

            if (seen.Add(candidate))
            {
                result.Add(candidate);
            }

            if (result.Count > MaximumPatterns)
            {
                throw new ArgumentException($"一次最多支持 {MaximumPatterns} 条规则。 ");
            }
        }

        return result;
    }
}
