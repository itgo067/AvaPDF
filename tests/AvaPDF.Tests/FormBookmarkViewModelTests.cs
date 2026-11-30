using AvaPDF.Application.Operations;
using AvaPDF.Desktop;
using AvaPDF.Desktop.ViewModels;
using AvaPDF.Domain;
using OfficeIMO.Pdf;
using Xunit;

namespace AvaPDF.Tests;

public sealed class FormBookmarkViewModelTests
{
    [Fact]
    public async Task Loading_the_form_shows_one_row_per_field_and_waits_for_an_edit()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "form.pdf");
            await File.WriteAllBytesAsync(path, FormPdfTests.CreateFormPdf());
            var workspace = await OpenAsync(path, PdfOperationKind.FillForm, directory.FullName);

            Assert.True(workspace.ShowFormOptions);
            Assert.False(workspace.HasFormFields);
            Assert.False(workspace.RunCommand.CanExecute(null));

            await workspace.LoadFormCommand.ExecuteAsync(null);

            Assert.True(workspace.HasFormFields);
            Assert.Equal(3, workspace.FormFields.Count);
            Assert.Contains("fullName", workspace.FormFields.Select(field => field.Name));
            // 还没有改动任何值，不能开始处理。
            Assert.False(workspace.RunCommand.CanExecute(null));

            var name = workspace.FormFields.Single(field => field.Name == "fullName");
            name.Value = "Ada Lovelace";
            Assert.True(workspace.RunCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Filling_and_flattening_from_the_ui_removes_the_fields()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "form.pdf");
            await File.WriteAllBytesAsync(path, FormPdfTests.CreateFormPdf());
            var workspace = await OpenAsync(path, PdfOperationKind.FillForm, directory.FullName);
            await workspace.LoadFormCommand.ExecuteAsync(null);

            workspace.FormFields.Single(field => field.Name == "fullName").Value = "Ada Lovelace";
            workspace.FormFields.Single(field => field.Name == "agree").IsChecked = true;
            workspace.FormFields.Single(field => field.Name == "country").Value = "Japan";
            workspace.FlattenForm = true;

            await workspace.RunCommand.ExecuteAsync(null);

            Assert.Equal(string.Empty, workspace.ErrorMessage);
            var output = Assert.Single(workspace.OutputFiles);
            var read = PdfDocument.Load(await File.ReadAllBytesAsync(output)).Read();
            Assert.Empty(read.FormFields);
            var text = string.Join('\n', read.Pages.SelectMany(page => page.TextBlocks).Select(block => block.Text));
            Assert.Contains("Ada Lovelace", text);
            Assert.Contains("扁平化", workspace.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Loading_bookmarks_fills_the_editor_and_renaming_updates_the_outline()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "doc.pdf");
            await File.WriteAllBytesAsync(path, CreateBookmarkedPdf());
            var workspace = await OpenAsync(path, PdfOperationKind.EditBookmarks, directory.FullName);

            await workspace.LoadBookmarksCommand.ExecuteAsync(null);

            Assert.True(workspace.HasBookmarks);
            Assert.Equal(2, workspace.BookmarkRows.Count);
            Assert.Equal(1, workspace.BookmarkRows[0].Level);

            workspace.BookmarkRows[1].Title = "Renamed section";
            await workspace.RunCommand.ExecuteAsync(null);

            var output = Assert.Single(workspace.OutputFiles);
            var outline = PdfDocument.Load(await File.ReadAllBytesAsync(output)).Read().Outlines;
            Assert.Equal("Part A", outline[0].Title);
            Assert.Equal("Renamed section", outline[0].Children[0].Title);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Deleting_all_bookmarks_from_the_ui_empties_the_outline()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "doc.pdf");
            await File.WriteAllBytesAsync(path, CreateBookmarkedPdf());
            var workspace = await OpenAsync(path, PdfOperationKind.EditBookmarks, directory.FullName);

            workspace.DeleteAllBookmarksCommand.Execute(null);
            Assert.True(workspace.RunCommand.CanExecute(null));

            await workspace.RunCommand.ExecuteAsync(null);

            var output = Assert.Single(workspace.OutputFiles);
            Assert.Empty(PdfDocument.Load(await File.ReadAllBytesAsync(output)).Read().Outlines);
            Assert.Contains("已删除全部书签", workspace.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Rebuilding_from_headings_from_the_ui_creates_bookmarks()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "headings.pdf");
            var headingPdf = PdfDocument.Create(pdf =>
            {
                pdf.Page(page => page.Content(content => { content.Heading(1, "Intro"); content.Paragraph(p => p.Text("Body")); }));
                pdf.Page(page => page.Content(content => { content.Heading(1, "Details"); content.Paragraph(p => p.Text("More")); }));
            }).ToBytes();
            await File.WriteAllBytesAsync(path, headingPdf);
            var workspace = await OpenAsync(path, PdfOperationKind.EditBookmarks, directory.FullName);

            workspace.RebuildBookmarksFromHeadingsCommand.Execute(null);
            await workspace.RunCommand.ExecuteAsync(null);

            var output = Assert.Single(workspace.OutputFiles);
            var outline = PdfDocument.Load(await File.ReadAllBytesAsync(output)).Read().Outlines;
            Assert.Equal(["Intro", "Details"], outline.Select(item => item.Title).ToArray());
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

    private static byte[] CreateBookmarkedPdf()
    {
        var basePdf = PdfDocument.Create(pdf =>
        {
            for (var page = 1; page <= 2; page++)
            {
                pdf.Page(builder => builder.Content(content => content.Paragraph(paragraph => paragraph.Text($"Page {page}"))));
            }
        }).ToBytes();

        return PdfDocument.Load(basePdf).Bookmarks.Edit(session =>
        {
            var part = session.Add("Part A", 1, null, null, true);
            session.Add("Section A.1", 2, part.Id, null, true);
        }).ToBytes();
    }
}
