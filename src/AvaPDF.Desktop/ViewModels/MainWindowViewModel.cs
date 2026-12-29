using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Desktop.Services;
using AvaPDF.Domain;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ursa.Controls;

namespace AvaPDF.Desktop.ViewModels;

public sealed record ThemeOption(AppThemeMode Mode, string Label, string Glyph);

public sealed record ProxyOption(ProxyMode Mode, string Label);

public partial class MainWindowViewModel : ObservableObject
{
    private readonly IThemeService _themeService;
    private readonly IShellService _shell;
    private readonly IUpdateService? _updateService;
    private readonly IVelopackUpdateService? _velopackUpdateService;
    private readonly IProxySettingsService? _proxySettings;
    private readonly IToolPreferencesService? _toolPreferences;
    private readonly List<PdfOperationKind> _favorites = [];
    private readonly List<PdfOperationKind> _recent = [];

    [ObservableProperty]
    private PdfToolDescriptor _selectedTool;

    [ObservableProperty]
    private ProxyOption _selectedProxyOption;

    [ObservableProperty]
    private string _customProxyAddress = string.Empty;

    [ObservableProperty]
    private string _proxyErrorMessage = string.Empty;

    [ObservableProperty]
    private bool _isUpdating;

    [ObservableProperty]
    private int _updateProgress;

    [ObservableProperty]
    private string _updateErrorMessage = string.Empty;

    [ObservableProperty]
    private UpdateInfo? _availableUpdate;

    /// <summary>Velopack 安装版才提供“下载并重启更新”；绿色版只给下载页。</summary>
    [ObservableProperty]
    private bool _canAutoUpdate;

    [ObservableProperty]
    private ThemeOption _selectedThemeOption;

    [ObservableProperty]
    private object? _selectedNavigationNode;

    [ObservableProperty]
    private bool _isSettingsVisible;

    [ObservableProperty]
    private bool _isHelpVisible;

    /// <summary>Settings and help take over the content area; the workspace hides while either is open.</summary>
    public bool IsWorkspaceVisible => !IsSettingsVisible && !IsHelpVisible;

    partial void OnIsSettingsVisibleChanged(bool value) => OnPropertyChanged(nameof(IsWorkspaceVisible));

    partial void OnIsHelpVisibleChanged(bool value) => OnPropertyChanged(nameof(IsWorkspaceVisible));

    public HelpViewModel Help { get; } = new();

    public MainWindowViewModel(
        PdfJobService jobs,
        IFileDialogService dialogs,
        IShellService shell,
        IThemeService themeService,
        IUpdateService? updateService = null,
        IVelopackUpdateService? velopackUpdateService = null,
        IProxySettingsService? proxySettings = null,
        IPdfRotationInspector? rotationInspector = null,
        IPdfFormInspector? formInspector = null,
        IPdfBookmarkInspector? bookmarkInspector = null,
        IPdfSignatureInspector? signatureInspector = null,
        IToolPreferencesService? toolPreferences = null,
        IPdfOcrComponentInstaller? ocrComponent = null)
    {
        _toolPreferences = toolPreferences;
        _themeService = themeService;
        _shell = shell;
        _updateService = updateService;
        _velopackUpdateService = velopackUpdateService;
        _canAutoUpdate = velopackUpdateService?.IsInstalled ?? false;
        _proxySettings = proxySettings;
        ProxyOptions =
        [
            new ProxyOption(ProxyMode.System, "跟随系统代理"),
            new ProxyOption(ProxyMode.Disabled, "不使用代理"),
            new ProxyOption(ProxyMode.Custom, "自定义 HTTP 代理")
        ];
        _selectedProxyOption = ProxyOptions[0];
        if (proxySettings is not null)
        {
            _selectedProxyOption = ProxyOptions.Single(option => option.Mode == proxySettings.Mode);
            _customProxyAddress = proxySettings.Address;
        }
        Tools = PdfToolCatalog.Tools;
        ThemeOptions =
        [
            new ThemeOption(AppThemeMode.System, "跟随系统", "◐"),
            new ThemeOption(AppThemeMode.Light, "亮色模式", "☀"),
            new ThemeOption(AppThemeMode.Dark, "暗色模式", "☾")
        ];
        _selectedThemeOption = ThemeOptions.Single(option => option.Mode == themeService.CurrentMode);
        Workspace = new ToolWorkspaceViewModel(jobs, dialogs, shell, rotationInspector, formInspector, bookmarkInspector, signatureInspector, ocrComponent);
        _selectedTool = Tools[0];
        Workspace.Configure(_selectedTool);
        // 初始默认工具不算“最近使用”：只有用户真的选了工具（包括启动参数指定）才记录。
        RefreshToolCategories();
    }

