using System.Text;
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
/// Text extraction falls back to OCR only for pages without a text layer. The wiring is covered with a
/// fake engine so it runs everywhere; the real Paddle runtime is opt-in (see
/// <see cref="Paddle_ocr_reads_a_rendered_scan"/>) because the component is downloaded on demand.
/// </summary>
public sealed class OcrExtractionTests
{
    private readonly ITestOutputHelper _output;

    public OcrExtractionTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task Extract_text_uses_ocr_only_for_pages_without_a_text_layer()
    {
        var output = new MemoryOutputTarget();
        var engine = new FakeOcrEngine("扫描件里的文字");

        var result = await new ExtractTextPdfHandler(engine).HandleAsync(
            new ExtractTextPdfRequest(Source("mixed.pdf", CreateMixedPdf()), null, output),
            null,
            CancellationToken.None);

        var text = Encoding.UTF8.GetString(output.Files[result.OutputFiles[0]]);
        Assert.Contains("Alpha page", text);
        Assert.Contains("第 2 页（OCR）", text);
        Assert.Contains("扫描件里的文字", text);
        Assert.DoesNotContain("第 1 页（OCR）", text);
        Assert.Equal(1, engine.Calls);
        Assert.Contains("OCR 识别", result.Message);
    }

    [Fact]
    public async Task Cached_pages_are_not_recognised_again()
    {
        var output = new MemoryOutputTarget();
        var engine = new FakeOcrEngine("新识别的文字");
        var checkpoints = new FakeCheckpoints();
        checkpoints.SavePage(2, "上次跑完的识别结果");

        var result = await new ExtractTextPdfHandler(engine).HandleAsync(
            new ExtractTextPdfRequest(Source("mixed.pdf", CreateMixedPdf()), null, output, checkpoints),
            null,
            CancellationToken.None);

        Assert.Equal(0, engine.Calls);
        var text = Encoding.UTF8.GetString(output.Files[result.OutputFiles[0]]);
        Assert.Contains("第 2 页（OCR）", text);
        Assert.Contains("上次跑完的识别结果", text);
        Assert.DoesNotContain("新识别的文字", text);
    }

    [Fact]
    public async Task Recognised_text_is_written_to_the_checkpoint_store()
    {
        var output = new MemoryOutputTarget();
        var checkpoints = new FakeCheckpoints();

        await new ExtractTextPdfHandler(new FakeOcrEngine("扫描件里的文字")).HandleAsync(
            new ExtractTextPdfRequest(Source("mixed.pdf", CreateMixedPdf()), null, output, checkpoints),
            null,
            CancellationToken.None);

        Assert.Equal("扫描件里的文字", checkpoints.TryGetPage(2));
        Assert.Null(checkpoints.TryGetPage(1));
    }

    [Fact]
    public async Task Extract_text_reports_scans_when_no_ocr_engine_is_registered()
    {
        var output = new MemoryOutputTarget();

        var result = await new ExtractTextPdfHandler().HandleAsync(
            new ExtractTextPdfRequest(Source("mixed.pdf", CreateMixedPdf()), null, output),
            null,
            CancellationToken.None);

        Assert.Contains("没有文字层", result.Message);
        Assert.Contains("未做 OCR", result.Message);
    }

    [Fact]
    public async Task Extract_text_keeps_going_when_the_ocr_runtime_is_missing()
    {
        var output = new MemoryOutputTarget();
        var engine = new FakeOcrEngine(new PdfOcrUnavailableException("OCR 组件尚未下载。"));

        var result = await new ExtractTextPdfHandler(engine).HandleAsync(
            new ExtractTextPdfRequest(Source("mixed.pdf", CreateMixedPdf()), null, output),
            null,
            CancellationToken.None);

        var text = Encoding.UTF8.GetString(output.Files[result.OutputFiles[0]]);
        Assert.Contains("Alpha page", text);
        Assert.Contains("OCR 组件尚未下载", result.Message);
        Assert.Contains("第 2 页", text);
    }

    [Fact]
    public void Composer_puts_boxes_back_into_reading_order()
    {
        // 第二行的「（右）」先被识别到，仍应排在左边那段文字之后、第一行下面。
        var result = OcrTextComposer.Compose(
        [
            new OcrFragment("第二行左边", 0.9, 10, 120, 210, 150),
            new OcrFragment("第一行", 0.8, 10, 40, 110, 70),
            new OcrFragment("第二行右边", 0.7, 260, 122, 400, 152)
        ]);

        Assert.Equal("第一行\n第二行左边第二行右边", result.Text);
        Assert.InRange(result.Confidence, 0.79, 0.81);
    }

