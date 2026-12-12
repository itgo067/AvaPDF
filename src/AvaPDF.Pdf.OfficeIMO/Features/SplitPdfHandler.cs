using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

public sealed class SplitPdfHandler : PdfOperationHandler<SplitPdfRequest>
{
    private const int MaximumBookmarkLevel = 9;

    public override PdfOperationKind Kind => PdfOperationKind.Split;

    protected override async Task<PdfOperationResult> HandleAsync(
        SplitPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        OfficePdf.Report(progress, 5, "正在读取 PDF");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var stem = OfficePdf.Stem(request.Source);

        var parts = request.Mode switch
        {
            PdfSplitMode.EveryPage => Untitled(document.Pages.Split(cancellationToken)),
            PdfSplitMode.PageCount => Untitled(document.Pages.Split(RequirePagesPerPart(request), cancellationToken)),
            PdfSplitMode.CustomRanges => Untitled(SplitByRanges(document, request, pageCount, cancellationToken)),
            PdfSplitMode.Bookmarks => SplitByBookmarks(document, request, pageCount, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(request), "不支持的拆分方式。 ")
        };

        var outputFiles = new List<string>(parts.Count);
        for (var index = 0; index < parts.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (part, title) = parts[index];
            var fileName = title is null
                ? $"{stem}-part-{index + 1:000}.pdf"
                : $"{stem}-{index + 1:00}-{title}.pdf";
            OfficePdf.Report(progress, 25 + index * 70.0 / parts.Count, $"正在保存第 {index + 1}/{parts.Count} 份");
            await OfficePdf.SaveAsync(part, request.Output, fileName, cancellationToken).ConfigureAwait(false);
            outputFiles.Add(fileName);
        }

        OfficePdf.Report(progress, 100, "拆分完成");
        return new PdfOperationResult(outputFiles, Describe(request, parts.Count));
    }

    private static int RequirePagesPerPart(SplitPdfRequest request)
    {
        if (request.PagesPerPart < 1)
        {
            throw new ArgumentException("每份页数必须大于 0。 ");
        }

        return request.PagesPerPart;
    }

    private static IReadOnlyList<PdfDocument> SplitByRanges(
        PdfDocument document,
        SplitPdfRequest request,
        int pageCount,
        CancellationToken cancellationToken)
    {
        PageRangeExpression.Resolve(request.PageRanges, pageCount);
        return document.Pages.Split(request.PageRanges!, cancellationToken);
    }

    /// <summary>
    /// 按书签拆分：每个目标级别的书签从它所在页开始，到下一个同级书签的前一页结束。
    /// 第一个书签之前的页会单独成为"前置页"，保证每一页都落到某一份里。
    /// </summary>
    private static IReadOnlyList<(PdfDocument Part, string? Title)> SplitByBookmarks(
        PdfDocument document,
        SplitPdfRequest request,
        int pageCount,
        CancellationToken cancellationToken)
    {
        if (request.BookmarkLevel is < 1 or > MaximumBookmarkLevel)
        {
            throw new ArgumentException($"书签级别需在 1 到 {MaximumBookmarkLevel} 之间。 ");
        }

        var level = request.BookmarkLevel;
        // 书签只需要文档结构，不读文字层：字体映射不支持时也能按书签拆分。
        var marks = Flatten(document.Inspect(options: null, cancellationToken: cancellationToken).Outlines)
            .Where(item => item.Level == level && item.PageNumber.HasValue)
            .Select(item => (Title: OfficePdf.SafeFileName(item.Title), Page: item.PageNumber!.Value))
            .Where(mark => mark.Page >= 1 && mark.Page <= pageCount)
            .OrderBy(mark => mark.Page)
            .GroupBy(mark => mark.Page)
            // 同一页上的多个书签无法各占一份，只取第一个标题。
            .Select(group => group.First())
            .ToList();

        if (marks.Count == 0)
        {
            throw new ArgumentException($"这份 PDF 没有第 {level} 级书签，无法按书签拆分。 ");
        }

        var sections = new List<(string Title, int FirstPage, int LastPage)>();
        if (marks[0].Page > 1)
        {
            sections.Add(("前置页", 1, marks[0].Page - 1));
        }

        for (var index = 0; index < marks.Count; index++)
        {
            var lastPage = index + 1 < marks.Count ? marks[index + 1].Page - 1 : pageCount;
            sections.Add((marks[index].Title, marks[index].Page, lastPage));
        }

        var ranges = string.Join(',', sections.Select(section => $"{section.FirstPage}-{section.LastPage}"));
        var parts = document.Pages.Split(ranges, cancellationToken);
        return parts
            .Select((part, index) => (part, index < sections.Count ? sections[index].Title : (string?)null))
            .ToArray();
    }

    private static IEnumerable<PdfOutlineItem> Flatten(IEnumerable<PdfOutlineItem> items)
    {
        foreach (var item in items)
        {
            yield return item;
            foreach (var child in Flatten(item.Children))
            {
                yield return child;
            }
        }
    }

    private static IReadOnlyList<(PdfDocument Part, string? Title)> Untitled(IReadOnlyList<PdfDocument> documents) =>
        documents.Select(part => (part, (string?)null)).ToArray();

    private static string Describe(SplitPdfRequest request, int count) => request.Mode switch
    {
        PdfSplitMode.Bookmarks => $"已按第 {request.BookmarkLevel} 级书签拆分为 {count} 个 PDF 文件。",
        _ => $"已生成 {count} 个 PDF 文件。"
    };
}
