using AvaPDF.Application.Operations;
using AvaPDF.Desktop;
using AvaPDF.Desktop.ViewModels;
using AvaPDF.Domain;
using Xunit;

namespace AvaPDF.Tests;

public sealed class RotationPreviewViewModelTests
{
    [Fact]
    public async Task Detection_fills_the_preview_and_run_applies_the_ticked_pages()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "mixed.pdf");
            await File.WriteAllBytesAsync(path, RotationFixtures.CreateMixedPdf());
            var (viewModel, workspace) = await OpenRotationWorkspaceAsync(path, directory.FullName);

            await workspace.DetectRotationCommand.ExecuteAsync(null);

            Assert.True(workspace.HasRotationPages);
            Assert.Equal(2, workspace.RotationPages.Count);
            Assert.Equal(0, workspace.RotationPages[0].SelectedAction.Degrees);
            // 文字层给出的建议默认已选中。
            Assert.Equal(90, workspace.RotationPages[1].SelectedAction.Degrees);

            await workspace.RunCommand.ExecuteAsync(null);

            var output = Assert.Single(workspace.OutputFiles);
            var rotations = RotationFixtures.Rotations(await File.ReadAllBytesAsync(output));
            Assert.Equal([0, 90], rotations);
            Assert.Equal(string.Empty, workspace.ErrorMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task A_sideways_scan_is_left_untouched_until_the_user_picks_a_direction()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "scan.pdf");
            await File.WriteAllBytesAsync(path, RotationFixtures.CreateScannedPdf(rotatePage: true));
            var (_, workspace) = await OpenRotationWorkspaceAsync(path, directory.FullName);

            await workspace.DetectRotationCommand.ExecuteAsync(null);

            var page = Assert.Single(workspace.RotationPages);
            Assert.True(page.IsSuspect);
            Assert.Equal(0, page.SelectedAction.Degrees);

            // 没有勾选任何页面时不生成文件，也不改动源文件。
            await workspace.RunCommand.ExecuteAsync(null);
            Assert.Empty(workspace.OutputFiles);
            Assert.Contains("保持原样", workspace.StatusMessage);

            // 用户选定方向后才会真正旋转：页面原本带着 /Rotate 90，再补 270 就回到正立。
            page.SelectedAction = page.Actions.Single(action => action.Degrees == 270);
            await workspace.RunCommand.ExecuteAsync(null);

            var output = Assert.Single(workspace.OutputFiles);
            var rotations = RotationFixtures.Rotations(await File.ReadAllBytesAsync(output));
            Assert.Equal([0], rotations);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Changing_the_page_range_clears_a_stale_preview()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "mixed.pdf");
            await File.WriteAllBytesAsync(path, RotationFixtures.CreateMixedPdf());
            var (_, workspace) = await OpenRotationWorkspaceAsync(path, directory.FullName);
            await workspace.DetectRotationCommand.ExecuteAsync(null);
            Assert.True(workspace.HasRotationPages);

            workspace.PageRanges = "1";

            Assert.False(workspace.HasRotationPages);
            Assert.Empty(workspace.RotationPages);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Upright_pages_produce_no_output_file()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "upright.pdf");
            await File.WriteAllBytesAsync(path, RotationFixtures.CreateTextPdf());
            var (_, workspace) = await OpenRotationWorkspaceAsync(path, directory.FullName);

            await workspace.RunCommand.ExecuteAsync(null);

            Assert.Empty(workspace.OutputFiles);
            Assert.Contains("保持原样", workspace.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    private static async Task<(MainWindowViewModel ViewModel, ToolWorkspaceViewModel Workspace)> OpenRotationWorkspaceAsync(
        string path,
        string outputDirectory)
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        await viewModel.ApplyStartupOptions(new StartupOptions([path], PdfOperationKind.Rotate, AutoRun: false));
        var workspace = viewModel.Workspace;
        workspace.OutputDirectory = outputDirectory;
        workspace.SelectedRotationMode = workspace.RotationModes.Single(mode => mode.Value == PdfRotationMode.Auto);
        return (viewModel, workspace);
    }
}