    public IReadOnlyList<PdfToolDescriptor> Tools { get; }

    /// <summary>Sidebar groups after the current search filter; rebuilt whenever the query changes.</summary>
    [ObservableProperty]
    private IReadOnlyList<NavMenuItem> _toolCategories = [];

    [ObservableProperty]
    private string _toolSearchText = string.Empty;

    [ObservableProperty]
    private string _toolCountText = string.Empty;

    [ObservableProperty]
    private bool _hasToolResults = true;

    /// <summary>Number of tools currently listed in the sidebar.</summary>
    public int VisibleToolCount { get; private set; }

    public bool IsCurrentToolFavorite => IsFavorite(SelectedTool.Kind);

    /// <summary>★ / ☆ for the “collect the current tool” button.</summary>
    public string FavoriteGlyph => IsCurrentToolFavorite ? "★" : "☆";

    [RelayCommand]
    private void ToggleCurrentToolFavorite()
    {
        ToggleFavorite(SelectedTool.Kind);
        RefreshToolCategories();
        OnPropertyChanged(nameof(IsCurrentToolFavorite));
        OnPropertyChanged(nameof(FavoriteGlyph));
    }

    private IReadOnlyList<PdfOperationKind> FavoriteKinds => _toolPreferences?.Favorites ?? _favorites;

    private IReadOnlyList<PdfOperationKind> RecentKinds => _toolPreferences?.Recent ?? _recent;

    private bool IsFavorite(PdfOperationKind kind) => FavoriteKinds.Contains(kind);

    private void ToggleFavorite(PdfOperationKind kind)
    {
        if (_toolPreferences is not null)
        {
            _toolPreferences.ToggleFavorite(kind);
            return;
        }

        if (!_favorites.Remove(kind))
        {
            _favorites.Add(kind);
        }
    }

    private void RecordUse(PdfOperationKind kind)
    {
        if (_toolPreferences is not null)
        {
            _toolPreferences.RecordUse(kind);
            return;
        }

        if (_recent.Count > 0 && _recent[0] == kind)
        {
            return;
        }

        _recent.Remove(kind);
        _recent.Insert(0, kind);
        if (_recent.Count > ToolPreferencesService.MaximumRecent)
        {
            _recent.RemoveRange(ToolPreferencesService.MaximumRecent, _recent.Count - ToolPreferencesService.MaximumRecent);
        }
    }

    private void RefreshToolCategories()
    {
        var matches = PdfToolSearch.Find(ToolSearchText, Tools);
        var searching = !string.IsNullOrWhiteSpace(ToolSearchText);
        var visibleKinds = matches.Select(tool => tool.Kind).ToHashSet();
        var groups = new List<NavMenuItem>();

        // 收藏与最近使用固定在最上面，也跟随搜索过滤。
        AddPinnedGroup(groups, "收藏", FavoriteKinds, visibleKinds);
        AddPinnedGroup(groups, "最近使用", RecentKinds, visibleKinds);

        foreach (var group in PdfToolSearch.Group(matches))
        {
            var expanded = searching
                || group.Tools.Any(tool => tool.Kind == SelectedTool.Kind);
            groups.Add(new NavMenuItem
            {
                Header = $"{group.Category}   {group.Tools.Count}",
                Icon = ToolIcon.CreateCategoryDot(group.Category),
                IsVerticalCollapsed = !expanded,
                ItemsSource = group.Tools.Select(tool => new NavMenuItem
                {
                    Header = tool.Name,
                    Icon = ToolIcon.Create(tool, group.Category),
                    Command = SelectToolCommand,
                    CommandParameter = tool
                }).ToArray()
            });
        }

        ToolCategories = groups;
        VisibleToolCount = matches.Count;
        ToolCountText = searching
            ? $"搜索结果  /  {matches.Count}"
            : $"工具箱  /  {matches.Count}";
        HasToolResults = matches.Count > 0;

        // 重建分组后旧节点已不在树上，把高亮重新指向当前工具，避免侧边栏“看不见选中项”。
        var selection = groups
            .SelectMany(group => group.ItemsSource?.Cast<NavMenuItem>() ?? [])
            .FirstOrDefault(item => item.CommandParameter is PdfToolDescriptor tool && tool.Kind == SelectedTool.Kind);
        if (selection is not null)
        {
            SelectedNavigationNode = selection;
        }
    }

