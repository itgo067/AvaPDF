using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AvaPDF.Application.Abstractions;
using AvaPDF.Ocr.PaddleSharp;
using Xunit;
using Xunit.Abstractions;

namespace AvaPDF.Tests;

/// <summary>
/// The component installer is what stands between a user and OCR: it has to accept the archive the
/// installer ships or the user downloads, and reject anything else. These tests build tiny stand-in
/// archives, so they need no 120 MB payload. The component itself only exists for Windows x64, which is
/// why the installer - and these tests - stop early elsewhere.
/// </summary>
public sealed class PdfOcrComponentInstallerTests
{
    private readonly ITestOutputHelper _output;

    public PdfOcrComponentInstallerTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void Component_names_are_per_runtime()
    {
        Assert.Equal("AvaPDF-ocr-win-x64-v1.zip", AvaPDF.Ocr.PaddleSharp.PdfOcrComponent.ArchiveFileNameFor("win-x64"));
        Assert.Equal("AvaPDF-ocr-linux-x64-v1.zip", AvaPDF.Ocr.PaddleSharp.PdfOcrComponent.ArchiveFileNameFor("linux-x64"));
        Assert.True(AvaPDF.Ocr.PaddleSharp.PdfOcrComponent.IsPublishedRuntime("linux-x64"));
        Assert.False(AvaPDF.Ocr.PaddleSharp.PdfOcrComponent.IsPublishedRuntime("osx-arm64"));
    }

    [Fact]
    public async Task Installs_from_a_local_archive()
    {
        if (SkipWhenPlatformHasNoComponent())
        {
            return;
        }
        using var scope = new TempScope();
        var options = new PdfOcrOptions { RootDirectory = scope.Directory };

        var before = new PdfOcrComponentInstaller(options).GetStatus();
        Assert.Equal(PdfOcrComponentState.Missing, before.State);
        Assert.Contains("从文件安装", before.Description);

        await new PdfOcrComponentInstaller(options).InstallFromFileAsync(CreateArchive(scope, version: "1"));

        var status = new PdfOcrComponentInstaller(options).GetStatus();
        Assert.Equal(PdfOcrComponentState.Installed, status.State);
        Assert.True(File.Exists(Path.Combine(scope.Directory, "v1", "native", "paddle_inference_c.dll")));
        Assert.True(File.Exists(Path.Combine(scope.Directory, "v1", "models", "det", "inference.json")));
    }

    [Fact]
    public async Task Installs_from_the_archive_bundled_with_the_full_installer_without_network()
    {
        if (SkipWhenPlatformHasNoComponent())
        {
            return;
        }

        using var scope = new TempScope();
        var options = new PdfOcrOptions
        {
            RootDirectory = scope.Directory,
            // 空下载地址 = 完全离线：能装上就说明走的是安装包自带的副本。
            DownloadUrl = string.Empty,
            BundledArchivePath = CreateArchive(scope, version: "1")
        };
        var installer = new PdfOcrComponentInstaller(options);

        var before = installer.GetStatus();
        await installer.InstallAsync(progress: null, CancellationToken.None);

        Assert.Equal(PdfOcrComponentState.Missing, before.State);
        Assert.Contains("安装包已附带", before.Description);
        Assert.True(before.IsBundled);
        Assert.Equal(PdfOcrComponentState.Installed, installer.GetStatus().State);
    }

    [Fact]
    public async Task Rejects_an_archive_whose_file_does_not_match_the_manifest()
    {
        if (SkipWhenPlatformHasNoComponent())
        {
            return;
        }

        using var scope = new TempScope();
        var archive = CreateArchive(scope, version: "1", tamperNative: true);
        var options = new PdfOcrOptions { RootDirectory = scope.Directory };
        var installer = new PdfOcrComponentInstaller(options);

        var failure = await Assert.ThrowsAsync<PdfOcrUnavailableException>(
            () => installer.InstallFromFileAsync(archive));

        Assert.Contains("校验失败", failure.Message);
        Assert.Equal(PdfOcrComponentState.Missing, installer.GetStatus().State);
    }

