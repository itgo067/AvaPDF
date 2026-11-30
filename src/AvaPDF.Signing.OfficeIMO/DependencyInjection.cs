using AvaPDF.Application.Operations;
using Microsoft.Extensions.DependencyInjection;
using OfficeIMO.Pdf;

namespace AvaPDF.Signing.OfficeIMO;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the X.509 signature engine: one verification provider shared by the signing self-check and
    /// the verify tool, plus the two signature operations.
    /// </summary>
    public static IServiceCollection AddX509PdfSigning(this IServiceCollection services)
    {
        services.AddSingleton<IPdfSignatureCryptographyProvider, X509SignatureCryptographyProvider>();
        services.AddSingleton<IPdfSignatureInspector, PdfSignatureInspector>();
        services.AddSingleton<IPdfOperationHandler, VerifySignaturesPdfHandler>();
        services.AddSingleton<IPdfOperationHandler, SignPdfPdfHandler>();
        return services;
    }
}
