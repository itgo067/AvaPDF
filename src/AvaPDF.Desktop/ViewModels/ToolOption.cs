using AvaPDF.Application.Operations;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AvaPDF.Desktop.ViewModels;

public sealed record SplitModeOption(PdfSplitMode Value, string Label);

public sealed record OptimizationOption(PdfOptimizationLevel Value, string Label);

public sealed record WatermarkModeOption(PdfWatermarkKind Value, string Label);

public sealed record WatermarkLayoutOption(PdfWatermarkLayout Value, string Label);

public sealed record RotationModeOption(PdfRotationMode Value, string Label);

public sealed record CompressionModeOption(PdfCompressionMode Value, string Label);

public sealed record CompressionPresetOption(string Label, int Dpi, int Quality);

public sealed record ImageExportFormatOption(PdfImageExportFormat Value, string Label);

public sealed record PdfCropModeOption(PdfCropMode Value, string Label);

public sealed record PdfCropUnitOption(PdfCropUnit Value, string Label);

public sealed record PdfRedactionModeOption(PdfRedactionMode Value, string Label);

/// <param name="Degrees">Clockwise turn to apply; 0 means "keep as is".</param>
public sealed record RotationActionOption(int Degrees, string Label);

public sealed record WatermarkColorOption(PdfWatermarkColor Value, string Label, IBrush Swatch)
{
    /// <summary>Watermark ink presets; kept in sync with the handler's colour mapping.</summary>
    public static IReadOnlyList<WatermarkColorOption> Presets { get; } =
    [
        new(PdfWatermarkColor.Gray, "灰色", Brush(120, 120, 120)),
        new(PdfWatermarkColor.Red, "红色", Brush(200, 32, 32)),
        new(PdfWatermarkColor.Blue, "蓝色", Brush(32, 80, 200)),
        new(PdfWatermarkColor.Green, "绿色", Brush(32, 140, 80)),
        new(PdfWatermarkColor.Black, "黑色", Brush(24, 24, 24))
    ];

    private static IBrush Brush(byte red, byte green, byte blue) =>
        new ImmutableSolidColorBrush(Color.FromRgb(red, green, blue));
}

/// <summary>One row of the rotation preview list: what was detected, and what the user chose to do.</summary>
public partial class RotationPageItem : ObservableObject
{
    private static readonly RotationActionOption KeepAction = new(0, "保持原样");
    private readonly int _suggestedDegrees;

    private static readonly IReadOnlyList<RotationActionOption> ActionChoices =
    [
        KeepAction,
        new(90, "顺时针 90°"),
        new(180, "旋转 180°"),
        new(270, "逆时针 90°")
    ];

    [ObservableProperty]
    private RotationActionOption _selectedAction;

    public RotationPageItem(PdfPageOrientation page)
    {
        PageNumber = page.PageNumber;
        Verdict = page.Verdict;
        Reason = page.Reason;
        EvidenceText = page.Evidence switch
        {
            PdfOrientationEvidence.TextLayer => "文字层",
            PdfOrientationEvidence.Ink => "墨迹",
            _ => "—"
        };
        VerdictText = page.Verdict switch
        {
            PdfPageOrientationVerdict.Upright => page.CurrentRotationDegrees == 0 ? "方向正常" : $"方向正常（当前 {page.CurrentRotationDegrees}°）",
            PdfPageOrientationVerdict.Rotate => $"建议{Describe(page.SuggestedClockwiseDegrees)}",
            PdfPageOrientationVerdict.Suspect => "疑似侧躺（左右待定）",
            _ => "无法判断"
        };
        _suggestedDegrees = page.Verdict == PdfPageOrientationVerdict.Rotate ? page.SuggestedClockwiseDegrees : 0;
        _selectedAction = ActionChoices.FirstOrDefault(choice => choice.Degrees == _suggestedDegrees) ?? KeepAction;
    }

    public int PageNumber { get; }

    public PdfPageOrientationVerdict Verdict { get; }

    public string PageLabel => $"第 {PageNumber} 页";

    public string VerdictText { get; }

    public string EvidenceText { get; }

    public string Reason { get; }

    public bool IsSuspect => Verdict == PdfPageOrientationVerdict.Suspect;

    public IReadOnlyList<RotationActionOption> Actions => ActionChoices;

    public void UseSuggestion() =>
        SelectedAction = ActionChoices.FirstOrDefault(choice => choice.Degrees == _suggestedDegrees) ?? KeepAction;

    public void KeepUnchanged() => SelectedAction = KeepAction;

    private static string Describe(int clockwiseDegrees) => clockwiseDegrees switch
    {
        90 => "顺时针 90°",
        180 => "旋转 180°",
        270 => "逆时针 90°",
        _ => "保持原样"
    };
}

public sealed class LocalFileItem(string path)
{
    public string Path { get; } = path;

    public string Name => System.IO.Path.GetFileName(Path);

    public string Extension => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();

    public string Details
    {
        get
        {
            var length = new FileInfo(Path).Length;
            return length >= 1024 * 1024
                ? $"{length / 1024.0 / 1024.0:F1} MB"
                : $"{Math.Max(1, length / 1024.0):F0} KB";
        }
    }
}
