using AvaPDF.Application.Operations;
using AvaPDF.Desktop;
using AvaPDF.Domain;
using OfficeIMO.Pdf;
using SkiaSharp;
using Xunit;

namespace AvaPDF.Tests;

public sealed class CompressViewModelTests
{
    [Fact]
    public async Task Choosing_a_preset_fills_the_dpi_and_quality_fields()
    {
        var (_, workspace) = await OpenCompressWorkspaceAsync();

        Assert.True(workspace.ShowCompressionOptions);
        // 默认档位是 150 DPI / q80。
        Assert.Equal(150, workspace.CompressionDpi);
        Assert.Equal(80, workspace.CompressionQuality);

        workspace.SelectedCompressionPreset = workspace.CompressionPresets.Single(preset => preset.Dpi == 100);

        Assert.Equal(100, workspace.CompressionDpi);
        Assert.Equal(70, workspace.CompressionQuality);
    }

    [Fact]
    public async Task The_mode_hint_explains_the_cost_of_each_engine()
    {
        var (_, workspace) = await OpenCompressWorkspaceAsync();

        Assert.Contains("文字不可搜索", workspace.CompressionModeHint);

        workspace.SelectedCompressionMode = workspace.CompressionModes
            .Single(mode => mode.Value == PdfCompressionMode.ReplaceImages);

        Assert.Contains("保留文字", workspace.CompressionModeHint);
    }

    [Fact]
    public async Task Running_the_tool_writes_a_smaller_pdf()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "scan.pdf");
            var source = CreateImageOnlyPdf();
            await File.WriteAllBytesAsync(path, source);
            var (_, workspace) = await OpenCompressWorkspaceAsync(path, directory.FullName);

            await workspace.RunCommand.ExecuteAsync(null);

            Assert.Equal(string.Empty, workspace.ErrorMessage);
            var output = Assert.Single(workspace.OutputFiles);
            var length = new FileInfo(output).Length;
            Assert.True(length < source.Length, $"{source.Length} → {length}");
            Assert.Contains("减少", workspace.StatusMessage);
        }
        finally
        {
            Directory.Delete(directory.FullName, true);
        }
    }

    private static Task<(Desktop.ViewModels.MainWindowViewModel ViewModel, Desktop.ViewModels.ToolWorkspaceViewModel Workspace)>
        OpenCompressWorkspaceAsync()
    {
        var directory = Directory.CreateTempSubdirectory();
        var path = Path.Combine(directory.FullName, "scan.pdf");
        File.WriteAllBytes(path, CreateImageOnlyPdf());
        return OpenCompressWorkspaceAsync(path, directory.FullName);
    }

    private static async Task<(Desktop.ViewModels.MainWindowViewModel ViewModel, Desktop.ViewModels.ToolWorkspaceViewModel Workspace)>
        OpenCompressWorkspaceAsync(string path, string outputDirectory)
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        await viewModel.ApplyStartupOptions(new StartupOptions([path], PdfOperationKind.Compress, AutoRun: false));
        var workspace = viewModel.Workspace;
        workspace.OutputDirectory = outputDirectory;
        return (viewModel, workspace);
    }

    private static byte[] CreateImageOnlyPdf()
    {
        const int dpi = 300;
        var width = (int)Math.Round(8.5d * dpi, MidpointRounding.AwayFromZero);
        var height = (int)Math.Round(11d * dpi, MidpointRounding.AwayFromZero);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var font = new SKFont(SKTypeface.Default, dpi / 5f);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            for (var line = 0; line < 24; line++)
            {
                canvas.DrawText($"Scanned line {line + 1}", 60, 120 + (line * font.Size * 1.8f), SKTextAlign.Left, font, paint);
            }
        }

        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 90);
        var jpeg = encoded.ToArray();
        return PdfDocument.Create(pdf => pdf.Page(page => page
            .Size(612, 792)
            .Margin(0)
            .Content(content => content.Image(jpeg, 612, 792)))).ToBytes();
    }
}