    [Fact]
    public async Task Rejects_an_archive_from_another_component_version()
    {
        if (SkipWhenPlatformHasNoComponent())
        {
            return;
        }

        using var scope = new TempScope();
        var archive = CreateArchive(scope, version: "999");
        var installer = new PdfOcrComponentInstaller(new PdfOcrOptions { RootDirectory = scope.Directory });

        var failure = await Assert.ThrowsAsync<PdfOcrUnavailableException>(
            () => installer.InstallFromFileAsync(archive));

        Assert.Contains("不匹配", failure.Message);
    }

    [Fact]
    public async Task Reports_a_missing_archive_instead_of_silently_doing_nothing()
    {
        if (SkipWhenPlatformHasNoComponent())
        {
            return;
        }

        using var scope = new TempScope();
        var installer = new PdfOcrComponentInstaller(new PdfOcrOptions { RootDirectory = scope.Directory });

        var failure = await Assert.ThrowsAsync<PdfOcrUnavailableException>(
            () => installer.InstallFromFileAsync(Path.Combine(scope.Directory, "missing.zip")));

        Assert.Contains("找不到", failure.Message);
    }

    /// <summary>组件只对已发布运行时（win-x64 / linux-x64）可用，其它平台跳过安装用例。</summary>
    private bool SkipWhenPlatformHasNoComponent()
    {
        if (AvaPDF.Ocr.PaddleSharp.PdfOcrComponent.IsPublishedRuntime(AvaPDF.Ocr.PaddleSharp.PdfOcrComponent.Runtime))
        {
            return false;
        }

        _output.WriteLine($"当前平台（{AvaPDF.Ocr.PaddleSharp.PdfOcrComponent.Runtime}）没有 OCR 组件，跳过安装测试。");
        return true;
    }

    /// <summary>符合组件格式的最小压缩包：清单 + 四类目录各一个文件。</summary>
    private static string CreateArchive(TempScope scope, string version, bool tamperNative = false)
    {
        var staging = Path.Combine(scope.Directory, $"staging-{Guid.NewGuid():N}");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["native/paddle_inference_c.dll"] = Encoding.UTF8.GetBytes("not-a-real-dll"),
            ["models/det/inference.json"] = Encoding.UTF8.GetBytes("{}"),
            ["models/rec/inference.yml"] = Encoding.UTF8.GetBytes("PostProcess: {}"),
            ["models/cls/inference.pdmodel"] = Encoding.UTF8.GetBytes("0")
        };
        foreach (var (relative, content) in files)
        {
            var path = Path.Combine(staging, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
        }

        var manifest = new
        {
            component = "ocr",
            version,
            runtime = PdfOcrComponent.Runtime,
            files = files.ToDictionary(
                pair => pair.Key,
                pair => Convert.ToHexStringLower(SHA256.HashData(pair.Value)),
                StringComparer.Ordinal)
        };
        File.WriteAllText(
            Path.Combine(staging, PdfOcrComponent.ManifestFileName),
            JsonSerializer.Serialize(manifest));

        if (tamperNative)
        {
            File.WriteAllBytes(Path.Combine(staging, "native", "paddle_inference_c.dll"), "tampered"u8.ToArray());
        }

        var archive = Path.Combine(scope.Directory, $"component-{Guid.NewGuid():N}.zip");
        ZipFile.CreateFromDirectory(staging, archive);
        return archive;
    }

    private sealed class TempScope : IDisposable
    {
        public TempScope()
        {
            Directory = Path.Combine(Path.GetTempPath(), $"avapdf-ocr-test-{Guid.NewGuid():N}");
            System.IO.Directory.CreateDirectory(Directory);
        }

        public string Directory { get; }

        public void Dispose()
        {
            try
            {
                if (System.IO.Directory.Exists(Directory))
                {
                    System.IO.Directory.Delete(Directory, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // 临时目录清理失败不应让测试失败。
            }
        }
    }
}
