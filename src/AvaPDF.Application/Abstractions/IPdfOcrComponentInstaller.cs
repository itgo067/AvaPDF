namespace AvaPDF.Application.Abstractions;

public enum PdfOcrComponentState
{
    /// <summary>The runtime is installed and ready to use.</summary>
    Installed,

    /// <summary>The runtime can be downloaded but is not installed yet.</summary>
    Missing,

    /// <summary>This platform or host has no OCR component to install.</summary>
    Unsupported
}

/// <param name="DownloadBytes">Approximate size of the download; zero when unknown.</param>
/// <param name="Description">One sentence the desktop shows next to the download button.</param>
/// <param name="IsBundled">True when a full-installer archive is present and only needs installing.</param>
public sealed record PdfOcrComponentStatus(
    PdfOcrComponentState State,
    long DownloadBytes,
    string Description,
    bool IsBundled = false)
{
    public static PdfOcrComponentStatus Unsupported(string description) =>
        new(PdfOcrComponentState.Unsupported, 0, description);
}

/// <param name="TotalBytes">Null while the server has not sent a content length.</param>
public sealed record PdfOcrComponentProgress(long ReceivedBytes, long? TotalBytes, string Message);

/// <summary>
/// Installs the optional OCR runtime. The desktop downloads it on demand; another host could mount it
/// from a volume or bake it into its image instead.
/// </summary>
public interface IPdfOcrComponentInstaller
{
    PdfOcrComponentStatus GetStatus();

    /// <exception cref="PdfOcrUnavailableException">The component cannot be installed on this host.</exception>
    Task InstallAsync(
        IProgress<PdfOcrComponentProgress>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Installs from an archive the user already has: the one bundled with the full installer, or a
    /// copy fetched through another channel when GitHub is unreachable.
    /// </summary>
    /// <exception cref="PdfOcrUnavailableException">The archive is missing, damaged or from another version.</exception>
    Task InstallFromFileAsync(
        string archivePath,
        IProgress<PdfOcrComponentProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
