using AvaPDF.Desktop.ViewModels;
using Avalonia.Controls;
using Avalonia.Media;
using Xunit;

namespace AvaPDF.Tests;

public sealed class ToolPaletteTests
{
    [Fact]
    public void Every_category_has_its_own_colour()
    {
        var accents = Categories()
            .Select(category => ((ISolidColorBrush)ToolCategoryPalette.Accent(category)).Color)
            .ToArray();

        Assert.Equal(accents.Length, accents.Distinct().Count());
    }

    [Fact]
    public void The_soft_tone_is_the_same_hue_at_low_alpha()
    {
        foreach (var category in Categories())
        {
            var accent = ((ISolidColorBrush)ToolCategoryPalette.Accent(category)).Color;
            var soft = ((ISolidColorBrush)ToolCategoryPalette.Soft(category)).Color;

            Assert.Equal(accent.R, soft.R);
            Assert.Equal(accent.G, soft.G);
            Assert.Equal(accent.B, soft.B);
            // 背景色与前景同色相，区别在画刷自身的不透明度上。
            Assert.True(((ISolidColorBrush)ToolCategoryPalette.Soft(category)).Opacity
                < ((ISolidColorBrush)ToolCategoryPalette.Accent(category)).Opacity);
        }
    }

    [Fact]
    public void An_unknown_category_falls_back_to_grey()
    {
        var accent = (ISolidColorBrush)ToolCategoryPalette.Accent("不存在的分类");

        Assert.Equal(0x6B, accent.Color.R);
        Assert.Equal(0x72, accent.Color.G);
        Assert.Equal(0x80, accent.Color.B);
    }

    [Fact]
    public void Sidebar_entries_carry_a_coloured_icon_for_their_category()
    {
        var viewModel = ViewModelFixtures.CreateViewModel();
        viewModel.SelectToolCommand.Execute(AvaPDF.Domain.PdfToolCatalog.Get(AvaPDF.Domain.PdfOperationKind.SignPdf));

        var group = viewModel.ToolCategories.Single(item => item.Header?.ToString()?.StartsWith("安全与信息") == true);
        Assert.IsType<Border>(group.Icon);

        var tool = group.ItemsSource!.Cast<Ursa.Controls.NavMenuItem>()
            .Single(item => item.Header?.ToString() == "数字签名");
        var icon = Assert.IsType<Border>(tool.Icon);
        Assert.Same(ToolCategoryPalette.Soft("安全与信息"), icon.Background);
        var glyph = Assert.IsType<TextBlock>(icon.Child);
        Assert.Same(ToolCategoryPalette.Accent("安全与信息"), glyph.Foreground);
        Assert.Equal("署", glyph.Text);
    }

    private static IReadOnlyList<string> Categories() => AvaPDF.Domain.PdfToolSearch.CategoryOrder;
}
