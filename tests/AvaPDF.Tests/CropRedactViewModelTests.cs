using AvaPDF.Application.Operations;
using AvaPDF.Desktop;
using AvaPDF.Desktop.ViewModels;
using AvaPDF.Domain;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class CropRedactViewModelTests
{
    [Fact]
    public async Task The_crop_tool_shows_insets_and_switches_them_off_for_reset()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "report.pdf");
            await File.WriteAllBytesAsync(path, CreatePdf("Body text"));
            var workspace = await OpenAsync(path, PdfOperationKind.Crop, directory.FullName);

            Assert.True(workspace.ShowCropOptions);
            Assert.True(workspace.ShowPageRanges);
            Assert.True(workspace.ShowCropInsets);
            Assert.True(workspace.RunCommand.CanExecute(null));

            workspace.SelectedCropMode = workspace.CropModes.Single(mode => mode.Value == PdfCropMode.Reset);

            Assert.False(workspace.ShowCropInsets);
            Assert.True(workspace.RunCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Zero_insets_disable_the_run_button()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "report.pdf");
            await File.WriteAllBytesAsync(path, CreatePdf("Body text"));
            var workspace = await OpenAsync(path, PdfOperationKind.Crop, directory.FullName);

            workspace.CropLeft = 0;
            workspace.CropBottom = 0;
            workspace.CropRight = 0;
            workspace.CropTop = 0;

            Assert.False(workspace.RunCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Running_the_crop_writes_a_narrower_page()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "report.pdf");
            await File.WriteAllBytesAsync(path, CreatePdf("Body text"));
            var workspace = await OpenAsync(path, PdfOperationKind.Crop, directory.FullName);
            workspace.SelectedCropUnit = workspace.CropUnits.Single(unit => unit.Value == PdfCropUnit.Points);
            workspace.CropLeft = 36;
            workspace.CropRight = 36;
            workspace.CropBottom = 0;
            workspace.CropTop = 0;

            await workspace.RunCommand.ExecuteAsync(null);

            Assert.Equal(string.Empty, workspace.ErrorMessage);
            var output = Assert.Single(workspace.OutputFiles);
            var page = PdfDocument.Load(await File.ReadAllBytesAsync(output)).Read().Pages[0];
            Assert.Equal(540, page.Width, 1);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task The_redact_tool_needs_patterns_before_it_can_run()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "doc.pdf");
            await File.WriteAllBytesAsync(path, CreatePdf("Secret line", "Public line"));
            var workspace = await OpenAsync(path, PdfOperationKind.Redact, directory.FullName);

            Assert.True(workspace.ShowRedactOptions);
            Assert.True(workspace.ShowPageRanges);
            Assert.False(workspace.RunCommand.CanExecute(null));

            workspace.RedactPatterns = "Secret";
            Assert.True(workspace.RunCommand.CanExecute(null));

            await workspace.RunCommand.ExecuteAsync(null);

            Assert.Equal(string.Empty, workspace.ErrorMessage);
            var output = Assert.Single(workspace.OutputFiles);
            var read = PdfDocument.Load(await File.ReadAllBytesAsync(output)).Read();
            var text = string.Join('\n', read.Pages.SelectMany(page => page.TextBlocks).Select(block => block.Text));
            Assert.DoesNotContain("Secret", text);
            Assert.Contains("Public line", text);
            Assert.Contains("复核", workspace.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    private static async Task<ToolWorkspaceViewModel> OpenAsync(string path, PdfOperationKind kind, string outputDirectory)
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        await viewModel.ApplyStartupOptions(new StartupOptions([path], kind, AutoRun: false));
        var workspace = viewModel.Workspace;
        workspace.OutputDirectory = outputDirectory;
        return workspace;
    }

    private static byte[] CreatePdf(params string[] pageTexts) => PdfDocument.Create(pdf =>
    {
        foreach (var text in pageTexts)
        {
            pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(text))));
        }
    }).ToBytes();
}
