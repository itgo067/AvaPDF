using AvaPDF.Domain;
using AvaPDF.Desktop.ViewModels;
using Xunit;

namespace AvaPDF.Tests;

public sealed class HelpContentTests
{
    [Fact]
    public void Every_tool_has_a_tip()
    {
        foreach (var tool in PdfToolCatalog.Tools)
        {
            var tip = HelpContent.TipFor(tool.Kind);
            Assert.False(string.IsNullOrWhiteSpace(tip), $"{tool.Name} 缺少使用说明");
        }
    }

    [Fact]
    public void The_help_page_covers_every_tool_in_category_order()
    {
        Assert.Equal(PdfToolSearch.CategoryOrder, HelpContent.Groups.Select(group => group.Category).ToArray());

        // 帮助页与侧边栏用同一套分组顺序，逐组对比才准确。
        var expected = PdfToolSearch.Group(PdfToolCatalog.Tools)
            .SelectMany(group => group.Tools)
            .Select(tool => tool.Name)
            .ToArray();
        var documented = HelpContent.Groups.SelectMany(group => group.Tools).Select(tool => tool.Name).ToArray();
        Assert.Equal(expected, documented);
        Assert.Equal(PdfToolCatalog.Tools.Count, documented.Length);
    }

    [Fact]
    public void The_help_page_carries_a_few_standing_notes()
    {
        Assert.NotEmpty(HelpContent.Notes);
        Assert.Contains(HelpContent.Notes, note => note.Title.Contains("本机"));
        Assert.Contains(HelpContent.Notes, note => note.Title.Contains("签名"));
    }
}

public sealed class HelpViewModelTests
{
    [Fact]
    public void The_page_starts_with_every_tool()
    {
        var help = new HelpViewModel();

        Assert.Equal(HelpContent.Groups.Count, help.Groups.Count);
        Assert.True(help.HasResults);
        Assert.Equal($"共 {PdfToolCatalog.Tools.Count} 个工具", help.ResultSummary);
    }

    [Fact]
    public void Searching_filters_tools_and_keeps_the_category_headers()
    {
        var help = new HelpViewModel { SearchText = "签名" };

        var tools = help.Groups.SelectMany(group => group.Tools).Select(tool => tool.Name).ToArray();
        Assert.Contains("数字签名", tools);
        Assert.Contains("验证签名", tools);
        Assert.All(help.Groups, group => Assert.NotEmpty(group.Tools));
        Assert.DoesNotContain("合并 PDF", tools);
    }

    [Fact]
    public void Search_also_matches_the_tip_text()
    {
        // “白边”只出现在裁剪的提示里，不在名称或描述里。
        var help = new HelpViewModel { SearchText = "白边" };

        var tool = Assert.Single(help.Groups.SelectMany(group => group.Tools));
        Assert.Equal("裁剪页面", tool.Name);
    }

    [Fact]
    public void A_query_without_matches_shows_the_empty_state()
    {
        var help = new HelpViewModel { SearchText = "完全找不到的内容" };

        Assert.Empty(help.Groups);
        Assert.False(help.HasResults);
        Assert.Equal("匹配 0 个工具", help.ResultSummary);
    }

    [Fact]
    public void Clearing_restores_the_full_page()
    {
        var help = new HelpViewModel { SearchText = "密码" };
        Assert.NotEqual(HelpContent.Groups.Count, help.Groups.Count);

        help.ClearSearchCommand.Execute(null);

        Assert.Equal(string.Empty, help.SearchText);
        Assert.Equal(HelpContent.Groups.Count, help.Groups.Count);
    }

    [Fact]
    public void The_workspace_hides_while_help_or_settings_is_open()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        Assert.True(viewModel.IsWorkspaceVisible);

        viewModel.ShowHelp();
        Assert.False(viewModel.IsWorkspaceVisible);

        viewModel.ShowSettings();
        Assert.False(viewModel.IsWorkspaceVisible);

        viewModel.SelectToolCommand.Execute(PdfToolCatalog.Get(PdfOperationKind.Merge));
        Assert.True(viewModel.IsWorkspaceVisible);
    }

    [Fact]
    public void Help_and_settings_are_mutually_exclusive_and_close_on_tool_selection()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();

        viewModel.ShowHelp();
        Assert.True(viewModel.IsHelpVisible);
        Assert.False(viewModel.IsSettingsVisible);

        viewModel.ShowSettings();
        Assert.True(viewModel.IsSettingsVisible);
        Assert.False(viewModel.IsHelpVisible);

        viewModel.SelectToolCommand.Execute(PdfToolCatalog.Get(PdfOperationKind.Compress));

        Assert.False(viewModel.IsSettingsVisible);
        Assert.False(viewModel.IsHelpVisible);
    }
}
