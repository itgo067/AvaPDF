using AvaPDF.Domain;
using AvaPDF.Desktop.ViewModels;
using Xunit;

namespace AvaPDF.Tests;

/// <summary>
/// The OCR card is useless if the workspace never receives the installer: with a null installer it
/// reports "没有提供 OCR 组件" and silently skips installing the archive the full installer ships.
/// That is exactly what happened in 0.4.2, so the wiring gets its own test.
/// </summary>
public sealed class OcrWorkspaceTests
{
    [Fact]
    public void Extract_text_tool_receives_the_component_installer()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();

        viewModel.SelectedTool = PdfToolCatalog.Get(PdfOperationKind.ExtractText);

        Assert.True(viewModel.Workspace.ShowOcrComponent);
        Assert.DoesNotContain("没有提供", viewModel.Workspace.OcrComponentStatus);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.Workspace.OcrComponentStatus));
    }

    [Fact]
    public void Other_tools_do_not_show_the_ocr_card()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();

        viewModel.SelectedTool = PdfToolCatalog.Get(PdfOperationKind.Merge);

        Assert.False(viewModel.Workspace.ShowOcrComponent);
    }
}
