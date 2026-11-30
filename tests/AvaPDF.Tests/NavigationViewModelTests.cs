using AvaPDF.Application.Operations;
using AvaPDF.Desktop;
using AvaPDF.Desktop.Services;
using AvaPDF.Desktop.ViewModels;
using AvaPDF.Domain;
using Avalonia.Controls;
using Ursa.Controls;
using Xunit;

namespace AvaPDF.Tests;

public sealed class NavigationViewModelTests
{
    [Fact]
    public void NavMenu_uses_real_items_and_keeps_selection_across_categories()
    {
        var viewModel = CreateViewModel();
        var optimize = PdfToolCatalog.Get(PdfOperationKind.Optimize);
        var watermark = PdfToolCatalog.Get(PdfOperationKind.Watermark);

        viewModel.SelectToolCommand.Execute(optimize);
        Assert.Same(optimize, viewModel.SelectedTool);
        Assert.Same(optimize, viewModel.Workspace.CurrentTool);

        // 只有当前工具所在的分组展开；分组标题带计数，条目标题带图标字符。
        // 固定段（收藏 / 最近使用）总是展开，这里只检查分类分组只有一个展开。
        var categoryGroups = viewModel.ToolCategories
            .Where(item => item.Header?.ToString()?.StartsWith("收藏") != true
                && item.Header?.ToString()?.StartsWith("最近使用") != true)
            .ToArray();
        Assert.Single(categoryGroups, category => !category.IsVerticalCollapsed);
        var securityCategory = viewModel.ToolCategories.Single(item => item.Header?.ToString()?.StartsWith("安全与信息") == true);
        var watermarkItem = securityCategory.ItemsSource!.Cast<NavMenuItem>()
            .Single(item => item.Header?.ToString()?.EndsWith("添加水印") == true);
        Assert.Same(watermark, watermarkItem.CommandParameter);
        // 条目图标是按分类着色的色块，而不是纯文字。
        var icon = Assert.IsType<Border>(watermarkItem.Icon);
        Assert.Same(ToolCategoryPalette.Soft("安全与信息"), icon.Background);

        viewModel.SelectedNavigationNode = watermarkItem;
        Assert.Same(watermark, viewModel.SelectedTool);
        Assert.Same(watermark, viewModel.Workspace.CurrentTool);
    }

    [Fact]
    public async Task Startup_file_is_loaded_after_tool_initialization()
    {
        var viewModel = CreateViewModel();
        var directory = Directory.CreateTempSubdirectory();
        var path = Path.Combine(directory.FullName, "sample file.pdf");
        File.WriteAllText(path, "%PDF-1.4\n");

        await viewModel.ApplyStartupOptions(new StartupOptions([path], PdfOperationKind.Optimize));

        Assert.Equal(PdfOperationKind.Optimize, viewModel.SelectedTool.Kind);
        var file = Assert.Single(viewModel.Workspace.Files);
        Assert.Equal(path, file.Path);
    }

    private static MainWindowViewModel CreateViewModel() => new(
        new PdfJobService([]),
        new FakeFileDialogService(),
        new FakeShellService(),
        new FakeThemeService());

    private sealed class FakeFileDialogService : IFileDialogService
    {
        public Task<IReadOnlyList<string>> PickFilesAsync(PdfInputKind inputKind, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<string?> PickFolderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<string?> PickFileAsync(
            string title,
            string filterName,
            string[] patterns,
            CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    }

    private sealed class FakeShellService : IShellService
    {
        public void OpenFolder(string path)
        {
        }

        public void OpenFile(string path)
        {
        }
    }

    private sealed class FakeThemeService : IThemeService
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
