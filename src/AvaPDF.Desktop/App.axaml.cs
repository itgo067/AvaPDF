using AvaPDF.Application.Operations;
using AvaPDF.Converters.OfficeIMO;
using AvaPDF.Desktop.Services;
using AvaPDF.Desktop.ViewModels;
using AvaPDF.Desktop.Views;
using AvaPDF.Images.Skia;
using AvaPDF.Ocr.PaddleSharp;
using AvaPDF.Signing.OfficeIMO;
using AvaPDF.Pdf.OfficeIMO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;

namespace AvaPDF.Desktop;

public sealed partial class App : Avalonia.Application
{
    private static readonly TimeSpan QuickActionQueueTimeout = TimeSpan.FromMinutes(2);

    private readonly SemaphoreSlim _quickActionGate = new(1, 1);
    private TrayWindowService? _tray;
    private MainWindow? _mainWindow;
    private MainWindowViewModel? _viewModel;
    private IShellService? _shell;

    /// <summary>
    /// Set by <see cref="Program"/> for the process that owns the single-instance lock.
    /// </summary>
    internal static SingleInstanceService? SingleInstance { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var startupOptions = StartupOptions.Parse(desktop.Args);
            if (startupOptions.SelfTest)
            {
                RunSelfTest(startupOptions.SelfTestDirectory!);
                return;
            }

            var trayIcon = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://AvaPDF.Desktop/Assets/AppIcon.ico"))),
                ToolTipText = "AvaPDF · 本地 PDF 工作台"
            };
            trayIcon.Clicked += OnTrayIconClicked;
            var trayIcons = new TrayIcons { trayIcon };
            SetValue(TrayIcon.IconsProperty, trayIcons);
            if (trayIcons is { Count: > 0 })
            {
                var menu = new NativeMenu();
                menu.Items.Add(new NativeMenuItem { Header = "显示主窗口" });
                menu.Items.Add(new NativeMenuItem { Header = "隐藏主窗口" });
                menu.Items.Add(new NativeMenuItemSeparator());
                menu.Items.Add(new NativeMenuItem { Header = "打开输出目录" });
                menu.Items.Add(new NativeMenuItemSeparator());
                menu.Items.Add(new NativeMenuItem { Header = "退出 AvaPDF" });
                ((NativeMenuItem)menu.Items[0]).Click += OnTrayShowClick;
                ((NativeMenuItem)menu.Items[1]).Click += OnTrayHideClick;
                ((NativeMenuItem)menu.Items[3]).Click += OnTrayOpenOutputClick;
                ((NativeMenuItem)menu.Items[5]).Click += OnTrayExitClick;
                trayIcons[0].Menu = menu;
            }
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var provider = BuildServices();
            provider.GetRequiredService<IThemeService>().ApplySavedTheme();
            var viewModel = provider.GetRequiredService<MainWindowViewModel>();
            var mainWindow = new MainWindow
            {
                DataContext = viewModel
            };
            _mainWindow = mainWindow;
            _viewModel = viewModel;
            _shell = provider.GetRequiredService<IShellService>();
            _tray = new TrayWindowService(
                () =>
                {
                    mainWindow.Show();
                    mainWindow.WindowState = WindowState.Normal;
                    mainWindow.Activate();
                },
                () => mainWindow.Hide(),
                () => desktop.Shutdown());
            // 后启动的实例把命令行交到这里：把窗口提到前台，再按参数载入文件或工具。
            SingleInstance?.HandleArguments(arguments =>
                Dispatcher.UIThread.Post(() => _ = HandleForwardedArgumentsAsync(arguments)));
            mainWindow.Closing += (_, e) =>
            {
                if (_tray.ShouldCancelClose)
                {
                    e.Cancel = true;
                    _tray.Hide();
                }
            };
            desktop.MainWindow = mainWindow;
            mainWindow.Loaded += async (_, _) =>
            {
                await viewModel.ApplyStartupOptions(startupOptions);
                await viewModel.CheckForUpdatesAsync();
            };

