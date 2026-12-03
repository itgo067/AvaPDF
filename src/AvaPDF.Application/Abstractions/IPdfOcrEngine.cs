namespace AvaPDF.Application.Abstractions;

/// <summary>Text recognised on one rasterised page.</summary>
/// <param name="Text">Lines joined in reading order; empty when the page carries no text.</param>
/// <param name="Confidence">Average recognition score from 0 to 1; zero when nothing was found.</param>
public sealed record PdfOcrResult(string Text, double Confidence)
{
    public static PdfOcrResult Empty { get; } = new(string.Empty, 0);
}

/// <summary>
/// Thrown when the OCR runtime is missing, cannot be loaded on this host, or fails to start.
/// Callers turn this into a per-page warning instead of failing the whole operation.
/// </summary>
public sealed class PdfOcrUnavailableException : InvalidOperationException
{
    public PdfOcrUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Recognises text in rasterised pages. Implemented outside the PDF project so the PDF layer keeps no
/// OCR dependency, and so hosts can ship the runtime as an optional component (desktop, web, tests).
/// </summary>
public interface IPdfOcrEngine
{
    /// <param name="pageImage">A rendered page: PNG or JPEG bytes.</param>
    /// <exception cref="PdfOcrUnavailableException">The runtime or its models are not available.</exception>
    PdfOcrResult Recognize(byte[] pageImage, CancellationToken cancellationToken);
}
