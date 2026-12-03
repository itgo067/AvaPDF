using System.Diagnostics;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Ocr.PaddleSharp;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using SkiaSharp;
using Xunit;
using Xunit.Abstractions;

namespace AvaPDF.Tests;

/// <summary>
/// Measures what a real scan costs in time and memory. Opt-in: point <c>AVAPDF_OCR_COMPONENT</c> at the
/// component archive (see <c>eng/build-ocr-component.ps1</c>) and run
/// <c>dotnet test --filter OcrThroughput</c>. Optional: <c>AVAPDF_OCR_PAGES</c> (default 8) sets the page
/// count. Numbers go to the test output; nothing is asserted, so slower machines do not fail the build.
/// </summary>
public sealed class OcrThroughputTests
{
    private readonly ITestOutputHelper _output;

    public OcrThroughputTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task Report_ocr_time_and_memory_for_scanned_pages()
    {
        var archive = Environment.GetEnvironmentVariable("AVAPDF_OCR_COMPONENT");
        if (string.IsNullOrWhiteSpace(archive) || !File.Exists(archive))
        {
            _output.WriteLine("未设置 AVAPDF_OCR_COMPONENT（指向 OCR 组件压缩包），跳过 OCR 性能测量。");
            return;
        }

        var pageCount = int.TryParse(Environment.GetEnvironmentVariable("AVAPDF_OCR_PAGES"), out var configured)
            ? Math.Clamp(configured, 1, 50)
            : 8;
        var root = Path.Combine(Path.GetTempPath(), $"avapdf-ocr-perf-{Guid.NewGuid():N}");
        try
        {
            var options = new PdfOcrOptions { RootDirectory = root };
            await new PdfOcrComponentInstaller(options).InstallFromArchiveAsync(
                archive,
                null,
                null,
                CancellationToken.None);

            var a4At200Dpi = CreateScannedPdf(pageCount, 1654, 2339);
            var a4At300Dpi = CreateScannedPdf(1, 2480, 3508);
            var baseline = Process.GetCurrentProcess();

            var many = await MeasureAsync(options, a4At200Dpi, pageCount);
            var large = await MeasureAsync(options, a4At300Dpi, 1);

            Report($"A4 200 DPI × {pageCount} 页", many, pageCount, a4At200Dpi.Length);
            Report("A4 300 DPI × 1 页", large, 1, a4At300Dpi.Length);
            _output.WriteLine($"进程工作集峰值：{ToMegabytes(baseline.PeakWorkingSet64):F0} MB");
        }
        finally
        {
            // 原生 DLL 已加载就删不掉，删不掉就留给系统清理临时目录。
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _output.WriteLine($"临时目录未能删除：{exception.Message}");
            }
        }
    }

    private async Task<Measurement> MeasureAsync(PdfOcrOptions options, byte[] pdf, int pages)
    {
        using var engine = new PaddleSharpPdfOcrEngine(options);
        var output = new MemoryOutputTarget();
        var process = Process.GetCurrentProcess();
        var managedBefore = GC.GetTotalAllocatedBytes(precise: true);
        var workingSetBefore = process.WorkingSet64;
        var stopwatch = Stopwatch.StartNew();

        var result = await new ExtractTextPdfHandler(engine).HandleAsync(
            new ExtractTextPdfRequest(Source("scanned.pdf", pdf), null, output),
            null,
            CancellationToken.None);

        stopwatch.Stop();
        var text = System.Text.Encoding.UTF8.GetString(output.Files[result.OutputFiles[0]]);
        process.Refresh();
        return new Measurement(
            stopwatch.Elapsed,
            pages,
            GC.GetTotalAllocatedBytes(precise: true) - managedBefore,
            workingSetBefore,
            process.WorkingSet64,
            process.PeakWorkingSet64,
            text.Length,
            result.Message);
    }

    private void Report(string label, Measurement measurement, int pages, long pdfBytes)
    {
        _output.WriteLine($"## {label}");
        _output.WriteLine($"源 PDF：{ToMegabytes(pdfBytes):F1} MB");
        _output.WriteLine(
            $"总耗时：{measurement.Elapsed.TotalSeconds:F1} s（含首次模型加载），每页 {measurement.Elapsed.TotalSeconds / pages:F1} s");
        _output.WriteLine($"托管分配：{ToMegabytes(measurement.ManagedBytes):F0} MB");
        _output.WriteLine(
            $"工作集：{ToMegabytes(measurement.WorkingSetBefore):F0} → {ToMegabytes(measurement.WorkingSetAfter):F0} MB，"
            + $"进程峰值 {ToMegabytes(measurement.PeakWorkingSet):F0} MB");
        _output.WriteLine($"识别文本：{measurement.TextLength} 字符 · {measurement.Message}");
        _output.WriteLine(string.Empty);
    }

    /// <summary>把多行中英文渲染成页面图片，再合成 PDF——等价于「扫描件」：有画面、没有文字层。</summary>
    private static byte[] CreateScannedPdf(int pageCount, int width, int height)
    {
        var images = new List<PdfImageDocumentSource>(pageCount);
        for (var page = 0; page < pageCount; page++)
        {
            var lines = Enumerable
                .Range(0, 24)
                .Select(line => (line % 4) switch
                {
                    0 => $"合同编号：A-2026-{page + 1:000}{line:00}",
                    1 => "甲方：北京示例科技有限公司  乙方：上海演示数据服务有限公司",
                    2 => "金额：1,234.56 元  税率：6%  期限：12 个月",
                    _ => "Invoice No. 2026-0917  Total amount 1,234.56 USD"
                })
                .ToArray();
            images.Add(new PdfImageDocumentSource(RenderPage(lines, width, height), $"scan-{page + 1:000}.png"));
        }

        return PdfDocument.CreateFromImages(images, options: null, CancellationToken.None).ToBytes();
    }

    private static byte[] RenderPage(string[] lines, int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            var fonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msyh.ttc");
            using var typeface = File.Exists(fonts) ? SKTypeface.FromFile(fonts) : SKTypeface.Default;
            using var font = new SKFont(typeface, width / 60f);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            var left = width * 0.08f;
            var lineHeight = height * 0.032f;
            for (var index = 0; index < lines.Length; index++)
            {
                canvas.DrawText(lines[index], left, (height * 0.1f) + (index * lineHeight), SKTextAlign.Left, font, paint);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private static double ToMegabytes(long bytes) => bytes / (1024.0 * 1024.0);

    private static IPdfSource Source(string name, byte[] bytes) =>
        new DelegatePdfSource(name, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

    private sealed record Measurement(
        TimeSpan Elapsed,
        int Pages,
        long ManagedBytes,
        long WorkingSetBefore,
        long WorkingSetAfter,
        long PeakWorkingSet,
        int TextLength,
        string Message);

    private sealed class MemoryOutputTarget : IPdfOutputTarget
    {
        private readonly Dictionary<string, MemoryStream> _streams = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyDictionary<string, byte[]> Files => _streams.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToArray(),
            StringComparer.OrdinalIgnoreCase);

        public ValueTask<Stream> OpenWriteAsync(string fileName, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stream = new MemoryStream();
            _streams[fileName] = stream;
            return ValueTask.FromResult<Stream>(stream);
        }
    }
}