            if (provider.GetRequiredService<IFileDialogService>() is FileDialogService dialogs)
            {
                dialogs.TopLevel = mainWindow;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnTrayIconClicked(object? sender, EventArgs e)
    {
        if (_mainWindow is null || _tray is null)
        {
            return;
        }
        if (_mainWindow.IsVisible)
        {
            _tray.Hide();
        }
        else
        {
            _tray.Show();
        }
    }

    private void OnTrayShowClick(object? sender, EventArgs e) => _tray?.Show();

    private void OnTrayHideClick(object? sender, EventArgs e) => _tray?.Hide();

    private void OnTrayOpenOutputClick(object? sender, EventArgs e)
    {
        if (_shell is not null && _viewModel is not null)
        {
            _shell.OpenFolder(_viewModel.Workspace.OutputDirectory);
        }
    }

    private void OnTrayExitClick(object? sender, EventArgs e) => _tray?.Exit();

    /// <summary>
    /// Applies the command line of a second launch inside this process instead of starting another one.
    /// </summary>
    private async Task HandleForwardedArgumentsAsync(IReadOnlyList<string> arguments)
    {
        if (_mainWindow is null || _viewModel is null || _tray is null)
        {
            return;
        }

        try
        {
            // 再次启动通常只想看到窗口，所以先提上来，再处理参数。
            _tray.Show();
            var options = StartupOptions.Parse(arguments);
            if (options.SelfTest)
            {
                return;
            }

            if (options.AutoRun)
            {
                await RunForwardedQuickActionAsync(options);
                return;
            }

            await _viewModel.ApplyStartupOptions(options);
        }
        catch (Exception exception)
        {
            _viewModel.Workspace.StatusMessage = $"处理外部启动请求失败：{exception.Message}";
        }
    }

    /// <summary>
    /// 快速任务会占用整个工作区：排在上一个任务后面执行，而不是直接丢掉。
    /// </summary>
    private async Task RunForwardedQuickActionAsync(StartupOptions options)
    {
        await _quickActionGate.WaitAsync();
        try
        {
            if (!await WaitForIdleWorkspaceAsync(QuickActionQueueTimeout))
            {
                _viewModel!.Workspace.StatusMessage = "已收到外部快速任务，但当前任务一直没有结束，已放弃排队。";
                return;
            }

            await _viewModel!.ApplyStartupOptions(options);
        }
        finally
        {
            _quickActionGate.Release();
        }
    }

    private async Task<bool> WaitForIdleWorkspaceAsync(TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (_viewModel is { Workspace.IsRunning: true })
        {
            if (Environment.TickCount64 >= deadline)
            {
                return false;
            }

            await Task.Delay(200);
        }

        return true;
    }

    private static ServiceProvider BuildServices()
    {
        var services = new ServiceCollection();
        services.AddOfficeImoPdf();
        services.AddOfficeImoDocumentConverters();
        services.AddSkiaPdfImages();
        services.AddX509PdfSigning();
        // OCR 运行时体积很大（原生库 + 模型约 340 MB），作为可选组件在首次使用时下载。
        services.AddPaddleSharpPdfOcr(options =>
        {
            if (!AppInfo.IsPackaged)
            {
                options.DownloadUrl = $"{AppInfo.GitHubUrl}/releases/latest/download/{PdfOcrComponent.ArchiveFileName}";
            }
            // 安装包把组件放在 current\ocr 子目录里；有它就不走网络。
            options.BundledArchivePath = Path.Combine(
                AppContext.BaseDirectory,
                "ocr",
                PdfOcrComponent.ArchiveFileName);
            options.HttpHandlerFactory = () => new ProxySettingsService().CreateHandler();
        });
        services.AddSingleton<IFileDialogService, FileDialogService>();
        services.AddSingleton<IShellService, ShellService>();
        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton<IUpdateService, UpdateService>();
        services.AddSingleton<IVelopackUpdateService, VelopackUpdateService>();
        services.AddSingleton<IProxySettingsService, ProxySettingsService>();
        services.AddSingleton<IToolPreferencesService, ToolPreferencesService>();
        services.AddSingleton<MainWindowViewModel>();
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Runs the built-in self test and terminates with a matching exit code.
    /// Release verification calls this so the checks run inside the artifact that ships.
    /// </summary>
    private static void RunSelfTest(string outputDirectory)
    {
        var exitCode = 1;
        try
        {
            using var provider = BuildServices();
            var handlers = provider.GetServices<IPdfOperationHandler>().ToArray();
            var failures = AvaPDF.Desktop.SelfTest.DesktopSelfTest
                .RunAsync(handlers, outputDirectory)
                .GetAwaiter()
                .GetResult();
            exitCode = failures == 0 ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"自检未完成：{exception}");
        }
        finally
        {
            Environment.Exit(exitCode);
        }
    }
}
