using AvaPDF.Application.Operations;
using AvaPDF.Desktop;
using AvaPDF.Desktop.ViewModels;
using AvaPDF.Domain;
using OfficeIMO.Pdf;
using SkiaSharp;
using Xunit;

namespace AvaPDF.Tests;

public sealed class ImageExportViewModelTests
{
    [Fact]
    public async Task The_export_tool_shows_its_options_and_defaults_to_png()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "report.pdf");
            await File.WriteAllBytesAsync(path, CreateTextPdf("One", "Two"));
            var workspace = await OpenAsync(path, PdfOperationKind.PdfToImage, directory.FullName);

            Assert.True(workspace.ShowImageExportOptions);
            Assert.True(workspace.ShowPageRanges);
            Assert.Equal(2, workspace.ImageExportFormats.Count);
            Assert.Equal(PdfImageExportFormat.Png, workspace.SelectedImageExportFormat.Value);
            Assert.Equal(150, workspace.ImageExportDpi);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task Running_the_export_writes_one_image_per_page()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "report.pdf");
            await File.WriteAllBytesAsync(path, CreateTextPdf("One", "Two"));
            var workspace = await OpenAsync(path, PdfOperationKind.PdfToImage, directory.FullName);
            workspace.SelectedImageExportFormat = workspace.ImageExportFormats
                .Single(format => format.Value == PdfImageExportFormat.Jpeg);
            workspace.ImageExportDpi = 100;

            await workspace.RunCommand.ExecuteAsync(null);

            Assert.Equal(string.Empty, workspace.ErrorMessage);
            Assert.Equal(2, workspace.OutputFiles.Count);
            Assert.All(workspace.OutputFiles, file => Assert.EndsWith(".jpg", file));
            Assert.Contains("JPEG", workspace.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    [Fact]
    public async Task The_extract_images_tool_has_no_export_options_but_keeps_the_page_range()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "album.pdf");
            await File.WriteAllBytesAsync(path, CreateImagePdf());
            var workspace = await OpenAsync(path, PdfOperationKind.ExtractImages, directory.FullName);

            Assert.False(workspace.ShowImageExportOptions);
            Assert.True(workspace.ShowPageRanges);

            await workspace.RunCommand.ExecuteAsync(null);

            var output = Assert.Single(workspace.OutputFiles);
            Assert.EndsWith(".jpg", output);
            Assert.Equal(string.Empty, workspace.ErrorMessage);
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

    private static byte[] CreateTextPdf(params string[] pageTexts) => PdfDocument.Create(pdf =>
    {
        foreach (var text in pageTexts)
        {
            pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(text))));
        }
    }).ToBytes();

    private static byte[] CreateImagePdf()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(320, 240, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.LightGreen);
            using var paint = new SKPaint { Color = SKColors.DarkSlateBlue, IsAntialias = true };
            canvas.DrawCircle(160, 120, 70, paint);
        }

        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var jpeg = encoded.ToArray();
        return PdfDocument.Create(pdf => pdf.Page(page => page
            .Size(612, 792)
            .Content(content =>
            {
                content.Paragraph(paragraph => paragraph.Text("Album page"));
                content.Image(jpeg, 200, 150);
            }))).ToBytes();
    }
}
