using System.Text;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Images.Skia;
using AvaPDF.Pdf.OfficeIMO.Features;
using OfficeIMO.Pdf;
using Xunit;
using Xunit.Abstractions;

namespace AvaPDF.Tests;

/// <summary>
/// Sweeps a folder of real-world PDFs to measure how far the in-place image engine actually gets.
/// Opt-in on purpose: point <c>AVAPDF_COMPRESSION_SAMPLES</c> at a folder of scans and run
/// <c>dotnet test --filter RealSampleCoverage</c>. Without the variable this test reports nothing and passes.
/// Set <c>AVAPDF_COMPRESSION_REPORT</c> to a file path to also write the table as Markdown.
/// </summary>
public sealed class RealSampleCoverageTests
{
    private const int TargetDpi = 150;
    private const int JpegQuality = 80;

    private readonly ITestOutputHelper _output;

    public RealSampleCoverageTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task Report_compression_coverage_for_the_configured_samples()
    {
        var folder = Environment.GetEnvironmentVariable("AVAPDF_COMPRESSION_SAMPLES");
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            _output.WriteLine(
                "未设置 AVAPDF_COMPRESSION_SAMPLES（指向存放真实样本 PDF 的目录），跳过真实样本覆盖率统计。");
            return;
        }

        var files = Directory.EnumerateFiles(folder, "*.pdf", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Take(200)
            .ToArray();
        if (files.Length == 0)
        {
            _output.WriteLine($"{folder} 下没有 PDF 文件。");
            return;
        }

        var rows = new List<CoverageRow>(files.Length);
        foreach (var path in files)
        {
            rows.Add(await SweepAsync(path));
        }

        var report = BuildReport(folder, rows);
        _output.WriteLine(report);
        WriteReportIfRequested(report);
    }

    private static async Task<CoverageRow> SweepAsync(string path)
    {
        var name = Path.GetFileName(path);
        var bytes = await File.ReadAllBytesAsync(path);
        var source = Source(name, bytes);
        var pageCount = PdfDocument.Load(bytes).Read().PageCount;

        PdfCompressionCoverage coverage;
        try
        {
            // 验证模式：真的对每张图做一次空替换，才能得到"库到底接受哪些摆放"的真数据。
            coverage = await new PdfCompressionCoverageAnalyzer()
                .AnalyzeAsync(source, TargetDpi, verifyReplaceability: true, CancellationToken.None);
        }
        catch (Exception exception)
        {
            return new CoverageRow(name, pageCount, bytes.Length, 0, 0, 0, 0, bytes.Length, exception.GetType().Name);
        }

        var output = new MemoryOutputTarget();
        var request = new CompressPdfRequest(source, PdfCompressionMode.ReplaceImages, TargetDpi, JpegQuality, true, output);
        try
        {
            var result = await new CompressPdfHandler(new SkiaPdfImageEncoder())
                .HandleAsync(request, null, CancellationToken.None);
            var produced = output.Files[result.OutputFiles[0]];
            return new CoverageRow(
                name,
                pageCount,
                bytes.Length,
                coverage.TotalImages,
                coverage.CompressibleImages,
                coverage.ReplaceableImages,
                coverage.RejectedByStructure,
                produced.LongLength,
                produced.LongLength < bytes.LongLength ? "已缩小" : "保持原样");
        }
        catch (Exception exception)
        {
            return new CoverageRow(
                name,
                pageCount,
                bytes.Length,
                coverage.TotalImages,
                coverage.CompressibleImages,
                coverage.ReplaceableImages,
                coverage.RejectedByStructure,
                bytes.Length,
                exception.GetType().Name);
        }
    }

    private static string BuildReport(string folder, IReadOnlyList<CoverageRow> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"# 真实样本压缩覆盖率（{DateTime.Now:yyyy-MM-dd HH:mm}）");
        builder.AppendLine();
        builder.AppendLine($"样本目录：`{folder}`，共 {rows.Count} 份。目标 {TargetDpi} DPI / JPEG q{JpegQuality}，引擎为「原地替换图片」。");
        builder.AppendLine("「可替换」是对每张图做一次空替换实测得到的，不是推测。");
        builder.AppendLine();
        builder.AppendLine("| 文件 | 页数 | 原始 | 图片 | 可压 | 可替换 | 结构性拒绝 | 输出 | 结论 |");
        builder.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |");
        foreach (var row in rows)
        {
            builder.AppendLine(
                $"| {row.Name} | {row.Pages} | {FormatSize(row.OriginalBytes)} | {row.Images} | {row.Compressible} | {row.Replaceable} | {row.RejectedByStructure} | {FormatSize(row.OutputBytes)} | {row.Outcome} |");
        }

        var images = rows.Sum(row => row.Images);
        var compressible = rows.Sum(row => row.Compressible);
        var replaceable = rows.Sum(row => row.Replaceable);
        var rejected = rows.Sum(row => row.RejectedByStructure);
        var smaller = rows.Count(row => row.Outcome == "已缩小");
        var originalTotal = rows.Sum(row => row.OriginalBytes);
        var outputTotal = rows.Sum(row => row.OutputBytes);

        builder.AppendLine();
        builder.AppendLine("## 汇总");
        builder.AppendLine();
        builder.AppendLine($"- 图片总数 {images}，策略上可压 {compressible}，实测可替换 {replaceable}，结构性拒绝 {rejected}。");
        builder.AppendLine(
            $"- 覆盖可用率（库真的能替换的图片占全部图片）：{(images == 0 ? 0 : 100.0 * replaceable / images):F1}%（{replaceable}/{images}）。");
        builder.AppendLine($"- 实际变小 {smaller}/{rows.Count} 份，合计 {FormatSize(originalTotal)} → {FormatSize(outputTotal)}。");
        if (rejected > 0)
        {
            builder.AppendLine(
                "- 结构性拒绝说明图片位于裁剪路径或结构化内容中，原地替换引擎无法处理这类摆放，需要靠「图片版重建」或后续的 XObject 改写。");
        }

        return builder.ToString();
    }

    private static void WriteReportIfRequested(string report)
    {
        var path = Environment.GetEnvironmentVariable("AVAPDF_COMPRESSION_REPORT");
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, report, Encoding.UTF8);
    }

    private static string FormatSize(long bytes) => bytes >= 1024 * 1024
        ? $"{bytes / 1024.0 / 1024.0:F1} MB"
        : $"{Math.Max(1, bytes / 1024.0):F0} KB";

    private static IPdfSource Source(string name, byte[] bytes) =>
        new DelegatePdfSource(name, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

    private sealed record CoverageRow(
        string Name,
        int Pages,
        long OriginalBytes,
        int Images,
        int Compressible,
        int Replaceable,
        int RejectedByStructure,
        long OutputBytes,
        string Outcome);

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
