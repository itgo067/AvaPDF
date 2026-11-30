namespace AvaPDF.Application.Abstractions;

public enum PdfImageOutputFormat
{
    Jpeg,
    Png
}

/// <param name="TargetWidth">Pixel width to resample to; omit to keep the source width.</param>
/// <param name="Quality">Encoder quality 1-100; ignored by lossless formats.</param>
/// <param name="PreferGrayscale">Keep greyscale output when the source carries no colour.</param>
public sealed record PdfImageEncodeRequest(
    byte[] Source,
    int? TargetWidth,
    int? TargetHeight,
    PdfImageOutputFormat Format,
    int Quality,
    bool PreferGrayscale);

public sealed record PdfEncodedImage(byte[] Bytes, int Width, int Height, string Extension, string MimeType);

/// <summary>
/// Decodes and re-encodes raster images. Implemented outside the PDF project so the PDF layer keeps
/// no image codec dependency and hosts can swap the implementation (desktop, web, tests).
/// </summary>
public interface IPdfImageEncoder
{
    /// <summary>Returns <c>false</c> when the bytes are not an image this encoder understands.</summary>
    bool TryEncode(PdfImageEncodeRequest request, out PdfEncodedImage image);
}
