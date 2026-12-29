using Velopack;
using Velopack.Exceptions;
using Velopack.Sources;

namespace AvaPDF.Desktop.Services;

public interface IVelopackUpdateService
{
    /// <summary>
    /// True only when this process runs from a Velopack-managed installation. Portable zips and
    /// developer builds contain the Velopack library but have no Update.exe / sq.version, so they
    /// must download the installer instead of trying to self-update.
    /// </summary>
    bool IsInstalled { get; }

    Task ApplyUpdatesAndRestartAsync(Action<int>? progress = null, CancellationToken cancellationToken = default);
}

public sealed class VelopackUpdateService : IVelopackUpdateService
{
    private const string NotInstalledMessage = "当前是绿色版，自动更新不可用。请打开下载页，用安装包覆盖安装新版本。";

    private readonly Lazy<UpdateManager> _manager;

    public VelopackUpdateService(IProxySettingsService proxySettings)
    {
        _manager = new Lazy<UpdateManager>(() =>
        {
            var downloader = new ProxyHttpClientFileDownloader(proxySettings);
            return new UpdateManager(new GithubSource(AppInfo.GitHubUrl, null, false, downloader));
        });
    }

    public bool IsInstalled
    {
        get
        {
            if (AppInfo.IsPackaged)
            {
                return false;
            }

            try
            {
                return _manager.Value.IsInstalled;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Velopack 的定位器在未初始化或目录不可用时也会抛异常；对界面而言都等于“不能自更新”。
                return false;
            }
        }
    }

    public async Task ApplyUpdatesAndRestartAsync(Action<int>? progress = null, CancellationToken cancellationToken = default)
    {
        if (AppInfo.IsPackaged)
        {
            throw new InvalidOperationException(NotInstalledMessage);
        }

        UpdateManager manager;
        try
        {
            manager = _manager.Value;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException(NotInstalledMessage, exception);
        }

        if (!manager.IsInstalled)
        {
            throw new InvalidOperationException(NotInstalledMessage);
        }

        Velopack.UpdateInfo? updates;
        try
        {
            updates = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
        }
        catch (NotInstalledException exception)
        {
            throw new InvalidOperationException(NotInstalledMessage, exception);
        }

        if (updates is null)
        {
            throw new InvalidOperationException("更新包还在上传中，请稍后再试，或打开下载页手动更新。");
        }

        try
        {
            await manager.DownloadUpdatesAsync(updates, progress, cancellationToken).ConfigureAwait(false);
            manager.ApplyUpdatesAndRestart(updates.TargetFullRelease);
        }
        catch (NotInstalledException exception)
        {
            throw new InvalidOperationException(NotInstalledMessage, exception);
        }
    }
}

internal sealed class ProxyHttpClientFileDownloader(IProxySettingsService proxySettings) : HttpClientFileDownloader
{
    protected override HttpClientHandler CreateHttpClientHandler() => proxySettings.CreateHandler();
}