    private void AddPinnedGroup(
        ICollection<NavMenuItem> groups,
        string title,
        IReadOnlyList<PdfOperationKind> kinds,
        IReadOnlySet<PdfOperationKind> visibleKinds)
    {
        var tools = kinds
            .Where(visibleKinds.Contains)
            .Select(kind => Tools.FirstOrDefault(tool => tool.Kind == kind))
            .Where(tool => tool is not null)
            .Select(tool => tool!)
            .ToArray();
        if (tools.Length == 0)
        {
            return;
        }

        groups.Add(new NavMenuItem
        {
            Header = $"{title}   {tools.Length}",
            Icon = ToolIcon.CreateCategoryDot(title),
            IsVerticalCollapsed = false,
            ItemsSource = tools.Select(tool => new NavMenuItem
            {
                Header = tool.Name,
                Icon = ToolIcon.Create(tool, tool.Category),
                Command = SelectToolCommand,
                CommandParameter = tool
            }).ToArray()
        });
    }

    [RelayCommand]
    private void ClearToolSearch() => ToolSearchText = string.Empty;

    partial void OnToolSearchTextChanged(string value) => RefreshToolCategories();

    partial void OnSelectedToolChanged(PdfToolDescriptor value)
    {
        CloseOverlays();
        Workspace.Configure(value);
        RecordUse(value.Kind);
        OnPropertyChanged(nameof(IsCurrentToolFavorite));
        OnPropertyChanged(nameof(FavoriteGlyph));
        // 最近使用顺序、收藏高亮都随选中变化，需要重建一次；搜索词不变所以筛选不被清掉。
        RefreshToolCategories();
    }

    public IReadOnlyList<ThemeOption> ThemeOptions { get; }

    public IReadOnlyList<ProxyOption> ProxyOptions { get; }

    public bool IsCustomProxy => SelectedProxyOption.Mode == ProxyMode.Custom;

    public string ProxyDescription => AppInfo.IsPackaged
        ? "网络代理设置；微软商店版由 Microsoft Store 更新。应用不会保存代理账号或密码。"
        : "更新检查和下载使用的网络代理；应用不会保存代理账号或密码。";

    public ToolWorkspaceViewModel Workspace { get; }

    public bool HasUpdate => AvailableUpdate is not null;

    public string UpdateMessage => AvailableUpdate is null
        ? string.Empty
        : $"发现 AvaPDF {AvailableUpdate.LatestVersion} 可更新（当前 {AvailableUpdate.CurrentVersion}）"
          + (CanAutoUpdate ? string.Empty : " · 绿色版请打开下载页更新");

    public async Task CheckForUpdatesAsync()
    {
        if (_updateService is not null)
        {
            AvailableUpdate = await _updateService.CheckForUpdateAsync();
        }
    }

    public void OpenUpdate()
    {
        if (AvailableUpdate is not null)
        {
            _shell.OpenFile(AvailableUpdate.ReleaseUrl);
        }
    }

    public void IgnoreUpdate()
    {
        if (AvailableUpdate is not null && _updateService is not null)
        {
            _updateService.IgnoreVersion(AvailableUpdate.LatestVersion);
            AvailableUpdate = null;
        }
    }

    public void SaveProxySettings()
    {
        if (_proxySettings is null)
        {
            return;
        }
        try
        {
            _proxySettings.Set(SelectedProxyOption.Mode, CustomProxyAddress);
            ProxyErrorMessage = string.Empty;
        }
        catch (Exception exception) when (exception is ArgumentException)
        {
            ProxyErrorMessage = exception.Message;
        }
    }

    public async Task ApplyUpdateAsync()
    {
        if (_velopackUpdateService is null || IsUpdating)
        {
            return;
        }
        if (!_velopackUpdateService.IsInstalled)
        {
            // 绿色版没有 Velopack 布局，直接把用户送到下载页，避免 Velopack 抛出英文异常。
            OpenUpdate();
            return;
        }
        IsUpdating = true;
        UpdateErrorMessage = string.Empty;
        UpdateProgress = 0;
        try
        {
            await _velopackUpdateService.ApplyUpdatesAndRestartAsync(percent => UpdateProgress = percent);
        }
        catch (Exception exception)
        {
            UpdateErrorMessage = $"更新失败：{exception.Message}";
            IsUpdating = false;
        }
    }

