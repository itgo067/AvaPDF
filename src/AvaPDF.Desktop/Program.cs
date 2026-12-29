using AvaPDF.Desktop.Services;
using Avalonia;

namespace AvaPDF.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // MSIX / Store installs are managed by Microsoft Store and never carry the Velopack shell hook.
        if (!AppInfo.IsPackaged)
        {
            var velopack = Velopack.VelopackApp.Build();
            if (OperatingSystem.IsWindows())
            {
                velopack = velopack
                    .OnAfterInstallFastCallback(_ => Services.VelopackShellIntegration.Install())
                    .OnAfterUpdateFastCallback(_ => Services.VelopackShellIntegration.Install())
                    .OnBeforeUninstallFastCallback(_ => Services.VelopackShellIntegration.Uninstall());
            }
            velopack.Run();
        }

        if (StartupOptions.IsSelfTestRequested(args))
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
            return;
        }

        var instance = SingleInstanceService.StartUp(args);
        if (instance is null)
        {
            // 命令行已交给正在运行的实例（或它正在退出），不再开第二个窗口和托盘图标。
            return;
        }

        App.SingleInstance = instance;
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            App.SingleInstance = null;
            instance.Dispose();
        }
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .LogToTrace();
}
