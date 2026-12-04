using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Converters.OfficeIMO;
using AvaPDF.Desktop;
using AvaPDF.Desktop.Services;
using AvaPDF.Desktop.ViewModels;
using AvaPDF.Domain;
using AvaPDF.Images.Skia;
using AvaPDF.Ocr.PaddleSharp;
using AvaPDF.Pdf.OfficeIMO;
using AvaPDF.Signing.OfficeIMO;
using Microsoft.Extensions.DependencyInjection;

namespace AvaPDF.Tests;

/// <summary>Desktop view model wired the same way the app wires it, with headless service doubles.</summary>
internal static class ViewModelFixtures
{
    public static MainWindowViewModel CreateViewModel()
    {
        var services = new ServiceCollection();
        services.AddOfficeImoPdf();
        services.AddOfficeImoDocumentConverters();
        services.AddSkiaPdfImages();
        services.AddX509PdfSigning();
        services.AddPaddleSharpPdfOcr();
        using var provider = services.BuildServiceProvider();
        return new MainWindowViewModel(
            provider.GetRequiredService<PdfJobService>(),
            new FakeFileDialogService(),
            new FakeShellService(),
            new FakeThemeService(),
            rotationInspector: provider.GetRequiredService<IPdfRotationInspector>(),
            formInspector: provider.GetRequiredService<IPdfFormInspector>(),
            bookmarkInspector: provider.GetRequiredService<IPdfBookmarkInspector>(),
            signatureInspector: provider.GetRequiredService<IPdfSignatureInspector>(),
            ocrComponent: provider.GetRequiredService<IPdfOcrComponentInstaller>());
    }

    private sealed class FakeFileDialogService : IFileDialogService
    {
        public Task<IReadOnlyList<string>> PickFilesAsync(PdfInputKind inputKind, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<string?> PickFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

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
