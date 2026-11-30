using AvaPDF.Domain;
using Xunit;

namespace AvaPDF.Tests;

public sealed class PdfToolSearchTests
{
    [Fact]
    public void An_empty_query_returns_every_tool()
    {
        Assert.Equal(PdfToolCatalog.Tools.Count, PdfToolSearch.Find(null).Count);
        Assert.Equal(PdfToolCatalog.Tools.Count, PdfToolSearch.Find("   ").Count);
    }

    [Theory]
    [InlineData("拆分", PdfOperationKind.Split)]
    [InlineData("merge", PdfOperationKind.Merge)]
    [InlineData("去密码", PdfOperationKind.Decrypt)]
    [InlineData("盖章", PdfOperationKind.SignPdf)]
    [InlineData("验签", PdfOperationKind.VerifySignatures)]
    [InlineData("白边", PdfOperationKind.Crop)]
    [InlineData("脱敏", PdfOperationKind.Redact)]
    [InlineData("大纲", PdfOperationKind.EditBookmarks)]
    [InlineData("扁平化", PdfOperationKind.FillForm)]
    [InlineData("抠图", PdfOperationKind.ExtractImages)]
    public void Aliases_find_the_expected_tool(string query, PdfOperationKind expected)
    {
        var matches = PdfToolSearch.Find(query);

        Assert.Contains(matches, tool => tool.Kind == expected);
    }

    [Fact]
    public void Several_terms_must_all_match()
    {
        var matches = PdfToolSearch.Find("提取 图片");

        var tool = Assert.Single(matches);
        Assert.Equal(PdfOperationKind.ExtractImages, tool.Kind);
    }

    [Fact]
    public void Search_ignores_case()
    {
        var matches = PdfToolSearch.Find("WORD");

        Assert.Contains(matches, tool => tool.Kind == PdfOperationKind.WordToPdf);
    }

    [Fact]
    public void A_category_name_lists_its_tools()
    {
        var matches = PdfToolSearch.Find("导出");

        Assert.Equal(
            [PdfOperationKind.PdfToImage, PdfOperationKind.ExtractImages],
            matches.Select(tool => tool.Kind).ToArray());
    }

    [Fact]
    public void A_query_without_matches_returns_nothing()
    {
        Assert.Empty(PdfToolSearch.Find("完全没有的功能"));
    }

    [Fact]
    public void Every_tool_carries_keywords_and_is_findable_by_its_first_one()
    {
        foreach (var tool in PdfToolCatalog.Tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Keywords), $"{tool.Name} 缺少关键词");

            var firstKeyword = tool.Keywords!.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            Assert.Contains(PdfToolSearch.Find(firstKeyword), match => match.Kind == tool.Kind);
        }
    }

    [Fact]
    public void Groups_follow_the_declared_category_order()
    {
        var groups = PdfToolSearch.Group(PdfToolCatalog.Tools);

        Assert.Equal(PdfToolSearch.CategoryOrder, groups.Select(group => group.Category).ToArray());
        Assert.Equal(PdfToolCatalog.Tools.Count, groups.Sum(group => group.Tools.Count));
    }

    [Fact]
    public void Grouping_keeps_a_stable_order_inside_a_category()
    {
        var groups = PdfToolSearch.Group(PdfToolCatalog.Tools);
        var pageTools = groups.Single(group => group.Category == "页面工具");

        Assert.Equal(
            [PdfOperationKind.Merge, PdfOperationKind.Split, PdfOperationKind.Extract, PdfOperationKind.Delete,
             PdfOperationKind.Rotate, PdfOperationKind.Reorder, PdfOperationKind.Crop],
            pageTools.Tools.Select(tool => tool.Kind).ToArray());
    }

    [Fact]
    public void Unknown_categories_are_appended_after_the_known_ones()
    {
        PdfToolDescriptor[] tools =
        [
            new(PdfOperationKind.Merge, "自定义", "说明", "我的分类", "自"),
            .. PdfToolCatalog.Tools
        ];

        var groups = PdfToolSearch.Group(tools);

        Assert.Equal("我的分类", groups[^1].Category);
    }
}
