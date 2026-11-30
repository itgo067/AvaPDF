using AvaPDF.Application.Common;
using Xunit;

namespace AvaPDF.Tests;

public sealed class InkProjectionAnalyzerTests
{
    [Fact]
    public void Horizontal_lines_of_ink_read_as_upright()
    {
        var image = Stripes(width: 60, height: 80, horizontal: true);

        var result = InkProjectionAnalyzer.Analyze(image, 60, 80);

        Assert.Equal(InkProjectionVerdict.Upright, result.Verdict);
        Assert.True(result.RowVariation > result.ColumnVariation);
    }

    [Fact]
    public void Vertical_lines_of_ink_read_as_sideways()
    {
        var image = Stripes(width: 80, height: 60, horizontal: false);

        var result = InkProjectionAnalyzer.Analyze(image, 80, 60);

        Assert.Equal(InkProjectionVerdict.Sideways, result.Verdict);
        Assert.True(result.ColumnVariation > result.RowVariation);
    }

    [Fact]
    public void A_blank_page_cannot_be_judged()
    {
        var image = Enumerable.Repeat((byte)255, 60 * 80).ToArray();

        var result = InkProjectionAnalyzer.Analyze(image, 60, 80);

        Assert.Equal(InkProjectionVerdict.Unclear, result.Verdict);
    }

    [Fact]
    public void A_solid_black_page_cannot_be_judged()
    {
        var image = new byte[60 * 80];

        var result = InkProjectionAnalyzer.Analyze(image, 60, 80);

        Assert.Equal(InkProjectionVerdict.Unclear, result.Verdict);
    }

    [Fact]
    public void A_single_dot_is_too_little_ink()
    {
        var image = Enumerable.Repeat((byte)255, 60 * 80).ToArray();
        image[(30 * 60) + 30] = 0;

        var result = InkProjectionAnalyzer.Analyze(image, 60, 80);

        Assert.Equal(InkProjectionVerdict.Unclear, result.Verdict);
    }

    [Fact]
    public void Buffers_that_are_too_small_are_rejected()
    {
        var result = InkProjectionAnalyzer.Analyze(new byte[4], 2, 2);

        Assert.Equal(InkProjectionVerdict.Unclear, result.Verdict);
    }

    [Fact]
    public void Evenly_spread_ink_cannot_be_judged()
    {
        // 一半像素均匀散布的噪点：两个方向都没有行/列的起伏。
        var image = new byte[60 * 80];
        for (var index = 0; index < image.Length; index++)
        {
            image[index] = index % 2 == 0 ? (byte)250 : (byte)210;
        }

        var result = InkProjectionAnalyzer.Analyze(image, 60, 80);

        Assert.Equal(InkProjectionVerdict.Unclear, result.Verdict);
    }

    /// <summary>
    /// White page with dark lines of ink, either running across rows (text lines) or across columns (sideways text).
    /// Line lengths vary so the perpendicular projection is uneven too, as it is on a real page.
    /// </summary>
    private static byte[] Stripes(int width, int height, bool horizontal)
    {
        var image = Enumerable.Repeat((byte)255, width * height).ToArray();
        var lines = (horizontal ? height : width) / 8;
        for (var line = 0; line < lines; line++)
        {
            var start = (line * 8) + 1;
            var length = (int)((horizontal ? width : height) * (0.35 + (0.5 * (line % 5) / 5)));
            for (var thickness = 0; thickness < 3; thickness++)
            {
                for (var step = 0; step < length; step++)
                {
                    var x = horizontal ? step + 2 : start + thickness;
                    var y = horizontal ? start + thickness : step + 2;
                    if (x < width && y < height)
                    {
                        image[(y * width) + x] = 30;
                    }
                }
            }
        }

        return image;
    }
}
