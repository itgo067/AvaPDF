using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>Flattens the outline tree into a displayable list with 1-based levels.</summary>
public sealed class PdfBookmarkInspector : IPdfBookmarkInspector
{
    public async Task<PdfBookmarkOutline> InspectAsync(IPdfSource source, CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(source);
        var document = await OfficePdf.LoadAsync(source, cancellationToken).ConfigureAwait(false);
        return ReadOutline(document);
    }

    internal static PdfBookmarkOutline ReadOutline(PdfDocument document)
    {
        var entries = new List<PdfBookmarkEntry>();
        // 只读文档结构；文字层字体映射不支持时也不影响书签面板。
        Collect(document.Inspect().Outlines, entries, level: 1);
        return new PdfBookmarkOutline(entries);
    }

    private static void Collect(IEnumerable<PdfOutlineItem> items, ICollection<PdfBookmarkEntry> entries, int level)
    {
        foreach (var item in items)
        {
            entries.Add(new PdfBookmarkEntry(item.Title, level, item.PageNumber ?? 1));
            Collect(item.Children, entries, level + 1);
        }
    }
}

/// <summary>
/// Replaces, regenerates or clears the outline. Entries are attached by level: an entry becomes a child
/// of the nearest preceding entry with a smaller level, so gaps in the numbering are tolerated.
/// </summary>
public sealed class EditBookmarksPdfHandler : PdfOperationHandler<EditBookmarksPdfRequest>
{
    private const int MaximumLevel = 9;
    private const int MaximumEntries = 500;

    public override PdfOperationKind Kind => PdfOperationKind.EditBookmarks;

    protected override async Task<PdfOperationResult> HandleAsync(
        EditBookmarksPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        if (request.Mode is not (PdfBookmarkEditMode.Replace or PdfBookmarkEditMode.RebuildFromHeadings or PdfBookmarkEditMode.RemoveAll))
        {
            throw new ArgumentException("不支持的书签编辑方式。 ");
        }

        OfficePdf.Report(progress, 15, "正在读取 PDF");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        if (request.Mode == PdfBookmarkEditMode.Replace)
        {
            ValidateEntries(request.Bookmarks, pageCount);
        }

        OfficePdf.Report(progress, 45, "正在应用书签修改");
        var result = document.Bookmarks.Edit(session =>
        {
            foreach (var root in session.Roots.ToArray())
            {
                session.Remove(root.Id);
            }

            switch (request.Mode)
            {
                case PdfBookmarkEditMode.RemoveAll:
                    return;
                case PdfBookmarkEditMode.RebuildFromHeadings:
                    session.RebuildFromHeadings();
                    return;
                default:
                    AddEntries(session, request.Bookmarks);
                    return;
            }
        });

        var fileName = $"{OfficePdf.Stem(request.Source)}-bookmarks.pdf";
        OfficePdf.Report(progress, 80, "正在写入书签结果");
        await OfficePdf.SaveBytesAsync(result.ToBytes(), request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "书签更新完成");

        var count = CountEntries(result.Outlines);
        var message = request.Mode switch
        {
            PdfBookmarkEditMode.RemoveAll => "已删除全部书签。",
            PdfBookmarkEditMode.RebuildFromHeadings => $"已按正文标题重建 {count} 条书签。",
            _ => $"已写入 {count} 条书签。"
        };
        if (request.Mode == PdfBookmarkEditMode.RebuildFromHeadings && count == 0)
        {
            message += "文档里没有可识别的标题，书名签为空。";
        }

        return PdfOperationResult.Single(fileName, message);
    }

    private static void AddEntries(PdfBookmarkEditSession session, IReadOnlyList<PdfBookmarkEntry> entries)
    {
        var stack = new List<(int Level, string Id)>();
        foreach (var entry in entries)
        {
            while (stack.Count > 0 && stack[^1].Level >= entry.Level)
            {
                stack.RemoveAt(stack.Count - 1);
            }

            var parentId = stack.Count > 0 ? stack[^1].Id : null;
            var node = session.Add(entry.Title.Trim(), entry.PageNumber, parentId, null, true);
            stack.Add((entry.Level, node.Id));
        }
    }

    private static void ValidateEntries(IReadOnlyList<PdfBookmarkEntry> entries, int pageCount)
    {
        if (entries.Count == 0)
        {
            throw new ArgumentException("请至少保留一条书签。 ");
        }

        if (entries.Count > MaximumEntries)
        {
            throw new ArgumentException($"一次最多写入 {MaximumEntries} 条书签。 ");
        }

        if (entries[0].Level != 1)
        {
            throw new ArgumentException("第一条书签必须是第 1 级。 ");
        }

        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (string.IsNullOrWhiteSpace(entry.Title))
            {
                throw new ArgumentException($"第 {index + 1} 条书签的标题不能为空。 ");
            }

            if (entry.Level is < 1 or > MaximumLevel)
            {
                throw new ArgumentException($"第 {index + 1} 条书签的级别需在 1 到 {MaximumLevel} 之间。 ");
            }

            if (entry.PageNumber < 1 || entry.PageNumber > pageCount)
            {
                throw new ArgumentException($"第 {index + 1} 条书签的页码需在 1 到 {pageCount} 之间。 ");
            }
        }
    }

    private static int CountEntries(IReadOnlyList<PdfOutlineItem> items) =>
        items.Sum(item => 1 + CountEntries(item.Children));
}
