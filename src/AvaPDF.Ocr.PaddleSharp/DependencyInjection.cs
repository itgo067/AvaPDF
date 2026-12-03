using AvaPDF.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace AvaPDF.Ocr.PaddleSharp;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the optional on-demand OCR runtime. The component itself is only downloaded when the
    /// user asks for it, so the published app stays small and starts without loading Paddle.
    /// </summary>
    public static IServiceCollection AddPaddleSharpPdfOcr(
        this IServiceCollection services,
        Action<PdfOcrOptions>? configure = null)
    {
        var options = new PdfOcrOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.AddSingleton<IPdfOcrEngine, PaddleSharpPdfOcrEngine>();
        services.AddSingleton<IPdfOcrComponentInstaller, PdfOcrComponentInstaller>();
        return services;
    }
}
