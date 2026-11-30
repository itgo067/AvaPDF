namespace AvaPDF.Domain;

/// <summary>
/// Search and grouping rules for the tool catalogue. Kept in the domain so the desktop,
/// a future web host and the tests all agree on what "匹配" means.
/// </summary>
public static class PdfToolSearch
{
    /// <summary>Display order of the sidebar groups; unknown categories come last, alphabetically.</summary>
    public static IReadOnlyList<string> CategoryOrder { get; } =
    [
        "页面工具",
        "优化与转换",
        "导出",
        "文档转换",
        "安全与信息",
        "表单与书签"
    ];

    /// <summary>
    /// Every whitespace-separated term must match somewhere: name, description, category or keywords.
    /// An empty query returns the whole catalogue.
    /// </summary>
    public static IReadOnlyList<PdfToolDescriptor> Find(string? query, IReadOnlyList<PdfToolDescriptor>? tools = null)
    {
        var source = tools ?? PdfToolCatalog.Tools;
        if (string.IsNullOrWhiteSpace(query))
        {
            return source;
        }

        var terms = query.Split([' ', '\t', '，', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0)
        {
            return source;
        }

        return source
            .Where(tool => terms.All(term => Matches(tool, term)))
            .ToArray();
    }

    /// <summary>Groups tools by category in display order, with a stable order inside each group.</summary>
    public static IReadOnlyList<ToolGroup> Group(IReadOnlyList<PdfToolDescriptor> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);

        var lookup = tools.ToList();
        var groups = new List<ToolGroup>();
        foreach (var category in CategoryOrder)
        {
            var members = lookup.Where(tool => string.Equals(tool.Category, category, StringComparison.Ordinal)).ToArray();
            if (members.Length > 0)
            {
                groups.Add(new ToolGroup(category, members));
                lookup.RemoveAll(tool => string.Equals(tool.Category, category, StringComparison.Ordinal));
            }
        }

        foreach (var group in lookup.GroupBy(tool => tool.Category).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            groups.Add(new ToolGroup(group.Key, group.ToArray()));
        }

        return groups;
    }

    private static bool Matches(PdfToolDescriptor tool, string term) =>
        tool.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
        || tool.Description.Contains(term, StringComparison.OrdinalIgnoreCase)
        || tool.Category.Contains(term, StringComparison.OrdinalIgnoreCase)
        || (tool.Keywords?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false);
}

public sealed record ToolGroup(string Category, IReadOnlyList<PdfToolDescriptor> Tools);