    public async Task ApplyStartupOptions(StartupOptions options)
    {
        if (options.AutoRun)
        {
            await ApplyQuickAction(options);
            return;
        }

        if (options.Tool.HasValue)
        {
            SelectedTool = PdfToolCatalog.Get(options.Tool.Value);
        }
        else if (options.Files.Count > 0)
        {
            var selection = ShellFileClassifier.Classify(options.Files);
            PdfOperationKind? inferredTool = selection switch
            {
                ShellSelectionKind.SinglePdf => PdfOperationKind.ExtractText,
                ShellSelectionKind.MultiplePdfs => PdfOperationKind.Merge,
                ShellSelectionKind.SingleImage or ShellSelectionKind.MultipleImages => PdfOperationKind.ImagesToPdf,
                ShellSelectionKind.SingleDocument or ShellSelectionKind.MultipleDocuments => ShellFileClassifier.GetConversionTool(options.Files[0]),
                _ => null
            };
            if (inferredTool.HasValue)
            {
                SelectedTool = PdfToolCatalog.Get(inferredTool.Value);
            }
        }

        var accepted = options.Files
            .Where(File.Exists)
            .Where(path => FileDialogService.IsSupportedFile(path, SelectedTool.InputKind))
            .ToArray();
        Workspace.AddFiles(accepted);
        var rejected = options.Files.Count - accepted.Length;
        if (!string.IsNullOrWhiteSpace(options.Error))
        {
            Workspace.StatusMessage = options.Error;
        }
        else if (rejected > 0)
        {
            Workspace.StatusMessage = $"已忽略 {rejected} 个不存在或格式不匹配的启动文件。";
        }
        else if (accepted.Length > 0)
        {
            Workspace.StatusMessage = $"已从外部调用载入 {accepted.Length} 个文件，请确认后开始处理。";
        }
    }

    private async Task ApplyQuickAction(StartupOptions options)
    {
        var files = options.Files.Where(File.Exists).ToArray();
        if (files.Length != options.Files.Count || files.Length == 0)
        {
            Workspace.ErrorMessage = "快速任务包含不存在或不可读取的输入文件。";
            Workspace.StatusMessage = "任务未执行。";
            return;
        }

        var selection = ShellFileClassifier.Classify(files);
        if (selection == ShellSelectionKind.SinglePdf
            && options.Tool == PdfOperationKind.ExtractText)
        {
            SelectedTool = PdfToolCatalog.Get(PdfOperationKind.ExtractText);
            Workspace.OutputDirectory = Path.GetDirectoryName(files[0])!;
            Workspace.AddFiles(files);
            await Workspace.RunCurrentToolAsync();
            return;
        }

        if (options.Tool is null && selection is ShellSelectionKind.SingleDocument
            or ShellSelectionKind.MultipleDocuments or ShellSelectionKind.SingleImage)
        {
            var firstTool = ShellFileClassifier.GetConversionTool(files[0]);
            if (firstTool.HasValue)
            {
                SelectedTool = PdfToolCatalog.Get(firstTool.Value);
            }
            await Workspace.RunBatchConversionsAsync(files);
            return;
        }

        Workspace.ErrorMessage = "当前选中内容不支持此快速任务；请在 AvaPDF 工作区中确认参数后执行。";
        Workspace.StatusMessage = "任务未执行。";
    }

    [RelayCommand]
    private void SelectTool(PdfToolDescriptor tool)
    {
        // 即使点的就是当前工具（不会再触发选中变更通知），也应该把帮助/设置关掉。
        CloseOverlays();
        SelectedTool = tool;
    }

    public void ShowSettings()
    {
        IsHelpVisible = false;
        IsSettingsVisible = true;
    }

    public void ShowHelp()
    {
        IsSettingsVisible = false;
        IsHelpVisible = true;
    }

    private void CloseOverlays()
    {
        IsSettingsVisible = false;
        IsHelpVisible = false;
    }

    partial void OnAvailableUpdateChanged(UpdateInfo? value)
    {
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(UpdateMessage));
    }

    partial void OnCanAutoUpdateChanged(bool value) => OnPropertyChanged(nameof(UpdateMessage));

    partial void OnSelectedNavigationNodeChanged(object? value)
    {
        if (value is NavMenuItem { CommandParameter: PdfToolDescriptor tool })
        {
            CloseOverlays();
            SelectedTool = tool;
        }
    }

    partial void OnSelectedThemeOptionChanged(ThemeOption value) => _themeService.SetTheme(value.Mode);

    partial void OnSelectedProxyOptionChanged(ProxyOption value) => OnPropertyChanged(nameof(IsCustomProxy));
}
