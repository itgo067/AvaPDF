using System.Collections.ObjectModel;
using System.Collections.Specialized;
using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Desktop.IO;
using AvaPDF.Desktop.Services;
using AvaPDF.Domain;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AvaPDF.Desktop.ViewModels;

public partial class ToolWorkspaceViewModel : ObservableObject
{
    private readonly PdfJobService _jobs;
    private readonly IFileDialogService _dialogs;
    private readonly IShellService _shell;
    private readonly IPdfRotationInspector? _rotationInspector;
    private readonly IPdfFormInspector? _formInspector;
    private readonly IPdfBookmarkInspector? _bookmarkInspector;
    private readonly IPdfSignatureInspector? _signatureInspector;
    private readonly IPdfOcrComponentInstaller? _ocrComponent;
    private CancellationTokenSource? _cancellation;

    [ObservableProperty]
    private PdfToolDescriptor _currentTool = PdfToolCatalog.Tools[0];

    [ObservableProperty]
    private string _outputDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "AvaPDF");

    [ObservableProperty]
    private string _pageRanges = "1-3";

    [ObservableProperty]
    private string _pageOrder = "3,1-2";

    [ObservableProperty]
    private int _pagesPerPart = 2;

    [ObservableProperty]
    private int _bookmarkLevel = 1;

    [ObservableProperty]
    private int _rotationAngle = 90;

    [ObservableProperty]
    private RotationModeOption _selectedRotationMode = new(PdfRotationMode.Fixed, "固定角度");

    [ObservableProperty]
    private bool _showRotationAngle;

    [ObservableProperty]
    private bool _showRotationAuto;

    [ObservableProperty]
    private bool _isInspecting;

    [ObservableProperty]
    private bool _hasRotationPages;

    [ObservableProperty]
    private string _rotationInspectionSummary = "检测后逐页确认要旋转的页面。";

    [ObservableProperty]
    private SplitModeOption _selectedSplitMode;

    [ObservableProperty]
    private OptimizationOption _selectedOptimization;

    [ObservableProperty]
    private bool _showPageRanges;

    [ObservableProperty]
    private bool _showOcrComponent;

    [ObservableProperty]
    private string _ocrComponentStatus = string.Empty;

    [ObservableProperty]
    private string _ocrDownloadButtonText = "下载 OCR 组件";

    [ObservableProperty]
    private bool _canDownloadOcrComponent;

    [ObservableProperty]
    private bool _canInstallOcrFromFile;

    [ObservableProperty]
    private bool _isOcrComponentBusy;

    [ObservableProperty]
    private string _ocrDownloadStatus = string.Empty;

    [ObservableProperty]
    private bool _showPageOrder;

    [ObservableProperty]
    private bool _showSplitOptions;

    [ObservableProperty]
    private bool _showSplitPageCount;

    [ObservableProperty]
    private bool _showSplitRanges;

    [ObservableProperty]
    private bool _showSplitBookmarks;

    [ObservableProperty]
    private bool _showRotation;

    [ObservableProperty]
    private bool _showOptimization;

    [ObservableProperty]
    private bool _showCompressionOptions;

    [ObservableProperty]
    private bool _showCropOptions;
    [ObservableProperty]
    private PdfCropModeOption _selectedCropMode = null!;

    [ObservableProperty]
    private PdfCropUnitOption _selectedCropUnit = null!;

    [ObservableProperty]
    private double _cropLeft = 10;

    [ObservableProperty]
    private double _cropBottom = 10;

    [ObservableProperty]
    private double _cropRight = 10;

    [ObservableProperty]
    private double _cropTop = 10;

    [ObservableProperty]
    private bool _showCropInsets = true;

    [ObservableProperty]
    private bool _showRedactOptions;

    [ObservableProperty]
    private string _redactPatterns = string.Empty;

    [ObservableProperty]
    private PdfRedactionModeOption _selectedRedactionMode = null!;

    [ObservableProperty]
    private bool _redactMatchCase;

    [ObservableProperty]
    private bool _showImageExportOptions;

    [ObservableProperty]
    private bool _showFormOptions;

    [ObservableProperty]
    private bool _hasFormFields;

    [ObservableProperty]
    private bool _isLoadingForm;

    [ObservableProperty]
    private string _formSummary = "读取表单后可逐项填写。";

    [ObservableProperty]
    private bool _flattenForm;

    [ObservableProperty]
    private bool _showBookmarkOptions;

    [ObservableProperty]
    private bool _hasBookmarks;

    [ObservableProperty]
    private bool _isLoadingBookmarks;

    [ObservableProperty]
    private string _bookmarkSummary = "读取书签后可修改标题与页码。";

    [ObservableProperty]
    private PdfBookmarkEditMode _bookmarkMode = PdfBookmarkEditMode.Replace;

    [ObservableProperty]
    private bool _bookmarkRowsEditable = true;

    [ObservableProperty]
    private bool _showSignatureOptions;

    [ObservableProperty]
    private bool _hasSignatureRows;

    [ObservableProperty]
    private bool _isLoadingSignatures;

    [ObservableProperty]
    private string _signatureSummary = "读取后查看每个签名的验证结果。";

    [ObservableProperty]
    private bool _showSignOptions;

    [ObservableProperty]
    private string _pfxPath = string.Empty;

    [ObservableProperty]
    private string _pfxPassword = string.Empty;

    [ObservableProperty]
    private string _signReason = string.Empty;

    [ObservableProperty]
    private string _signLocation = string.Empty;

    [ObservableProperty]
    private bool _showVisibleSignatureBox;

    [ObservableProperty]
    private SignatureCornerOption _selectedSignatureCorner = null!;

    [ObservableProperty]
    private int _signaturePage = 1;

    [ObservableProperty]
    private double _signatureWidthMillimeters = 45;

    [ObservableProperty]
    private double _signatureHeightMillimeters = 20;

    [ObservableProperty]
    private string _signatureText = string.Empty;

    [ObservableProperty]
    private string _sealImagePath = string.Empty;

    [ObservableProperty]
    private ImageExportFormatOption _selectedImageExportFormat = new(PdfImageExportFormat.Png, "PNG（无损）");

    [ObservableProperty]
    private int _imageExportDpi = 150;

    [ObservableProperty]
    private CompressionModeOption _selectedCompressionMode = new(PdfCompressionMode.RebuildPages, "图片版重建");

    [ObservableProperty]
    private CompressionPresetOption _selectedCompressionPreset = null!;

    [ObservableProperty]
    private int _compressionDpi = 150;

    [ObservableProperty]
    private int _compressionQuality = 80;

    [ObservableProperty]
    private bool _compressionGrayscale = true;

    [ObservableProperty]
    private bool _showWatermarkOptions;

    [ObservableProperty]
    private bool _showWatermarkText;

    [ObservableProperty]
    private bool _showWatermarkImage;

    [ObservableProperty]
    private bool _showWatermarkLayout;

    [ObservableProperty]
    private bool _showWatermarkRotation;

    [ObservableProperty]
    private bool _showEncryptionOptions;

    [ObservableProperty]
    private bool _showDecryptionOptions;

    [ObservableProperty]
    private bool _showMetadataOptions;

    [ObservableProperty]
    private WatermarkModeOption _selectedWatermarkMode = new(PdfWatermarkKind.Text, "文字水印");

    [ObservableProperty]
    private WatermarkLayoutOption _selectedWatermarkLayout = new(PdfWatermarkLayout.Diagonal, "居中倾斜");

    [ObservableProperty]
    private WatermarkColorOption _selectedWatermarkColor = WatermarkColorOption.Presets[0];

    [ObservableProperty]
    private bool _watermarkBehindContent = true;

    [ObservableProperty]
    private string _watermarkText = "内部资料";

    [ObservableProperty]
    private string _watermarkImagePath = string.Empty;

    [ObservableProperty]
    private double _watermarkOpacity = 0.25;

    [ObservableProperty]
    private double _watermarkRotation = -30;

    [ObservableProperty]
    private double _watermarkFontSize = 54;

    [ObservableProperty]
    private string _userPassword = string.Empty;

    [ObservableProperty]
    private string _ownerPassword = string.Empty;

    [ObservableProperty]
    private string _metadataTitle = string.Empty;

    [ObservableProperty]
    private string _metadataAuthor = string.Empty;

    [ObservableProperty]
    private string _metadataSubject = string.Empty;

    [ObservableProperty]
    private string _metadataKeywords = string.Empty;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private string _statusMessage = "选择文件后即可开始处理。";

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private bool _hasOutputs;

    [ObservableProperty]
    private bool _hasFiles;

    [ObservableProperty]
    private bool _showEmptyFiles = true;

    [ObservableProperty]
    private bool _hasWarnings;

    [ObservableProperty]
    private string _pageRangeWatermark = "例如 1-3,5";

    [ObservableProperty]
    private string _inputHint = "支持 PDF 文件，可调整处理顺序";

    public ToolWorkspaceViewModel(
        PdfJobService jobs,
        IFileDialogService dialogs,
        IShellService shell,
        IPdfRotationInspector? rotationInspector = null,
        IPdfFormInspector? formInspector = null,
        IPdfBookmarkInspector? bookmarkInspector = null,
        IPdfSignatureInspector? signatureInspector = null,
        IPdfOcrComponentInstaller? ocrComponent = null)
    {
        _jobs = jobs;
        _dialogs = dialogs;
        _shell = shell;
        _rotationInspector = rotationInspector;
        _formInspector = formInspector;
        _bookmarkInspector = bookmarkInspector;
        _signatureInspector = signatureInspector;
        _ocrComponent = ocrComponent;
        _selectedSplitMode = SplitModes[0];
        _selectedOptimization = OptimizationLevels[0];
        Files.CollectionChanged += OnFilesChanged;
    }

    public ObservableCollection<LocalFileItem> Files { get; } = [];

    public ObservableCollection<string> OutputFiles { get; } = [];

    public ObservableCollection<RotationPageItem> RotationPages { get; } = [];

    public ObservableCollection<FormFieldItem> FormFields { get; } = [];

    public ObservableCollection<BookmarkRowItem> BookmarkRows { get; } = [];

    public ObservableCollection<SignatureRowItem> SignatureRows { get; } = [];

    public IReadOnlyList<SignatureCornerOption> SignatureCorners { get; } =
    [
        new(PdfSignatureCorner.BottomRight, "右下角"),
        new(PdfSignatureCorner.BottomLeft, "左下角"),
        new(PdfSignatureCorner.TopRight, "右上角"),
        new(PdfSignatureCorner.TopLeft, "左上角")
    ];

    public ObservableCollection<string> ConversionWarnings { get; } = [];

    public IReadOnlyList<SplitModeOption> SplitModes { get; } =
    [
        new(PdfSplitMode.EveryPage, "每一页拆为一个文件"),
        new(PdfSplitMode.PageCount, "每 N 页拆为一个文件"),
        new(PdfSplitMode.CustomRanges, "按自定义范围拆分"),
        new(PdfSplitMode.Bookmarks, "按书签（大纲）拆分")
    ];

    public IReadOnlyList<OptimizationOption> OptimizationLevels { get; } =
    [
        new(PdfOptimizationLevel.Balanced, "均衡（推荐）"),
        new(PdfOptimizationLevel.Maximum, "最大无损压缩"),
        new(PdfOptimizationLevel.Web, "Web 发布"),
        new(PdfOptimizationLevel.Archival, "归档兼容")
    ];

    public IReadOnlyList<int> RotationAngles { get; } = [90, 180, 270];

    public IReadOnlyList<RotationModeOption> RotationModes { get; } =
    [
        new(PdfRotationMode.Fixed, "固定角度"),
        new(PdfRotationMode.Auto, "自动检测方向")
    ];

    public IReadOnlyList<CompressionModeOption> CompressionModes { get; } =
    [
        new(PdfCompressionMode.RebuildPages, "图片版重建"),
        new(PdfCompressionMode.ReplaceImages, "原地替换图片")
    ];

    public IReadOnlyList<CompressionPresetOption> CompressionPresets { get; } =
    [
        new("轻度（200 DPI / q85）", 200, 85),
        new("标准（150 DPI / q80）", 150, 80),
        new("强力（100 DPI / q70）", 100, 70)
    ];

    public IReadOnlyList<ImageExportFormatOption> ImageExportFormats { get; } =
    [
        new(PdfImageExportFormat.Png, "PNG（无损）"),
        new(PdfImageExportFormat.Jpeg, "JPEG（体积小）")
    ];

    public IReadOnlyList<PdfCropModeOption> CropModes { get; } =
    [
        new(PdfCropMode.Insets, "裁剪四边留白"),
        new(PdfCropMode.Reset, "恢复完整页面")
    ];

    public IReadOnlyList<PdfCropUnitOption> CropUnits { get; } =
    [
        new(PdfCropUnit.Millimeters, "毫米"),
        new(PdfCropUnit.Points, "点（1/72 英寸）")
    ];

    public IReadOnlyList<PdfRedactionModeOption> RedactionModes { get; } =
    [
        new(PdfRedactionMode.Literal, "关键词（每行一个）"),
        new(PdfRedactionMode.Regex, "正则表达式（每行一个）")
    ];

    public string CompressionModeHint => SelectedCompressionMode.Value == PdfCompressionMode.RebuildPages
        ? "整份文档重绘为图片：体积降得最多，但文字不可搜索、书签与表单会丢失。"
        : "只重编码文档里的图片：保留文字与书签，但处于裁剪路径或结构化内容中的图片会跳过。";

    public IReadOnlyList<WatermarkModeOption> WatermarkModes { get; } =
    [
        new(PdfWatermarkKind.Text, "文字水印"),
        new(PdfWatermarkKind.Image, "图片水印")
    ];

    public IReadOnlyList<WatermarkLayoutOption> WatermarkLayouts { get; } =
    [
        new(PdfWatermarkLayout.Diagonal, "居中倾斜"),
        new(PdfWatermarkLayout.Center, "居中水平"),
        new(PdfWatermarkLayout.Tile, "整页平铺")
    ];

    public IReadOnlyList<WatermarkColorOption> WatermarkColors { get; } = WatermarkColorOption.Presets;

    public void Configure(PdfToolDescriptor tool)
    {
        if (IsRunning)
        {
            _cancellation?.Cancel();
        }

        CurrentTool = tool;
        Files.Clear();
        OutputFiles.Clear();
        ConversionWarnings.Clear();
        HasOutputs = false;
        HasWarnings = false;
        ErrorMessage = string.Empty;
        ProgressValue = 0;
        StatusMessage = "选择文件后即可开始处理。";
        ShowSplitOptions = tool.Kind == PdfOperationKind.Split;
        ShowRotation = tool.Kind == PdfOperationKind.Rotate;
        ShowOptimization = tool.Kind == PdfOperationKind.Optimize;
        ShowCompressionOptions = tool.Kind == PdfOperationKind.Compress;
        ShowImageExportOptions = tool.Kind == PdfOperationKind.PdfToImage;
        ShowCropOptions = tool.Kind == PdfOperationKind.Crop;
        ShowRedactOptions = tool.Kind == PdfOperationKind.Redact;
        ShowFormOptions = tool.Kind == PdfOperationKind.FillForm;
        ShowBookmarkOptions = tool.Kind == PdfOperationKind.EditBookmarks;
        ShowSignatureOptions = tool.Kind == PdfOperationKind.VerifySignatures;
        ShowSignOptions = tool.Kind == PdfOperationKind.SignPdf;
        ShowWatermarkOptions = tool.Kind == PdfOperationKind.Watermark;
        ShowEncryptionOptions = tool.Kind == PdfOperationKind.Encrypt;
        ShowDecryptionOptions = tool.Kind == PdfOperationKind.Decrypt;
        ShowMetadataOptions = tool.Kind == PdfOperationKind.UpdateMetadata;
        ShowPageOrder = tool.Kind == PdfOperationKind.Reorder;
        ShowOcrComponent = tool.Kind == PdfOperationKind.ExtractText;
        if (ShowOcrComponent)
        {
            RefreshOcrComponentStatus();
            // 安装包自带组件：进工具就静默装好，用户不用先点按钮。
            _ = EnsureBundledOcrInstalledAsync();
        }
        ShowPageRanges = tool.Kind is PdfOperationKind.Extract or PdfOperationKind.Delete
            or PdfOperationKind.Rotate or PdfOperationKind.ExtractText or PdfOperationKind.Watermark
            or PdfOperationKind.PdfToImage or PdfOperationKind.ExtractImages
            or PdfOperationKind.Crop or PdfOperationKind.Redact;
        PageRanges = tool.Kind switch
        {
            PdfOperationKind.Extract => "1-3",
            PdfOperationKind.Delete => "2",
            PdfOperationKind.Reorder => "3,1-2",
            _ => string.Empty
        };
        PageRangeWatermark = tool.Kind is PdfOperationKind.Rotate or PdfOperationKind.ExtractText
            or PdfOperationKind.Watermark or PdfOperationKind.PdfToImage or PdfOperationKind.ExtractImages
            or PdfOperationKind.Crop or PdfOperationKind.Redact
            ? "留空处理全部页面，或输入 1-3,5"
            : "例如 1-3,5";
        InputHint = tool.InputKind switch
        {
            PdfInputKind.Images => "支持 JPG、PNG、BMP、WEBP、SVG 等，按列表顺序生成页面",
            PdfInputKind.Word => "支持 DOC、DOCX、DOCM、DOTX、DOTM 文档",
            PdfInputKind.Excel => "支持 XLS、XLSX、XLSM、XLTX、XLTM 工作簿",
            PdfInputKind.PowerPoint => "支持 PPT、PPTX、PPTM 演示文稿",
            PdfInputKind.Markdown => "支持 MD、MARKDOWN，可读取同目录下的相对图片",
            PdfInputKind.Html => "支持静态 HTML、HTM，可读取同目录下的相对资源",
            PdfInputKind.Rtf => "支持 RTF 富文本文档",
            PdfInputKind.Text => "支持 TXT 纯文本，自动配置多语言字体回退",
            _ => tool.Kind == PdfOperationKind.Merge ? "至少选择两个 PDF，按列表顺序合并" : "选择一个 PDF 文件"
        };
        SelectedSplitMode = SplitModes[0];
        SelectedRotationMode = RotationModes[0];
        SelectedCompressionMode = CompressionModes[0];
        SelectedCompressionPreset = CompressionPresets[1];
        SelectedImageExportFormat = ImageExportFormats[0];
        SelectedCropMode = CropModes[0];
        SelectedCropUnit = CropUnits[0];
        SelectedRedactionMode = RedactionModes[0];
        RedactPatterns = string.Empty;
        RedactMatchCase = false;
        UpdateCropVisibility();
        ClearFormFields();
        ClearBookmarkRows();
        ClearSignatures();
        SelectedSignatureCorner = SignatureCorners[0];
        PfxPath = string.Empty;
        PfxPassword = string.Empty;
        SignReason = string.Empty;
        SignLocation = string.Empty;
        ShowVisibleSignatureBox = false;
        SignaturePage = 1;
        SignatureText = string.Empty;
        SealImagePath = string.Empty;
        SelectedWatermarkMode = WatermarkModes[0];
        SelectedWatermarkLayout = WatermarkLayouts[0];
        SelectedWatermarkColor = WatermarkColors[0];
        WatermarkBehindContent = true;
        WatermarkText = "内部资料";
        WatermarkImagePath = string.Empty;
        UserPassword = string.Empty;
        OwnerPassword = string.Empty;
        MetadataTitle = string.Empty;
        MetadataAuthor = string.Empty;
        MetadataSubject = string.Empty;
        MetadataKeywords = string.Empty;
        UpdateWatermarkVisibility();
        UpdateRotationVisibility();
        UpdateSplitVisibility();
        DetectRotationCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private async Task AddFilesAsync()
    {
        if (IsRunning)
        {
            return;
        }

        var paths = await _dialogs.PickFilesAsync(CurrentTool.InputKind);
        AddFiles(paths);
    }

    public void AddFiles(IEnumerable<string> paths)
    {
        if (IsRunning)
        {
            return;
        }

        var maximum = CurrentTool.MaximumInputs;
        foreach (var path in paths)
        {
            if (maximum.HasValue && Files.Count >= maximum.Value)
            {
                Files.RemoveAt(0);
            }

            Files.Add(new LocalFileItem(path));
        }
    }

    [RelayCommand]
    private void RemoveFile(LocalFileItem? file)
    {
        if (file is not null && !IsRunning)
        {
            Files.Remove(file);
        }
    }

    [RelayCommand]
    private void ClearFiles()
    {
        if (!IsRunning)
        {
            Files.Clear();
        }
    }

    [RelayCommand]
    private void MoveUp(LocalFileItem? file) => Move(file, -1);

    [RelayCommand]
    private void MoveDown(LocalFileItem? file) => Move(file, 1);

    [RelayCommand]
    private async Task BrowseWatermarkImageAsync()
    {
        var paths = await _dialogs.PickFilesAsync(PdfInputKind.Images);
        if (paths.Count > 0)
        {
            WatermarkImagePath = paths[0];
        }
    }

    [RelayCommand]
    private async Task BrowseOutputFolderAsync()
    {
        var folder = await _dialogs.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder))
        {
            OutputDirectory = folder;
        }
    }

    [RelayCommand]
    private void OpenOutputFolder()
    {
        try
        {
            _shell.OpenFolder(OutputDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ErrorMessage = $"无法打开输出目录：{exception.Message}";
        }
    }

    [RelayCommand]
    private void OpenOutputFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            _shell.OpenFile(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ErrorMessage = $"无法打开结果文件：{exception.Message}";
        }
    }

    public Task RunCurrentToolAsync() => RunAsync();

    public async Task RunBatchConversionsAsync(IReadOnlyList<string> files)
    {
        if (IsRunning)
        {
            return;
        }

        var plans = files.Select(path => (Path: path, Tool: ShellFileClassifier.GetConversionTool(path))).ToArray();
        if (plans.Length == 0 || plans.Any(plan => !plan.Tool.HasValue))
        {
            ErrorMessage = "批量转换包含不支持的文件格式。";
            StatusMessage = "任务未执行。";
            return;
        }

        Configure(PdfToolCatalog.Get(plans[0].Tool!.Value));
        OutputDirectory = Path.GetDirectoryName(plans[0].Path) ?? OutputDirectory;
        foreach (var plan in plans)
        {
            Files.Add(new LocalFileItem(plan.Path));
        }

        IsRunning = true;
        ErrorMessage = string.Empty;
        OutputFiles.Clear();
        ConversionWarnings.Clear();
        HasOutputs = false;
        HasWarnings = false;
        ProgressValue = 0;
        var errors = new List<string>();
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;

        try
        {
            for (var index = 0; index < plans.Length; index++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var plan = plans[index];
                StatusMessage = $"正在转换 {Path.GetFileName(plan.Path)}（{index + 1}/{plans.Length}）…";
                ProgressValue = index * 100.0 / plans.Length;
                var source = new LocalPdfSource(plan.Path);
                var target = new LocalPdfOutputTarget(Path.GetDirectoryName(plan.Path) ?? OutputDirectory);
                try
                {
                    PdfOperationRequest request = plan.Tool.GetValueOrDefault() == PdfOperationKind.ImagesToPdf
                        ? new ImagesToPdfRequest([source], target)
                        : new DocumentToPdfRequest(plan.Tool.GetValueOrDefault(), source, Path.GetDirectoryName(plan.Path), target);
                    var result = await Task.Run(
                        () => _jobs.ExecuteAsync(request, null, cancellation.Token),
                        cancellation.Token);
                    foreach (var output in target.CreatedPaths)
                    {
                        OutputFiles.Add(output);
                    }
                    foreach (var warning in result.ConversionWarnings.Take(100))
                    {
                        ConversionWarnings.Add($"{Path.GetFileName(plan.Path)}：{warning}");
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    errors.Add($"{Path.GetFileName(plan.Path)}：{exception.Message}");
                }
            }

            ProgressValue = 100;
            StatusMessage = errors.Count == 0
                ? $"已完成 {OutputFiles.Count} 个文件的转换。"
                : $"转换完成：成功 {OutputFiles.Count} 个，失败 {errors.Count} 个。";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "任务已取消，未处理的源文件保持不变。";
            ProgressValue = 0;
        }
        finally
        {
            HasOutputs = OutputFiles.Count > 0;
            HasWarnings = ConversionWarnings.Count > 0;
            ErrorMessage = string.Join(Environment.NewLine, errors);
            cancellation.Dispose();
            _cancellation = null;
            IsRunning = false;
        }
    }

    // Progress<T> delivers callbacks asynchronously; a callback can arrive after the operation
    // finished and overwrite the final status. Every sink carries an epoch, and invalidation +
    // writes are serialized by the same lock.
    private readonly object _progressGate = new();
    private long _progressEpoch;

    private IProgress<PdfOperationProgress> CreateProgressSink()
    {
        long epoch;
        lock (_progressGate)
        {
            epoch = ++_progressEpoch;
        }

        return new Progress<PdfOperationProgress>(update =>
        {
            lock (_progressGate)
            {
                if (epoch != _progressEpoch)
                {
                    return;
                }

                if (update.Percent.HasValue)
                {
                    ProgressValue = update.Percent.Value;
                }

                StatusMessage = update.Message;
            }
        });
    }

    private void InvalidateProgress()
    {
        lock (_progressGate)
        {
            _progressEpoch++;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        IsRunning = true;
        ErrorMessage = string.Empty;
        OutputFiles.Clear();
        ConversionWarnings.Clear();
        HasOutputs = false;
        HasWarnings = false;
        ProgressValue = 0;
        StatusMessage = "正在准备任务…";
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        var target = new LocalPdfOutputTarget(OutputDirectory.Trim());

        try
        {
            if (IsAutoRotation && !HasRotationPages)
            {
                StatusMessage = "正在分析页面方向…";
                try
                {
                    ApplyRotationInspection(await InspectRotationAsync(cancellation.Token));
                }
                finally
                {
                    // 检测阶段的进度回调是异步投递的，失效后再写结果文案。
                    InvalidateProgress();
                }
            }

            if (IsAutoRotation && RotationPages.All(page => page.SelectedAction.Degrees == 0))
            {
                StatusMessage = "所有页面都保持原样，没有需要旋转的页面，未生成文件。";
                ProgressValue = 0;
                return;
            }

            // 安装包里的组件只差一步“解包”，先装完再跑，避免第一次提取直接报“未安装”。
            if (CurrentTool.Kind == PdfOperationKind.ExtractText)
            {
                await EnsureBundledOcrInstalledAsync();
            }

            var request = BuildRequest(target);
            var progress = CreateProgressSink();
            var result = await Task.Run(
                () => _jobs.ExecuteAsync(request, progress, cancellation.Token),
                cancellation.Token);
            InvalidateProgress();
            foreach (var path in target.CreatedPaths)
            {
                OutputFiles.Add(path);
            }

            foreach (var warning in result.ConversionWarnings.Take(100))
            {
                ConversionWarnings.Add(warning);
            }

            if (result.ConversionWarnings.Count > 100)
            {
                ConversionWarnings.Add($"其余 {result.ConversionWarnings.Count - 100} 条警告已省略。");
            }

            HasWarnings = ConversionWarnings.Count > 0;
            HasOutputs = OutputFiles.Count > 0;
            ProgressValue = 100;
            StatusMessage = result.Message;
            if (IsAutoRotation)
            {
                var skipped = RotationPages.Count(page => page.IsSuspect && page.SelectedAction.Degrees == 0);
                if (skipped > 0)
                {
                    StatusMessage += $" 另有 {skipped} 页疑似侧躺未处理。";
                }
            }
        }
        catch (OperationCanceledException)
        {
            InvalidateProgress();
            StatusMessage = "任务已取消，未处理的源文件保持不变。";
            ProgressValue = 0;
        }
        catch (Exception exception)
        {
            InvalidateProgress();
            ErrorMessage = $"处理失败：{exception.Message}";
            StatusMessage = "请检查文件和参数后重试。";
            ProgressValue = 0;
        }
        finally
        {
            cancellation.Dispose();
            _cancellation = null;
            IsRunning = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (_cancellation is not null)
        {
            StatusMessage = "正在取消任务…";
            _cancellation.Cancel();
        }
    }

    /// <summary>
    /// 下载/安装可选的 OCR 组件。安装包自带组件时，入口按钮只是把它「安装」到用户目录，
    /// 所以文案与行为分开处理；只有需要读扫描件的人才会看到这块。
    /// </summary>
    [RelayCommand]
    private async Task DownloadOcrComponentAsync()
    {
        if (IsRunning)
        {
            return;
        }

        await InstallOcrAsync(
            (progress, token) => _ocrComponent!.InstallAsync(progress, token),
            "下载",
            silent: false).ConfigureAwait(true);
    }

    /// <summary>
    /// 从本地压缩包安装：GitHub 连不上、或者用的是从别处拷来的安装包时，走这条路。
    /// </summary>
    [RelayCommand]
    private async Task InstallOcrFromFileAsync()
    {
        if (_ocrComponent is null || IsOcrComponentBusy || IsRunning)
        {
            return;
        }

        var archive = await _dialogs.PickFileAsync(
            "选择 OCR 组件压缩包",
            "OCR 组件（*.zip）",
            ["*.zip"]);
        if (string.IsNullOrWhiteSpace(archive))
        {
            return;
        }

        await InstallOcrAsync(
            (progress, token) => _ocrComponent.InstallFromFileAsync(archive, progress, token),
            "安装",
            silent: false).ConfigureAwait(true);
    }

    private async Task InstallOcrAsync(
        Func<IProgress<PdfOcrComponentProgress>, CancellationToken, Task> install,
        string verb,
        bool silent)
    {
        if (_ocrComponent is null || IsOcrComponentBusy)
        {
            return;
        }

        IsOcrComponentBusy = true;
        if (!silent)
        {
            ErrorMessage = string.Empty;
        }

        OcrDownloadStatus = verb == "下载" ? "正在准备下载…" : "正在安装 OCR 组件…";
        RefreshOcrComponentStatus();
        try
        {
            var progress = new Progress<PdfOcrComponentProgress>(update => OcrDownloadStatus = update.Message);
            await Task.Run(() => install(progress, CancellationToken.None));
            OcrDownloadStatus = string.Empty;
            StatusMessage = "OCR 组件已就绪，重新运行即可识别扫描页。";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            OcrDownloadStatus = $"{verb}失败：{exception.Message}";
            if (!silent)
            {
                ErrorMessage = OcrDownloadStatus;
            }
        }
        finally
        {
            IsOcrComponentBusy = false;
            RefreshOcrComponentStatus();
        }
    }

    /// <summary>
    /// 安装包把组件放在安装目录里：工具一打开就默默装好，用户不需要先点按钮。
    /// 安装失败只记在面板上，不打断其他操作。
    /// </summary>
    private Task EnsureBundledOcrInstalledAsync()
    {
        if (_ocrComponent is null)
        {
            return Task.CompletedTask;
        }

        var status = _ocrComponent.GetStatus();
        if (status.State != PdfOcrComponentState.Missing || !status.IsBundled)
        {
            return Task.CompletedTask;
        }

        return InstallOcrAsync(
            (progress, token) => _ocrComponent.InstallAsync(progress, token),
            "安装",
            silent: true);
    }

    private void RefreshOcrComponentStatus()
    {
        if (_ocrComponent is null)
        {
            OcrComponentStatus = "当前版本没有提供 OCR 组件。";
            CanDownloadOcrComponent = false;
            CanInstallOcrFromFile = false;
            return;
        }

        var status = _ocrComponent.GetStatus();
        OcrComponentStatus = status.Description;
        CanDownloadOcrComponent = status.State == PdfOcrComponentState.Missing && !IsOcrComponentBusy;
        CanInstallOcrFromFile = status.State == PdfOcrComponentState.Missing && !IsOcrComponentBusy;
        if (status.DownloadBytes > 0)
        {
            var megabytes = Math.Max(1, status.DownloadBytes / (1024 * 1024));
            OcrDownloadButtonText = status.IsBundled
                ? "安装 OCR 组件（安装包自带）"
                : $"下载 OCR 组件（约 {megabytes} MB）";
        }
    }

    private PdfOperationRequest BuildRequest(IPdfOutputTarget target)
    {
        var sources = Files.Select(file => new LocalPdfSource(file.Path)).Cast<IPdfSource>().ToArray();
        return CurrentTool.Kind switch
        {
            PdfOperationKind.Merge => new MergePdfRequest(sources, target),
            PdfOperationKind.Split => new SplitPdfRequest(sources[0], SelectedSplitMode.Value, PagesPerPart, PageRanges, target, BookmarkLevel),
            PdfOperationKind.Extract => new ExtractPdfRequest(sources[0], PageRanges, target),
            PdfOperationKind.Delete => new DeletePdfRequest(sources[0], PageRanges, target),
            PdfOperationKind.Rotate => BuildRotateRequest(sources[0], target),
            PdfOperationKind.Reorder => new ReorderPdfRequest(sources[0], PageOrder, target),
            PdfOperationKind.Optimize => new OptimizePdfRequest(sources[0], SelectedOptimization.Value, target),
            PdfOperationKind.Compress => new CompressPdfRequest(
                sources[0],
                SelectedCompressionMode.Value,
                CompressionDpi,
                CompressionQuality,
                CompressionGrayscale,
                target),
            PdfOperationKind.ImagesToPdf => new ImagesToPdfRequest(sources, target),
            PdfOperationKind.ExtractText => new ExtractTextPdfRequest(sources[0], PageRanges, target),
            PdfOperationKind.PdfToImage => new PdfToImageRequest(sources[0], PageRanges, ImageExportDpi, SelectedImageExportFormat.Value, target),
            PdfOperationKind.ExtractImages => new ExtractImagesRequest(sources[0], PageRanges, target),
            PdfOperationKind.Crop => new CropPdfRequest(
                sources[0],
                PageRanges,
                SelectedCropMode.Value,
                CropLeft,
                CropBottom,
                CropRight,
                CropTop,
                SelectedCropUnit.Value,
                target),
            PdfOperationKind.Redact => new RedactPdfRequest(
                sources[0],
                PageRanges,
                RedactPatterns,
                SelectedRedactionMode.Value,
                RedactMatchCase,
                target),
            PdfOperationKind.FillForm => BuildFillFormRequest(sources[0], target),
            PdfOperationKind.EditBookmarks => new EditBookmarksPdfRequest(
                sources[0],
                BookmarkMode,
                BookmarkRows.Select(row => row.ToEntry()).ToArray(),
                target),
            PdfOperationKind.VerifySignatures => new VerifySignaturesPdfRequest(sources[0], target),
            PdfOperationKind.SignPdf => new SignPdfRequest(
                sources[0],
                PfxPath,
                PfxPassword,
                SignReason,
                SignLocation,
                ShowVisibleSignatureBox,
                SelectedSignatureCorner.Value,
                SignaturePage,
                SignatureWidthMillimeters,
                SignatureHeightMillimeters,
                SignatureText,
                string.IsNullOrWhiteSpace(SealImagePath) ? null : SealImagePath,
                target),
            PdfOperationKind.WordToPdf or PdfOperationKind.ExcelToPdf or PdfOperationKind.PowerPointToPdf
                or PdfOperationKind.MarkdownToPdf or PdfOperationKind.HtmlToPdf or PdfOperationKind.RtfToPdf
                or PdfOperationKind.TxtToPdf => new DocumentToPdfRequest(
                    CurrentTool.Kind,
                    sources[0],
                    Path.GetDirectoryName(Files[0].Path),
                    target),
            PdfOperationKind.Watermark => new WatermarkPdfRequest(
                sources[0],
                SelectedWatermarkMode.Value,
                WatermarkText,
                string.IsNullOrWhiteSpace(WatermarkImagePath) ? null : new LocalPdfSource(WatermarkImagePath),
                PageRanges,
                WatermarkOpacity,
                WatermarkRotation,
                WatermarkFontSize,
                SelectedWatermarkMode.Value == PdfWatermarkKind.Image ? 180 : null,
                SelectedWatermarkMode.Value == PdfWatermarkKind.Image ? 80 : null,
                SelectedWatermarkLayout.Value,
                SelectedWatermarkColor.Value,
                WatermarkBehindContent,
                target),
            PdfOperationKind.Encrypt => new EncryptPdfRequest(sources[0], UserPassword, OwnerPassword, target),
            PdfOperationKind.Decrypt => new DecryptPdfRequest(sources[0], OwnerPassword, target),
            PdfOperationKind.UpdateMetadata => new UpdateMetadataPdfRequest(
                sources[0],
                NullIfWhiteSpace(MetadataTitle),
                NullIfWhiteSpace(MetadataAuthor),
                NullIfWhiteSpace(MetadataSubject),
                NullIfWhiteSpace(MetadataKeywords),
                target),
            _ => throw new NotSupportedException($"不支持的工具：{CurrentTool.Kind}")
        };
    }

    private PdfOperationRequest BuildFillFormRequest(IPdfSource source, IPdfOutputTarget target)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in FormFields)
        {
            if (string.IsNullOrWhiteSpace(field.Name))
            {
                continue;
            }

            values[field.Name] = field.Value;
        }

        return new FillFormPdfRequest(source, values, FlattenForm, target);
    }

    private PdfOperationRequest BuildRotateRequest(IPdfSource source, IPdfOutputTarget target)
    {
        if (SelectedRotationMode.Value != PdfRotationMode.Auto)
        {
            return new RotatePdfRequest(source, PageRanges, RotationAngle, PdfRotationMode.Fixed, target);
        }

        var rotations = RotationPages
            .Where(page => page.SelectedAction.Degrees != 0)
            .Select(page => new PdfPageRotation(page.PageNumber, page.SelectedAction.Degrees))
            .ToArray();
        return new RotatePdfRequest(source, PageRanges, RotationAngle, PdfRotationMode.Selected, target, rotations);
    }

    private bool IsAutoRotation =>
        CurrentTool.Kind == PdfOperationKind.Rotate && SelectedRotationMode.Value == PdfRotationMode.Auto;

    private bool CanRun() => !IsRunning
        && !string.IsNullOrWhiteSpace(OutputDirectory)
        && Files.Count >= CurrentTool.MinimumInputs
        && (!CurrentTool.MaximumInputs.HasValue || Files.Count <= CurrentTool.MaximumInputs.Value)
        && HasValidToolOptions();

    private bool HasValidToolOptions() => CurrentTool.Kind switch
    {
        PdfOperationKind.Watermark => SelectedWatermarkMode.Value == PdfWatermarkKind.Text
            ? !string.IsNullOrWhiteSpace(WatermarkText)
            : !string.IsNullOrWhiteSpace(WatermarkImagePath),
        PdfOperationKind.Encrypt => !string.IsNullOrWhiteSpace(UserPassword),
        PdfOperationKind.Decrypt => !string.IsNullOrWhiteSpace(OwnerPassword),
        PdfOperationKind.Crop => SelectedCropMode.Value == PdfCropMode.Reset
            || CropLeft + CropBottom + CropRight + CropTop > 0,
        PdfOperationKind.Redact => !string.IsNullOrWhiteSpace(RedactPatterns),
        PdfOperationKind.FillForm => FormFields.Count > 0
            && FormFields.Any(field => !string.Equals(field.Value, field.CurrentValue, StringComparison.Ordinal)),
        PdfOperationKind.EditBookmarks => BookmarkMode != PdfBookmarkEditMode.Replace || BookmarkRows.Count > 0,
        PdfOperationKind.SignPdf => !string.IsNullOrWhiteSpace(PfxPath),
        _ => true
    };

    private static string? NullIfWhiteSpace(string value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void Move(LocalFileItem? file, int offset)
    {
        if (file is null || IsRunning)
        {
            return;
        }

        var oldIndex = Files.IndexOf(file);
        var newIndex = oldIndex + offset;
        if (oldIndex >= 0 && newIndex >= 0 && newIndex < Files.Count)
        {
            Files.Move(oldIndex, newIndex);
        }
    }

    private void OnFilesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        HasFiles = Files.Count > 0;
        ShowEmptyFiles = Files.Count == 0;
        ClearRotationInspection();
        ClearFormFields();
        ClearBookmarkRows();
        ClearSignatures();
        RunCommand.NotifyCanExecuteChanged();
        DetectRotationCommand.NotifyCanExecuteChanged();
        LoadFormCommand.NotifyCanExecuteChanged();
        LoadBookmarksCommand.NotifyCanExecuteChanged();
        LoadSignaturesCommand.NotifyCanExecuteChanged();
    }

    partial void OnPageRangesChanged(string value) => ClearRotationInspection();

    partial void OnIsInspectingChanged(bool value) => DetectRotationCommand.NotifyCanExecuteChanged();

    partial void OnIsRunningChanged(bool value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnOutputDirectoryChanged(string value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnSelectedSplitModeChanged(SplitModeOption value) => UpdateSplitVisibility();

    partial void OnSelectedWatermarkModeChanged(WatermarkModeOption value)
    {
        UpdateWatermarkVisibility();
        RunCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedWatermarkLayoutChanged(WatermarkLayoutOption value) => UpdateWatermarkVisibility();

    partial void OnWatermarkTextChanged(string value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnWatermarkImagePathChanged(string value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnUserPasswordChanged(string value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnOwnerPasswordChanged(string value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnSelectedCompressionModeChanged(CompressionModeOption value) =>
        OnPropertyChanged(nameof(CompressionModeHint));

    partial void OnSelectedCropModeChanged(PdfCropModeOption value) => UpdateCropVisibility();

    partial void OnPfxPathChanged(string value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnRedactPatternsChanged(string value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnIsLoadingSignaturesChanged(bool value) => LoadSignaturesCommand.NotifyCanExecuteChanged();

    partial void OnCropLeftChanged(double value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnCropBottomChanged(double value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnCropRightChanged(double value) => RunCommand.NotifyCanExecuteChanged();

    partial void OnCropTopChanged(double value) => RunCommand.NotifyCanExecuteChanged();

    private void UpdateCropVisibility() =>
        ShowCropInsets = ShowCropOptions && SelectedCropMode is not null && SelectedCropMode.Value == PdfCropMode.Insets;

    partial void OnSelectedCompressionPresetChanged(CompressionPresetOption value)
    {
        if (value is null)
        {
            return;
        }

        CompressionDpi = value.Dpi;
        CompressionQuality = value.Quality;
    }

    partial void OnSelectedRotationModeChanged(RotationModeOption value)
    {
        UpdateRotationVisibility();
        DetectRotationCommand.NotifyCanExecuteChanged();
    }

    private void UpdateRotationVisibility()
    {
        var isRotate = ShowRotation;
        ShowRotationAngle = isRotate && SelectedRotationMode.Value == PdfRotationMode.Fixed;
        ShowRotationAuto = isRotate && SelectedRotationMode.Value == PdfRotationMode.Auto;
    }

    /// <summary>Runs the orientation report for the rotation preview list.</summary>
    [RelayCommand(CanExecute = nameof(CanInspectRotation))]
    private async Task DetectRotationAsync()
    {
        if (Files.Count == 0)
        {
            return;
        }

        IsInspecting = true;
        ErrorMessage = string.Empty;
        StatusMessage = "正在分析页面方向…";
        try
        {
            var inspection = await InspectRotationAsync(CancellationToken.None);
            InvalidateProgress();
            ApplyRotationInspection(inspection);
            StatusMessage = SummarizeRotationInspection();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            InvalidateProgress();
            ErrorMessage = $"检测失败：{exception.Message}";
            StatusMessage = "请检查文件和页码范围后重试。";
        }
        finally
        {
            IsInspecting = false;
        }
    }

    [RelayCommand]
    private void UseSuggestedRotations()
    {
        foreach (var page in RotationPages)
        {
            page.UseSuggestion();
        }
    }

    [RelayCommand]
    private void ClearRotationSelection()
    {
        foreach (var page in RotationPages)
        {
            page.KeepUnchanged();
        }
    }

    private bool CanInspectRotation() =>
        !IsRunning && !IsInspecting && ShowRotation && Files.Count > 0 && _rotationInspector is not null;

    /// <summary>Reads the fillable fields of the selected document into the editor list.</summary>
    [RelayCommand(CanExecute = nameof(CanLoadForm))]
    private async Task LoadFormAsync()
    {
        if (Files.Count == 0 || _formInspector is null)
        {
            return;
        }

        IsLoadingForm = true;
        ErrorMessage = string.Empty;
        try
        {
            var source = new LocalPdfSource(Files[0].Path);
            var schema = await Task.Run(() => _formInspector.InspectAsync(source, CancellationToken.None));
            ClearFormFields();
            foreach (var field in schema.Fields)
            {
                var item = new FormFieldItem(field);
                item.PropertyChanged += OnFormFieldChanged;
                FormFields.Add(item);
            }

            HasFormFields = FormFields.Count > 0;
            FormSummary = HasFormFields
                ? $"共 {FormFields.Count} 个字段，修改后点击开始处理。"
                : "这份 PDF 没有可填写的表单字段。";
            RunCommand.NotifyCanExecuteChanged();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ErrorMessage = $"读取表单失败：{exception.Message}";
        }
        finally
        {
            IsLoadingForm = false;
        }
    }

    private bool CanLoadForm() =>
        !IsRunning && !IsLoadingForm && ShowFormOptions && Files.Count > 0 && _formInspector is not null;

    private void OnFormFieldChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
        RunCommand.NotifyCanExecuteChanged();

    private void ClearFormFields()
    {
        foreach (var item in FormFields)
        {
            item.PropertyChanged -= OnFormFieldChanged;
        }

        FormFields.Clear();
        HasFormFields = false;
        FormSummary = "读取表单后可逐项填写。";
    }

    /// <summary>Reads the current outline into the editor list.</summary>
    [RelayCommand(CanExecute = nameof(CanLoadBookmarks))]
    private async Task LoadBookmarksAsync()
    {
        if (Files.Count == 0 || _bookmarkInspector is null)
        {
            return;
        }

        IsLoadingBookmarks = true;
        ErrorMessage = string.Empty;
        try
        {
            var source = new LocalPdfSource(Files[0].Path);
            var outline = await Task.Run(() => _bookmarkInspector.InspectAsync(source, CancellationToken.None));
            ClearBookmarkRows();
            foreach (var entry in outline.Entries)
            {
                BookmarkRows.Add(new BookmarkRowItem(entry.Title, entry.Level, entry.PageNumber));
            }

            BookmarkMode = PdfBookmarkEditMode.Replace;
            BookmarkRowsEditable = true;
            HasBookmarks = BookmarkRows.Count > 0;
            BookmarkSummary = HasBookmarks
                ? $"共 {BookmarkRows.Count} 条书签，可修改标题、级别和页码。"
                : "这份 PDF 没有书签，可添加或从正文标题重建。";
            RunCommand.NotifyCanExecuteChanged();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ErrorMessage = $"读取书签失败：{exception.Message}";
        }
        finally
        {
            IsLoadingBookmarks = false;
        }
    }

    private bool CanLoadBookmarks() =>
        !IsRunning && !IsLoadingBookmarks && ShowBookmarkOptions && Files.Count > 0 && _bookmarkInspector is not null;

    /// <summary>Reads the signature report so the user can see each verdict before writing the report file.</summary>
    [RelayCommand(CanExecute = nameof(CanLoadSignatures))]
    private async Task LoadSignaturesAsync()
    {
        if (Files.Count == 0 || _signatureInspector is null)
        {
            return;
        }

        IsLoadingSignatures = true;
        ErrorMessage = string.Empty;
        try
        {
            var source = new LocalPdfSource(Files[0].Path);
            var report = await Task.Run(() => _signatureInspector.InspectAsync(source, CancellationToken.None));
            ClearSignatures();
            foreach (var signature in report.Signatures)
            {
                SignatureRows.Add(Describe(signature));
            }

            HasSignatureRows = SignatureRows.Count > 0;
            SignatureSummary = HasSignatureRows
                ? $"共 {report.Signatures.Count} 个签名，{report.TrustworthyCount} 个通过。点击开始处理生成报告。"
                : "这份 PDF 没有数字签名。";
            RunCommand.NotifyCanExecuteChanged();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ErrorMessage = $"读取签名失败：{exception.Message}";
        }
        finally
        {
            IsLoadingSignatures = false;
        }
    }

    private bool CanLoadSignatures() =>
        !IsRunning && !IsLoadingSignatures && ShowSignatureOptions && Files.Count > 0 && _signatureInspector is not null;

    private static SignatureRowItem Describe(PdfSignatureSummary signature) => new(
        signature.FieldName,
        signature.SignerName ?? "(未提供签名人)",
        signature.SigningTime is null ? "时间未知" : signature.SigningTime.Value.ToString("yyyy-MM-dd HH:mm"),
        signature.IsTrustworthy ? "通过" : "需要关注",
        $"数学签名 {Label(signature.MathematicalSignature)} · 摘要 {Label(signature.MessageDigest)} · 证书链 {Label(signature.CertificateChain)}" +
        (signature.CoversWholeDocument ? string.Empty : " · 未覆盖全文"),
        signature.IsTrustworthy);

    private static string Label(PdfSignatureValidationState state) => state switch
    {
        PdfSignatureValidationState.Valid => "通过",
        PdfSignatureValidationState.Invalid => "失败",
        PdfSignatureValidationState.Indeterminate => "无法判定",
        PdfSignatureValidationState.Error => "出错",
        _ => "未检查"
    };

    private void ClearSignatures()
    {
        SignatureRows.Clear();
        HasSignatureRows = false;
        SignatureSummary = "读取后查看每个签名的验证结果。";
    }

    [RelayCommand]
    private async Task BrowseCertificateAsync()
    {
        var path = await _dialogs.PickFileAsync("选择签名证书", "证书文件", ["*.pfx", "*.p12"]);
        if (!string.IsNullOrWhiteSpace(path))
        {
            PfxPath = path;
            RunCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private async Task BrowseSealImageAsync()
    {
        var path = await _dialogs.PickFileAsync("选择印章图片", "图片", ["*.png", "*.jpg", "*.jpeg", "*.bmp"]);
        if (!string.IsNullOrWhiteSpace(path))
        {
            SealImagePath = path;
        }
    }

    [RelayCommand]
    private void AddBookmarkRow()
    {
        var level = BookmarkRows.Count == 0 ? 1 : Math.Min(9, BookmarkRows[^1].Level + 1);
        BookmarkRows.Add(BookmarkRowItem.New(level, 1));
        BookmarkMode = PdfBookmarkEditMode.Replace;
        BookmarkRowsEditable = true;
        HasBookmarks = true;
        RunCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void RemoveBookmarkRow(BookmarkRowItem? row)
    {
        if (row is not null)
        {
            BookmarkRows.Remove(row);
            HasBookmarks = BookmarkRows.Count > 0;
            RunCommand.NotifyCanExecuteChanged();
        }
    }

    [RelayCommand]
    private void DeleteAllBookmarks()
    {
        ClearBookmarkRows();
        BookmarkMode = PdfBookmarkEditMode.RemoveAll;
        BookmarkRowsEditable = false;
        BookmarkSummary = "将删除全部书签。点击开始处理生效。";
        RunCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void RebuildBookmarksFromHeadings()
    {
        ClearBookmarkRows();
        BookmarkMode = PdfBookmarkEditMode.RebuildFromHeadings;
        BookmarkRowsEditable = false;
        BookmarkSummary = "将按正文标题重建书签。点击开始处理生效。";
        RunCommand.NotifyCanExecuteChanged();
    }

    private void ClearBookmarkRows()
    {
        BookmarkRows.Clear();
        HasBookmarks = false;
        BookmarkMode = PdfBookmarkEditMode.Replace;
        BookmarkRowsEditable = true;
        BookmarkSummary = "读取书签后可修改标题与页码。";
    }

    private Task<PdfRotationInspection> InspectRotationAsync(CancellationToken cancellationToken)
    {
        var inspector = _rotationInspector
            ?? throw new InvalidOperationException("当前宿主没有提供页面方向检测服务。");
        var source = new LocalPdfSource(Files[0].Path);
        var progress = CreateProgressSink();
        return Task.Run(() => inspector.InspectAsync(source, PageRanges, progress, cancellationToken), cancellationToken);
    }

    private void ApplyRotationInspection(PdfRotationInspection inspection)
    {
        RotationPages.Clear();
        foreach (var page in inspection.Pages)
        {
            RotationPages.Add(new RotationPageItem(page));
        }

        HasRotationPages = RotationPages.Count > 0;
    }

    private void ClearRotationInspection()
    {
        if (RotationPages.Count > 0)
        {
            RotationPages.Clear();
        }

        HasRotationPages = false;
        RotationInspectionSummary = "检测后逐页确认要旋转的页面。";
    }

    private string SummarizeRotationInspection()
    {
        if (RotationPages.Count == 0)
        {
            return "没有可检测的页面。";
        }

        var parts = new List<string>();
        AddCount(parts, RotationPages.Count(page => page.Verdict == PdfPageOrientationVerdict.Rotate), "页需要旋转");
        AddCount(parts, RotationPages.Count(page => page.IsSuspect), "页疑似侧躺");
        AddCount(parts, RotationPages.Count(page => page.Verdict == PdfPageOrientationVerdict.Unknown), "页无法判断");
        AddCount(parts, RotationPages.Count(page => page.Verdict == PdfPageOrientationVerdict.Upright), "页方向正常");
        RotationInspectionSummary = $"共 {RotationPages.Count} 页：{string.Join("，", parts)}。勾选需要处理的页面后点击开始处理。";
        return RotationInspectionSummary;
    }

    private static void AddCount(ICollection<string> parts, int count, string label)
    {
        if (count > 0)
        {
            parts.Add($"{count} {label}");
        }
    }

    private void UpdateWatermarkVisibility()
    {
        ShowWatermarkText = ShowWatermarkOptions && SelectedWatermarkMode.Value == PdfWatermarkKind.Text;
        ShowWatermarkImage = ShowWatermarkOptions && SelectedWatermarkMode.Value == PdfWatermarkKind.Image;
        // 图片水印只能居中放置，布局与角度选项仅对文字水印有意义。
        ShowWatermarkLayout = ShowWatermarkText;
        ShowWatermarkRotation = ShowWatermarkOptions
            && (ShowWatermarkImage || SelectedWatermarkLayout.Value != PdfWatermarkLayout.Center);
    }

    private void UpdateSplitVisibility()
    {
        ShowSplitPageCount = ShowSplitOptions && SelectedSplitMode.Value == PdfSplitMode.PageCount;
        ShowSplitRanges = ShowSplitOptions && SelectedSplitMode.Value == PdfSplitMode.CustomRanges;
        ShowSplitBookmarks = ShowSplitOptions && SelectedSplitMode.Value == PdfSplitMode.Bookmarks;
        if (ShowSplitRanges && string.IsNullOrWhiteSpace(PageRanges))
        {
            PageRanges = "1-2,3-4";
        }
    }
}
