using AvaPDF.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace AvaPDF.Images.Skia;

public static class DependencyInjection
{
    /// <summary>Registers the SkiaSharp image encoder used by the lossy compression handler.</summary>
    public static IServiceCollection AddSkiaPdfImages(this IServiceCollection services)
    {
        services.AddSingleton<IPdfImageEncoder, SkiaPdfImageEncoder>();
        return services;
    }
}
