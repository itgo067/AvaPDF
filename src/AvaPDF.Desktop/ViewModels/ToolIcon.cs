using AvaPDF.Domain;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AvaPDF.Desktop.ViewModels;

/// <summary>
/// Builds the coloured square shown in front of a sidebar entry: the category hue carries the
/// grouping, the single character keeps the entry scannable without shipping an icon font.
/// </summary>
internal static class ToolIcon
{
    public static Control Create(PdfToolDescriptor tool, string category)
    {
        var chip = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            Background = ToolCategoryPalette.Soft(category),
            BorderBrush = ToolCategoryPalette.Outline(category),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = tool.Glyph,
                FontSize = 11,
                FontWeight = FontWeight.SemiBold,
                Foreground = ToolCategoryPalette.Accent(category),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        return chip;
    }

    /// <summary>A small category dot so group headers carry the same colour cue as their entries.</summary>
    public static Control CreateCategoryDot(string category) => new Border
    {
        Width = 9,
        Height = 9,
        CornerRadius = new CornerRadius(4.5),
        Background = ToolCategoryPalette.Accent(category),
        VerticalAlignment = VerticalAlignment.Center
    };
}
