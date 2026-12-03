using System.Security.Cryptography;
using System.Text.Json;
using AvaPDF.Application.Abstractions;

namespace AvaPDF.Ocr.PaddleSharp;

/// <summary>
/// Downloads, verifies and unpacks the optional OCR runtime. Nothing is written to the install folder
/// until every file in the archive matches the manifest, so a broken download never leaves a
/// half-installed component behind.
/// </summary>
public sealed class PdfOcrComponentInstaller : IPdfOcrComponentInstaller
{
    private const int DownloadReportsPerSecond = 4;

    private readonly PdfOcrOptions _options;
    private readonly PdfOcrLayout _layout;
    private readonly HttpClient? _http;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public PdfOcrComponentInstaller(PdfOcrOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _layout = PdfOcrLayout.FromOptions(options);
        if (!string.IsNullOrWhiteSpace(options.DownloadUrl))
        {
            var handler = options.HttpHandlerFactory?.Invoke() ?? new HttpClientHandler();
            _http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("AvaPDF-OCR");
        }
    }

    public PdfOcrComponentStatus GetStatus()
    {
        if (!IsSupportedPlatform())
        {
            return PdfOcrComponentStatus.Unsupported(
                $"当前平台（{RunningPlatform()}）没有可用的 OCR 组件，扫描件页会留空。");
        }

        if (_layout.IsInstalled)
        {
            return new PdfOcrComponentStatus(
                PdfOcrComponentState.Installed,
                PdfOcrComponent.DownloadBytes,
                "OCR 组件已就绪：没有文字层的页面会自动识别。");
        }

        if (_http is null)
        {
            return PdfOcrComponentStatus.Unsupported("当前宿主没有配置 OCR 组件下载地址，扫描件页会留空。");
        }

        var megabytes = PdfOcrComponent.DownloadBytes / (1024 * 1024);
        return new PdfOcrComponentStatus(
            PdfOcrComponentState.Missing,
            PdfOcrComponent.DownloadBytes,
            $"下载 OCR 组件（约 {megabytes} MB）后，没有文字层的页面会识别成文字。");
    }

    public async Task InstallAsync(
        IProgress<PdfOcrComponentProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var status = GetStatus();
        if (status.State == PdfOcrComponentState.Installed)
        {
            progress?.Report(new PdfOcrComponentProgress(status.DownloadBytes, status.DownloadBytes, "OCR 组件已就绪。"));
            return;
        }

        if (status.State == PdfOcrComponentState.Unsupported || _http is null)
        {
            throw new PdfOcrUnavailableException(status.Description);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var archivePath = Path.Combine(Path.GetTempPath(), $"avapdf-ocr-{Guid.NewGuid():N}.zip");
        try
        {
            if (PdfOcrLayout.FromOptions(_options).IsInstalled)
            {
                progress?.Report(new PdfOcrComponentProgress(0, PdfOcrComponent.DownloadBytes, "OCR 组件已就绪。"));
                return;
            }

            using var response = await _http
                .GetAsync(_options.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new PdfOcrUnavailableException(
                    $"OCR 组件下载失败：服务器返回 HTTP {(int)response.StatusCode}。");
            }

            var total = response.Content.Headers.ContentLength;
            progress?.Report(new PdfOcrComponentProgress(0, total, "正在下载 OCR 组件…"));
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var target = File.Create(archivePath))
            {
                await CopyWithProgressAsync(source, target, total, progress, cancellationToken).ConfigureAwait(false);
            }

            await InstallFromArchiveAsync(archivePath, total, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new PdfOcrUnavailableException("OCR 组件下载超时，请稍后重试。");
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            throw new PdfOcrUnavailableException($"OCR 组件下载失败：{exception.Message}", exception);
        }
        finally
        {
            if (File.Exists(archivePath))
            {
                File.Delete(archivePath);
            }

            _gate.Release();
        }
    }

    /// <summary>Unpacks an archive that was fetched elsewhere (tests, a web host mounting a volume).</summary>
    internal Task InstallFromArchiveAsync(
        string archivePath,
        long? downloadBytes,
        IProgress<PdfOcrComponentProgress>? progress,
        CancellationToken cancellationToken) =>
        UnpackAsync(archivePath, downloadBytes ?? PdfOcrComponent.DownloadBytes, progress, cancellationToken);

    private async Task CopyWithProgressAsync(
        Stream source,
        Stream target,
        long? total,
        IProgress<PdfOcrComponentProgress>? progress,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        long received = 0;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            received += read;
            if (stopwatch.Elapsed >= TimeSpan.FromSeconds(1.0 / DownloadReportsPerSecond))
            {
                stopwatch.Restart();
                progress?.Report(new PdfOcrComponentProgress(received, total, DescribeDownload(received, total)));
            }
        }

        progress?.Report(new PdfOcrComponentProgress(received, total, DescribeDownload(received, total)));
    }

