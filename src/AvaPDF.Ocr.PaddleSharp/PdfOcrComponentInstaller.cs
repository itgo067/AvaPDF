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

        if (TryGetBundledArchive(out _))
        {
            return new PdfOcrComponentStatus(
                PdfOcrComponentState.Missing,
                PdfOcrComponent.DownloadBytes,
                "安装包已附带 OCR 组件，点一次即可安装，不需要联网。",
                IsBundled: true);
        }

        if (_http is null)
        {
            // 没配置下载地址不等于装不了：用户仍可以用「从文件安装」导入压缩包。
            return new PdfOcrComponentStatus(
                PdfOcrComponentState.Missing,
                PdfOcrComponent.DownloadBytes,
                "用「从文件安装」导入 OCR 组件压缩包后，扫描页会自动识别。");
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

        if (status.State == PdfOcrComponentState.Unsupported)
        {
            throw new PdfOcrUnavailableException(status.Description);
        }

        // 完整版安装包自带组件：直接本地装，不走网络（GitHub 在部分网络下根本连不上）。
        if (TryGetBundledArchive(out var bundled))
        {
            await InstallFromFileAsync(bundled, progress, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_http is null)
        {
            throw new PdfOcrUnavailableException(
                "没有可用的 OCR 组件来源：请使用完整版安装包，或用「从文件安装」导入组件压缩包。");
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
                    $"OCR 组件下载失败：服务器返回 HTTP {(int)response.StatusCode}。"
                    + "如果当前网络无法访问 GitHub，请改用完整版安装包，或用「从文件安装」导入组件压缩包。");
            }

            var total = response.Content.Headers.ContentLength;
            progress?.Report(new PdfOcrComponentProgress(0, total, "正在下载 OCR 组件…"));
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var target = File.Create(archivePath))
            {
                await CopyWithProgressAsync(source, target, total, progress, cancellationToken).ConfigureAwait(false);
            }

            await UnpackAsync(archivePath, total ?? PdfOcrComponent.DownloadBytes, progress, cancellationToken)
                .ConfigureAwait(false);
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

    public async Task InstallFromFileAsync(
        string archivePath,
        IProgress<PdfOcrComponentProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        if (!IsSupportedPlatform())
        {
            throw new PdfOcrUnavailableException(
                $"当前平台（{RunningPlatform()}）没有可用的 OCR 组件，扫描件页会留空。");
        }

        if (PdfOcrLayout.FromOptions(_options).IsInstalled)
        {
            progress?.Report(new PdfOcrComponentProgress(0, PdfOcrComponent.DownloadBytes, "OCR 组件已就绪。"));
            return;
        }

        if (!File.Exists(archivePath))
        {
            throw new PdfOcrUnavailableException($"找不到 OCR 组件压缩包：{archivePath}。");
        }

        var size = new FileInfo(archivePath).Length;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (PdfOcrLayout.FromOptions(_options).IsInstalled)
            {
                progress?.Report(new PdfOcrComponentProgress(size, size, "OCR 组件已就绪。"));
                return;
            }

            progress?.Report(new PdfOcrComponentProgress(0, size, "正在安装 OCR 组件…"));
            await UnpackAsync(archivePath, size, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new PdfOcrUnavailableException($"OCR 组件安装失败：{exception.Message}", exception);
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool TryGetBundledArchive(out string archivePath)
    {
        archivePath = _options.BundledArchivePath ?? string.Empty;
        return !string.IsNullOrWhiteSpace(archivePath) && File.Exists(archivePath);
    }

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