    [Fact]
    public void Composer_keeps_a_space_between_latin_words_but_not_between_chinese_characters()
    {
        var latin = OcrTextComposer.Compose(
            [new OcrFragment("Hello", 1, 0, 0, 100, 40), new OcrFragment("world", 1, 160, 2, 300, 42)]);
        var chinese = OcrTextComposer.Compose(
            [new OcrFragment("你好", 1, 0, 0, 100, 40), new OcrFragment("世界", 1, 160, 2, 300, 42)]);

        Assert.Equal("Hello world", latin.Text);
        Assert.Equal("你好世界", chinese.Text);
    }

    [Fact]
    public void Composer_ignores_blank_boxes()
    {
        var result = OcrTextComposer.Compose([new OcrFragment("   ", 0.5, 0, 0, 10, 10)]);

        Assert.Equal(string.Empty, result.Text);
        Assert.Equal(0, result.Confidence);
    }

    /// <summary>
    /// Runs the real Paddle OCR runtime against a rendered page. Needs the component archive:
    /// <c>powershell -File eng/build-ocr-component.ps1</c>, then set <c>AVAPDF_OCR_COMPONENT</c> to the
    /// zip path. Without the variable this reports nothing and passes, like the real-sample sweep.
    /// </summary>
    [Fact]
    public async Task Paddle_ocr_reads_a_rendered_scan()
    {
        var archive = Environment.GetEnvironmentVariable("AVAPDF_OCR_COMPONENT");
        if (string.IsNullOrWhiteSpace(archive) || !File.Exists(archive))
        {
            _output.WriteLine("未设置 AVAPDF_OCR_COMPONENT（指向 OCR 组件压缩包），跳过真实 OCR 验证。");
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), $"avapdf-ocr-test-{Guid.NewGuid():N}");
        try
        {
            var options = new PdfOcrOptions { RootDirectory = root };
            var installer = new PdfOcrComponentInstaller(options);
            await installer.InstallFromFileAsync(archive, null, CancellationToken.None);
            using var engine = new PaddleSharpPdfOcrEngine(options);

            var result = engine.Recognize(RenderScan("AvaPDF OCR 识别测试 2026"), CancellationToken.None);

            _output.WriteLine($"识别结果：{result.Text}（置信度 {result.Confidence:F2}）");
            Assert.Contains("2026", result.Text);
            Assert.Contains("AvaPDF", result.Text);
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

    private static byte[] RenderScan(string line)
    {
        const int width = 1200;
        const int height = 300;
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            var fonts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "msyh.ttc");
            using var typeface = File.Exists(fonts) ? SKTypeface.FromFile(fonts) : SKTypeface.Default;
            using var font = new SKFont(typeface, 56);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            canvas.DrawText(line, 60, 170, SKTextAlign.Left, font, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>第 1 页有文字层，第 2 页只有一张图片——即最常见的「正文 + 扫描页」混合文档。</summary>
    private static byte[] CreateMixedPdf()
    {
        var textPage = PdfDocument.Load(CreatePdf("Alpha page"));
        var scanPage = PdfDocument.Load(CreatePdfFromImages(RenderScan("Scanned page 2026")));
        return PdfDocument.Merge([textPage, scanPage], CancellationToken.None).ToBytes();
    }

    private static byte[] CreatePdfFromImages(byte[] png)
    {
        var output = new MemoryOutputTarget();
        new ImagesToPdfHandler()
            .HandleAsync(new ImagesToPdfRequest([Source("scan.png", png)], output), null, CancellationToken.None)
            .GetAwaiter()
            .GetResult();
        return output.Files.Values.Single();
    }

    private static byte[] CreatePdf(params string[] pageTexts) =>
        PdfDocument.Create(pdf =>
        {
            foreach (var text in pageTexts)
            {
                pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(text))));
            }
        }).ToBytes();

    private static IPdfSource Source(string name, byte[] bytes) =>
        new DelegatePdfSource(name, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

    private sealed class FakeOcrEngine : IPdfOcrEngine
    {
        private readonly string? _text;
        private readonly Exception? _failure;

        public FakeOcrEngine(string text) => _text = text;

        public FakeOcrEngine(Exception failure) => _failure = failure;

        public int Calls { get; private set; }

        public PdfOcrResult Recognize(byte[] pageImage, CancellationToken cancellationToken)
        {
            Calls++;
            if (_failure is not null)
            {
                throw _failure;
            }

            return new PdfOcrResult(_text!, 0.9);
        }
    }

    private sealed class FakeCheckpoints : IPdfOcrCheckpointStore
    {
        private readonly Dictionary<int, string> _pages = [];

        public string? TryGetPage(int pageNumber) =>
            _pages.TryGetValue(pageNumber, out var text) ? text : null;

        public void SavePage(int pageNumber, string text) => _pages[pageNumber] = text;
    }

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
