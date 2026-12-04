namespace AvaPDF.Ocr.PaddleSharp;

/// <summary>Identifies the optional OCR runtime and the archive that carries it.</summary>
public static class PdfOcrComponent
{
    /// <summary>
    /// Bump together with the published archive whenever native libraries or models change. The
    /// installer rejects archives whose manifest carries a different version.
    /// </summary>
    public const string Version = "1";

    /// <summary>The only runtime published so far; the desktop asks for it before downloading.</summary>
    public const string Runtime = "win-x64";

    /// <summary>Approximate download size, measured from the published archive; shown before downloading.</summary>
    public const long DownloadBytes = 120L * 1024 * 1024;

    public static string ArchiveFileName { get; } = $"AvaPDF-ocr-win-x64-v{Version}.zip";

    /// <summary>Archive entry that lists every file with its SHA-256.</summary>
    public const string ManifestFileName = "manifest.json";
}

/// <summary>Settings the host supplies when it registers the OCR services.</summary>
public sealed class PdfOcrOptions
{
    /// <summary>Release asset the desktop downloads on demand; empty disables installation.</summary>
    public string DownloadUrl { get; set; } = string.Empty;

    /// <summary>Wraps the handler so downloads follow the app proxy settings.</summary>
    public Func<HttpMessageHandler>? HttpHandlerFactory { get; set; }

    /// <summary>Overrides the component folder; tests point it at a temp directory.</summary>
    public string? RootDirectory { get; set; }

    /// <summary>
    /// Archive shipped inside the full installer. When present the app installs from it instead of
    /// downloading, so a user behind a network that cannot reach GitHub still gets OCR.
    /// </summary>
    public string? BundledArchivePath { get; set; }
}

/// <summary>Folder layout of one installed component version.</summary>
internal sealed class PdfOcrLayout
{
    public PdfOcrLayout(string rootDirectory) =>
        Root = Path.Combine(rootDirectory, $"v{PdfOcrComponent.Version}");

    public string Root { get; }

    public string NativeDirectory => Path.Combine(Root, "native");

    public string ModelDirectory => Path.Combine(Root, "models");

    public string ManifestPath => Path.Combine(Root, PdfOcrComponent.ManifestFileName);

    public bool IsInstalled =>
        File.Exists(ManifestPath)
        && Directory.Exists(NativeDirectory)
        && Directory.Exists(ModelDirectory);

    public static PdfOcrLayout FromOptions(PdfOcrOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new PdfOcrLayout(options.RootDirectory ?? DefaultRootDirectory());
    }

    /// <summary>Per-user folder, so an installer under Program Files never needs write access.</summary>
    private static string DefaultRootDirectory()
    {
        var localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.Combine(Path.GetTempPath(), "AvaPDF");
        }

        return Path.Combine(localAppData, "AvaPDF", "ocr");
    }
}
