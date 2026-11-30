using AvaPDF.Application.Operations;
using AvaPDF.Desktop;
using AvaPDF.Desktop.Services;
using AvaPDF.Desktop.ViewModels;
using AvaPDF.Domain;
using Ursa.Controls;
using Xunit;

namespace AvaPDF.Tests;

public sealed class ToolPinnedSectionTests
{
    [Fact]
    public void A_fresh_sidebar_has_no_pinned_sections()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();

        Assert.Null(PinnedGroupOrNull(viewModel, "收藏"));
        Assert.Null(PinnedGroupOrNull(viewModel, "最近使用"));
        Assert.Equal(
            PdfToolSearch.Group(PdfToolCatalog.Tools).Select(group => group.Category).ToArray(),
            viewModel.ToolCategories.Select(Header).ToArray());
    }

    [Fact]
    public void Favourite_and_recent_sections_sit_above_the_categories()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        viewModel.SelectToolCommand.Execute(PdfToolCatalog.Get(PdfOperationKind.Compress));
        viewModel.ToggleCurrentToolFavoriteCommand.Execute(null);

        Assert.Equal(["收藏", "最近使用", "页面工具"], viewModel.ToolCategories.Take(3).Select(Header).ToArray());
        Assert.Equal("★", viewModel.FavoriteGlyph);
        Assert.True(viewModel.IsCurrentToolFavorite);
    }

    [Fact]
    public void Selecting_another_tool_moves_it_to_the_front_of_recent()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();

        viewModel.SelectToolCommand.Execute(PdfToolCatalog.Get(PdfOperationKind.Compress));
        viewModel.SelectToolCommand.Execute(PdfToolCatalog.Get(PdfOperationKind.Redact));

        Assert.Equal([PdfOperationKind.Redact, PdfOperationKind.Compress], PinnedKinds(PinnedGroup(viewModel, "最近使用")));
    }

    [Fact]
    public void Recent_section_keeps_at_most_five_entries()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        foreach (var kind in new[]
                 {
                     PdfOperationKind.Merge, PdfOperationKind.Split, PdfOperationKind.Crop,
                     PdfOperationKind.Redact, PdfOperationKind.SignPdf, PdfOperationKind.Compress,
                     PdfOperationKind.Watermark
                 })
        {
            viewModel.SelectToolCommand.Execute(PdfToolCatalog.Get(kind));
        }

        var kinds = PinnedKinds(PinnedGroup(viewModel, "最近使用"));

        Assert.Equal(5, kinds.Count);
        Assert.Equal(PdfOperationKind.Watermark, kinds[0]);
        Assert.DoesNotContain(PdfOperationKind.Merge, kinds);
    }

    [Fact]
    public void Search_filters_the_pinned_sections_too()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        viewModel.SelectToolCommand.Execute(PdfToolCatalog.Get(PdfOperationKind.SignPdf));
        viewModel.ToggleCurrentToolFavoriteCommand.Execute(null);

        viewModel.ToolSearchText = "水印";

        // 收藏与最近使用里都只有「数字签名」，与“水印”不匹配，两个固定段都应隐藏。
        Assert.Null(PinnedGroupOrNull(viewModel, "收藏"));
        Assert.Null(PinnedGroupOrNull(viewModel, "最近使用"));
        Assert.Equal("搜索结果  /  1", viewModel.ToolCountText);
    }

    [Fact]
    public void Favourites_and_recent_survive_a_restart()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var first = CreateViewModel(new ToolPreferencesService(directory.FullName));
            first.SelectToolCommand.Execute(PdfToolCatalog.Get(PdfOperationKind.Crop));
            first.ToggleCurrentToolFavoriteCommand.Execute(null);

            var second = CreateViewModel(new ToolPreferencesService(directory.FullName));

            Assert.Equal([PdfOperationKind.Crop], PinnedKinds(PinnedGroup(second, "收藏")));
            Assert.Equal([PdfOperationKind.Crop], PinnedKinds(PinnedGroup(second, "最近使用")));
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public void Unfavouriting_removes_the_section_again()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        viewModel.ToggleCurrentToolFavoriteCommand.Execute(null);
        Assert.NotNull(PinnedGroupOrNull(viewModel, "收藏"));

        viewModel.ToggleCurrentToolFavoriteCommand.Execute(null);

        Assert.Null(PinnedGroupOrNull(viewModel, "收藏"));
        Assert.False(viewModel.IsCurrentToolFavorite);
        Assert.Equal("☆", viewModel.FavoriteGlyph);
    }

    [Fact]
    public void The_sidebar_keeps_highlighting_the_selected_tool_after_a_rebuild()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        viewModel.SelectToolCommand.Execute(PdfToolCatalog.Get(PdfOperationKind.Crop));

        var selected = Assert.IsType<NavMenuItem>(viewModel.SelectedNavigationNode);
        Assert.Equal(PdfOperationKind.Crop, ((PdfToolDescriptor)selected.CommandParameter!).Kind);
    }

    private static MainWindowViewModel CreateViewModel(IToolPreferencesService preferences) => new(
        new PdfJobService([]),
        new NoopDialogs(),
        new NoopShell(),
        new NoopTheme(),
        toolPreferences: preferences);

    private static string Header(NavMenuItem item) => item.Header?.ToString()?.Split("   ")[0] ?? string.Empty;

    private static NavMenuItem PinnedGroup(MainWindowViewModel viewModel, string title) =>
        PinnedGroupOrNull(viewModel, title) ?? throw new Xunit.Sdk.XunitException($"侧边栏没有“{title}”分组");

    private static NavMenuItem? PinnedGroupOrNull(MainWindowViewModel viewModel, string title) =>
        viewModel.ToolCategories.FirstOrDefault(item => Header(item) == title);

    private static IReadOnlyList<PdfOperationKind> PinnedKinds(NavMenuItem group) =>
        (group.ItemsSource?.Cast<NavMenuItem>() ?? [])
        .Select(item => ((PdfToolDescriptor)item.CommandParameter!).Kind)
        .ToArray();

    private sealed class NoopDialogs : IFileDialogService
    {
        public Task<IReadOnlyList<string>> PickFilesAsync(PdfInputKind inputKind, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<string?> PickFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task<string?> PickFileAsync(string title, string filterName, string[] patterns, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    private sealed class NoopShell : IShellService
    {
        public void OpenFolder(string path)
        {
        }

        public void OpenFile(string path)
        {
        }
    }

    private sealed class NoopTheme : IThemeService
    {
        public AppThemeMode CurrentMode => AppThemeMode.System;

        public void ApplySavedTheme()
        {
        }

        public void SetTheme(AppThemeMode mode)
        {
        }
    }
}