    private static string DescribeDownload(long received, long? total)
    {
        var megabytes = received / (1024.0 * 1024.0);
        return total is > 0
            ? $"正在下载 OCR 组件：{megabytes:F0} / {total.Value / (1024.0 * 1024.0):F0} MB"
            : $"正在下载 OCR 组件：{megabytes:F0} MB";
    }

    private async Task UnpackAsync(
        string archivePath,
        long downloadBytes,
        IProgress<PdfOcrComponentProgress>? progress,
        CancellationToken cancellationToken)
    {
        var staging = $"{_layout.Root}.staging-{Guid.NewGuid():N}";
        try
        {
            Directory.CreateDirectory(staging);
            using (var archive = System.IO.Compression.ZipFile.OpenRead(archivePath))
            {
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    var destination = ResolveEntryPath(staging, entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    await using var input = entry.Open();
                    await using var output = File.Create(destination);
                    await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                }
            }

            progress?.Report(new PdfOcrComponentProgress(downloadBytes, downloadBytes, "正在校验 OCR 组件…"));
            VerifyManifest(staging);

            if (Directory.Exists(_layout.Root))
            {
                Directory.Delete(_layout.Root, recursive: true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_layout.Root)!);
            Directory.Move(staging, _layout.Root);
            progress?.Report(new PdfOcrComponentProgress(downloadBytes, downloadBytes, "OCR 组件已安装。"));
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    private static string ResolveEntryPath(string staging, string entryName)
    {
        var destination = Path.GetFullPath(Path.Combine(staging, entryName));
        var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
        if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new PdfOcrUnavailableException($"OCR 组件包含非法路径：{entryName}。");
        }

        return destination;
    }

    private void VerifyManifest(string staging)
    {
        var manifestPath = Path.Combine(staging, PdfOcrComponent.ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            throw new PdfOcrUnavailableException("OCR 组件缺少 manifest.json，无法确认内容。");
        }

        PdfOcrManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize(
                File.ReadAllText(manifestPath),
                PdfOcrJsonContext.Default.PdfOcrManifest);
        }
        catch (JsonException exception)
        {
            throw new PdfOcrUnavailableException("OCR 组件的 manifest.json 无法解析。", exception);
        }

        if (manifest is null
            || !string.Equals(manifest.Component, "ocr", StringComparison.Ordinal)
            || !string.Equals(manifest.Version, PdfOcrComponent.Version, StringComparison.Ordinal)
            || !string.Equals(manifest.Runtime, PdfOcrComponent.Runtime, StringComparison.Ordinal))
        {
            throw new PdfOcrUnavailableException("OCR 组件与当前版本不匹配，请更新 AvaPDF 后重试。");
        }

        foreach (var (relativePath, expectedHash) in manifest.Files)
        {
            var file = ResolveEntryPath(staging, relativePath);
            if (!File.Exists(file))
            {
                throw new PdfOcrUnavailableException($"OCR 组件缺少文件：{relativePath}。");
            }

            using var stream = File.OpenRead(file);
            var actual = Convert.ToHexStringLower(SHA256.HashData(stream));
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new PdfOcrUnavailableException($"OCR 组件校验失败：{relativePath} 与清单不一致。");
            }
        }

        foreach (var prefix in new[] { "native/", "models/det/", "models/rec/", "models/cls/" })
        {
            if (!manifest.Files.Keys.Any(key => key.StartsWith(prefix, StringComparison.Ordinal)))
            {
                throw new PdfOcrUnavailableException($"OCR 组件缺少 {prefix} 内容。");
            }
        }
    }

    internal static bool IsSupportedPlatform() =>
        OperatingSystem.IsWindows()
        && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.X64;

    private static string RunningPlatform() =>
        $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} "
        + $"{System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}".ToLowerInvariant();
}
