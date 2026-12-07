namespace AvaPDF.Web.Jobs;

/// <summary>
/// Loads the OCR engine in the background at start-up when a component is installed, so the first
/// scanned page does not pay the model initialisation cost. Failures are logged and ignored: the
/// engine still tries (and reports properly) on first real use.
/// </summary>
public sealed class OcrWarmupService(
    AvaPDF.Application.Abstractions.IPdfOcrEngine engine,
    AvaPDF.Application.Abstractions.IPdfOcrComponentInstaller installer,
    WebOptions options,
    ILogger<OcrWarmupService> logger) : IHostedService
{
    /// <summary>A 1×1 white PNG: enough to force model loading without doing real work.</summary>
    private static readonly byte[] Pixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.WarmOcrOnStartup)
        {
            return Task.CompletedTask;
        }

        try
        {
            if (installer.GetStatus().State != AvaPDF.Application.Abstractions.PdfOcrComponentState.Installed)
            {
                return Task.CompletedTask;
            }
        }
        catch (Exception exception)
        {
            logger.LogDebug(exception, "无法读取 OCR 组件状态，跳过预热。");
            return Task.CompletedTask;
        }

        _ = Task.Run(
            () =>
            {
                var started = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    engine.Recognize(Pixel, CancellationToken.None);
                    logger.LogInformation("OCR 模型已预热，用时 {Elapsed} ms。", started.ElapsedMilliseconds);
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "OCR 预热失败；首次识别时会再试。");
                }
            },
            CancellationToken.None);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
