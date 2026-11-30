using AvaPDF.Domain;
using AvaPDF.Desktop.ViewModels;
using Xunit;

namespace AvaPDF.Tests;

public sealed class ToolSidebarTests
{
    [Fact]
    public void The_sidebar_lists_every_tool_grouped_in_order()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();

        Assert.Equal(PdfToolSearch.CategoryOrder, viewModel.ToolCategories.Select(group => group.Header?.ToString()?.Split("   ")[0] ?? string.Empty).ToArray());
        Assert.Equal($"工具箱  /  {PdfToolCatalog.Tools.Count}", viewModel.ToolCountText);
        Assert.True(viewModel.HasToolResults);
        // 只展开当前工具所在的分组。
        var expanded = viewModel.ToolCategories.Where(group => !group.IsVerticalCollapsed).ToArray();
        Assert.Single(expanded);
        Assert.Contains(expanded[0].ItemsSource!.Cast<Ursa.Controls.NavMenuItem>(),
            item => item.CommandParameter is PdfToolDescriptor { Kind: var kind } && kind == viewModel.SelectedTool.Kind);
    }

    [Fact]
    public void Searching_filters_groups_and_expands_them()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();

        viewModel.ToolSearchText = "签名";

        Assert.Equal("搜索结果  /  2", viewModel.ToolCountText);
        Assert.All(viewModel.ToolCategories, group => Assert.False(group.IsVerticalCollapsed));
        var tools = viewModel.ToolCategories
            .SelectMany(group => group.ItemsSource!.Cast<Ursa.Controls.NavMenuItem>())
            .Select(item => (PdfToolDescriptor)item.CommandParameter!)
            .ToArray();
        Assert.Contains(tools, tool => tool.Kind == PdfOperationKind.SignPdf);
        Assert.Contains(tools, tool => tool.Kind == PdfOperationKind.VerifySignatures);
    }

    [Fact]
    public void A_search_without_matches_shows_the_empty_state()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();

        viewModel.ToolSearchText = "没有这个功能";

        Assert.Empty(viewModel.ToolCategories);
        Assert.False(viewModel.HasToolResults);
        Assert.Equal("搜索结果  /  0", viewModel.ToolCountText);
    }

    [Fact]
    public void Clearing_the_search_restores_the_full_list()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        viewModel.ToolSearchText = "裁剪";
        Assert.Equal("搜索结果  /  1", viewModel.ToolCountText);

        viewModel.ClearToolSearchCommand.Execute(null);

        Assert.Equal(string.Empty, viewModel.ToolSearchText);
        Assert.Equal($"工具箱  /  {PdfToolCatalog.Tools.Count}", viewModel.ToolCountText);
    }

    [Fact]
    public void Selecting_a_tool_from_search_keeps_the_filter()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        viewModel.ToolSearchText = "水印";
        var item = viewModel.ToolCategories
            .SelectMany(group => group.ItemsSource!.Cast<Ursa.Controls.NavMenuItem>())
            .First(node => node.CommandParameter is PdfToolDescriptor { Kind: PdfOperationKind.Watermark });

        ((CommunityToolkit.Mvvm.Input.IRelayCommand)item.Command!).Execute(item.CommandParameter);

        Assert.Equal(PdfOperationKind.Watermark, viewModel.SelectedTool.Kind);
        // 搜索框里还有内容，筛选不该被选中动作清掉。
        Assert.Equal("水印", viewModel.ToolSearchText);
        Assert.Equal("搜索结果  /  1", viewModel.ToolCountText);
    }

    [Fact]
    public void Group_headers_show_how_many_tools_they_hold()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        var groups = PdfToolSearch.Group(PdfToolCatalog.Tools);

        for (var index = 0; index < groups.Count; index++)
        {
            Assert.Equal($"{groups[index].Category}   {groups[index].Tools.Count}", viewModel.ToolCategories[index].Header?.ToString());
        }
    }
}
