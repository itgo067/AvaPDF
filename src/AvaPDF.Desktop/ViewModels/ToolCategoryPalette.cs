using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace AvaPDF.Desktop.ViewModels;

/// <summary>
/// One colour per tool category, used by the sidebar icon chips and the help cards.
/// The soft tone is the same hue at low opacity so it reads correctly on light and dark themes.
/// </summary>
public static class ToolCategoryPalette
{
    /// <summary>Background tint of an icon chip; low enough to stay quiet, high enough to be visible.</summary>
    private const double SoftOpacity = 0.22;

    /// <summary>Border of an icon chip, a touch stronger than the fill.</summary>
    private const double OutlineOpacity = 0.42;

    private static readonly Color Fallback = Color.FromRgb(0x6B, 0x72, 0x80);

    private static readonly IReadOnlyDictionary<string, Color> Accents = new Dictionary<string, Color>
    {
        ["页面工具"] = Color.FromRgb(0x3B, 0x82, 0xF6),
        ["优化与转换"] = Color.FromRgb(0x10, 0xB9, 0x81),
        ["导出"] = Color.FromRgb(0xF5, 0x9E, 0x0B),
        ["文档转换"] = Color.FromRgb(0x8B, 0x5C, 0xF6),
        ["安全与信息"] = Color.FromRgb(0xEF, 0x44, 0x44),
        ["表单与书签"] = Color.FromRgb(0x06, 0xB6, 0xD4),
        // 固定段用中性色，避免让人以为它们各自属于某个分类。
        ["收藏"] = Color.FromRgb(0xF5, 0x9E, 0x0B),
        ["最近使用"] = Color.FromRgb(0x64, 0x74, 0x8B)
    };

    private static readonly IReadOnlyDictionary<string, IBrush> AccentBrushes = Accents.ToDictionary(
        pair => pair.Key,
        pair => (IBrush)new ImmutableSolidColorBrush(pair.Value));

    private static readonly IReadOnlyDictionary<string, IBrush> SoftBrushes = Accents.ToDictionary(
        pair => pair.Key,
        pair => (IBrush)new ImmutableSolidColorBrush(pair.Value, SoftOpacity));

    private static readonly IReadOnlyDictionary<string, IBrush> OutlineBrushes = Accents.ToDictionary(
        pair => pair.Key,
        pair => (IBrush)new ImmutableSolidColorBrush(pair.Value, OutlineOpacity));

    public static IBrush Accent(string? category) =>
        category is not null && AccentBrushes.TryGetValue(category, out var brush)
            ? brush
            : new ImmutableSolidColorBrush(Fallback);

    public static IBrush Soft(string? category) =>
        category is not null && SoftBrushes.TryGetValue(category, out var brush)
            ? brush
            : new ImmutableSolidColorBrush(Fallback, SoftOpacity);

    public static IBrush Outline(string? category) =>
        category is not null && OutlineBrushes.TryGetValue(category, out var brush)
            ? brush
            : new ImmutableSolidColorBrush(Fallback, OutlineOpacity);
}
