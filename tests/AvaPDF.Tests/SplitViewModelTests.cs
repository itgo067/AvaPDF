using AvaPDF.Application.Operations;
using AvaPDF.Desktop;
using AvaPDF.Domain;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class SplitViewModelTests
{
    [Fact]
    public async Task Choosing_bookmark_split_runs_it_with_the_level_from_the_form()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "handbook.pdf");
            await File.WriteAllBytesAsync(path, CreateBookmarkedPdf());
            var viewModel = ViewModelFixtures.CreateViewModel();
            await viewModel.ApplyStartupOptions(new StartupOptions([path], PdfOperationKind.Split, AutoRun: false));

            var workspace = viewModel.Workspace;
            workspace.OutputDirectory = directory.FullName;
            workspace.SelectedSplitMode = workspace.SplitModes.Single(mode => mode.Value == PdfSplitMode.Bookmarks);
            workspace.BookmarkLevel = 1;

            Assert.True(workspace.ShowSplitBookmarks);
            Assert.False(workspace.ShowSplitRanges);
            Assert.False(workspace.ShowSplitPageCount);

            await workspace.RunCommand.ExecuteAsync(null);

            Assert.Equal(string.Empty, workspace.ErrorMessage);
            Assert.Equal(2, workspace.OutputFiles.Count);
            Assert.Contains("Chapter 1", Path.GetFileName(workspace.OutputFiles[0]));
            Assert.Contains("Chapter 2", Path.GetFileName(workspace.OutputFiles[1]));
            Assert.Contains("书签", workspace.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Switching_to_page_count_split_hides_the_bookmark_options()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "handbook.pdf");
            await File.WriteAllBytesAsync(path, CreateBookmarkedPdf());
            var viewModel = ViewModelFixtures.CreateViewModel();
            await viewModel.ApplyStartupOptions(new StartupOptions([path], PdfOperationKind.Split, AutoRun: false));
            var workspace = viewModel.Workspace;

            workspace.SelectedSplitMode = workspace.SplitModes.Single(mode => mode.Value == PdfSplitMode.Bookmarks);
            Assert.True(workspace.ShowSplitBookmarks);

            workspace.SelectedSplitMode = workspace.SplitModes.Single(mode => mode.Value == PdfSplitMode.PageCount);

            Assert.False(workspace.ShowSplitBookmarks);
            Assert.True(workspace.ShowSplitPageCount);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    /// <summary>6 pages with top-level bookmarks on pages 1 and 5.</summary>
    private static byte[] CreateBookmarkedPdf()
    {
        var basePdf = PdfDocument.Create(pdf =>
        {
            for (var page = 1; page <= 6; page++)
            {
                pdf.Page(builder => builder.Content(content => content.Paragraph(paragraph => paragraph.Text($"Page {page} body"))));
            }
        }).ToBytes();

        return PdfDocument.Load(basePdf).Bookmarks.Edit(session =>
        {
            session.Add("Chapter 1", 1, null, null, true);
            session.Add("Chapter 2", 5, null, null, true);
        }).ToBytes();
    }
}
