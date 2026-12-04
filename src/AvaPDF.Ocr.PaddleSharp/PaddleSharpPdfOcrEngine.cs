using AvaPDF.Application.Abstractions;
using OpenCvSharp;
using Sdcb.PaddleInference;
using Sdcb.PaddleOCR;
using Sdcb.PaddleOCR.Models;
using Sdcb.PaddleOCR.Models.Details;

namespace AvaPDF.Ocr.PaddleSharp;

/// <summary>
/// PP-OCRv5 (Chinese + Latin) through PaddleSharp. The runtime, the native libraries and the models
/// live in the optional component folder; nothing is loaded until the first scanned page shows up, so
/// start-up and ordinary text extraction never pay for it.
/// </summary>
public sealed class PaddleSharpPdfOcrEngine : IPdfOcrEngine, IDisposable
{
    /// <summary>
    /// Recognition runs in batches; 8 lines per call measured ~4x faster than the default
    /// single-line loop on a 24-line A4 page, and larger batches did not help further.
    /// </summary>
    private const int OcrBatchSize = 8;

    private readonly PdfOcrOptions _options;
    private readonly object _gate = new();
    private PaddleOcrAll? _engine;
    private bool _disposed;

    public PaddleSharpPdfOcrEngine(PdfOcrOptions options) =>
        _options = options ?? throw new ArgumentNullException(nameof(options));

    public PdfOcrResult Recognize(byte[] pageImage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pageImage);
        cancellationToken.ThrowIfCancellationRequested();

        // 先启动引擎：它会把原生库目录加进搜索路径，OpenCvSharp 解码也要用到那里。
        PaddleOcrAll engine;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            engine = GetEngine();
        }

        using var source = Cv2.ImDecode(pageImage, ImreadModes.Color);
        if (source.Empty())
        {
            throw new PdfOcrUnavailableException("OCR 无法读取这一页的渲染结果。");
        }

        PaddleOcrResult result;
        lock (_gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result = engine.Run(source, OcrBatchSize);
        }

        return OcrTextComposer.Compose(result.Regions.Select(ToFragment));
    }

    private PaddleOcrAll GetEngine()
    {
        if (_engine is not null)
        {
            return _engine;
        }

        var layout = PdfOcrLayout.FromOptions(_options);
        if (!layout.IsInstalled)
        {
            throw new PdfOcrUnavailableException("OCR 组件尚未安装，扫描件页已跳过。");
        }

        try
        {
            PaddleNativeEnvironment.Prepare(layout.NativeDirectory);
            var model = new FullOcrModel(
                new FileDetectionModel(Path.Combine(layout.ModelDirectory, "det"), ModelVersion.V5),
                new FileClassificationModel(Path.Combine(layout.ModelDirectory, "cls"), ModelVersion.V2),
                new FileRecognizationModel(Path.Combine(layout.ModelDirectory, "rec"), string.Empty, ModelVersion.V5));
            _engine = new PaddleOcrAll(model, V5Device(), PaddleDevice.Mkldnn(), V5Device())
            {
                AllowRotateDetection = true,
                Enable180Classification = false
            };
            return _engine;
        }
        catch (Exception exception) when (IsRuntimeFailure(exception))
        {
            // Linux 上最常见的是系统缺少 libgomp1（Paddle 主库的依赖），提示得具体一点。
            var hint = exception.Message.Contains("libgomp", StringComparison.OrdinalIgnoreCase)
                ? "（系统缺少 libgomp1：Debian/Ubuntu 可执行 apt install libgomp1；本仓库镜像已内置）"
                : string.Empty;
            throw new PdfOcrUnavailableException($"OCR 组件无法启动：{exception.Message}{hint}", exception);
        }
    }

    /// <summary>
    /// PP-OCRv5 detection and recognition models are distributed for the new PIR executor; the
    /// file-based models carry no version hint, so it has to be switched on explicitly.
    /// </summary>
    private static Action<PaddleConfig> V5Device()
    {
        var mkldnn = PaddleDevice.Mkldnn();
        return config =>
        {
            mkldnn(config);
            config.NewExecutorEnabled = true;
        };
    }

    private static OcrFragment ToFragment(PaddleOcrResultRegion region)
    {
        var points = region.Rect.Points();
        return new OcrFragment(
            region.Text ?? string.Empty,
            region.Score,
            points.Min(point => point.X),
            points.Min(point => point.Y),
            points.Max(point => point.X),
            points.Max(point => point.Y));
    }

    private static bool IsRuntimeFailure(Exception exception) =>
        exception is not PdfOcrUnavailableException
        && exception is DllNotFoundException
            or BadImageFormatException
            or EntryPointNotFoundException
            or TypeInitializationException
            or FileNotFoundException
            or DirectoryNotFoundException
            or NotSupportedException
            or InvalidOperationException;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _engine?.Dispose();
            _engine = null;
        }
    }
}
