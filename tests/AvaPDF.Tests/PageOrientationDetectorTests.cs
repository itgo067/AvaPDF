using AvaPDF.Application.Common;
using Xunit;

namespace AvaPDF.Tests;

public sealed class PageOrientationDetectorTests
{
    [Fact]
    public void Upright_text_on_an_unrotated_page_needs_no_change()
    {
        var analysis = Analyze(0, (0, 100), (0, 90), (0, 80));

        Assert.Equal(PageOrientationVerdict.Upright, analysis.Verdict);
        Assert.Equal(0, analysis.ClockwiseDegrees);
        Assert.Equal(3, analysis.SampleCount);
    }

    [Theory]
    [InlineData(90, 90)]
    [InlineData(-90, 270)]
    [InlineData(180, 180)]
    [InlineData(270, 270)]
    public void Text_rotated_in_content_space_gets_the_opposite_page_turn(double textRotation, int expected)
    {
        var analysis = Analyze(0, (textRotation, 100), (textRotation, 90), (textRotation, 80));

        Assert.Equal(PageOrientationVerdict.Rotate, analysis.Verdict);
        Assert.Equal(expected, analysis.ClockwiseDegrees);
    }

    [Fact]
    public void Page_rotation_is_folded_into_the_verdict()
    {
        // 内容在用户空间是正的，但页面 /Rotate 是 90，屏幕上就是躺着的：应当减掉这 90°。
        var analysis = Analyze(90, (0, 100), (0, 90), (0, 80));

        Assert.Equal(PageOrientationVerdict.Rotate, analysis.Verdict);
        Assert.Equal(270, analysis.ClockwiseDegrees);
    }

    [Fact]
    public void Upright_text_on_a_rotated_page_counts_as_already_fixed()
    {
        var analysis = Analyze(90, (90, 100), (90, 90), (90, 80));

        Assert.Equal(PageOrientationVerdict.Upright, analysis.Verdict);
        Assert.Equal(0, analysis.ClockwiseDegrees);
    }

    [Fact]
    public void Two_stray_sideways_spans_cannot_outvote_a_page_of_body_text()
    {
        var analysis = Analyze(0, (0, 300), (0, 260), (0, 240), (90, 40), (90, 30));

        Assert.Equal(PageOrientationVerdict.Upright, analysis.Verdict);
        Assert.Equal(0, analysis.ClockwiseDegrees);
    }

    [Fact]
    public void A_sideways_majority_is_rotated_even_with_some_upright_text()
    {
        var analysis = Analyze(0, (90, 300), (90, 260), (90, 240), (0, 40));

        Assert.Equal(PageOrientationVerdict.Rotate, analysis.Verdict);
        Assert.Equal(90, analysis.ClockwiseDegrees);
    }

    [Fact]
    public void Too_few_samples_stay_undetermined()
    {
        var analysis = Analyze(0, (90, 300), (90, 260));

        Assert.Equal(PageOrientationVerdict.Undetermined, analysis.Verdict);
        Assert.Equal(0, analysis.ClockwiseDegrees);
        Assert.Equal(2, analysis.SampleCount);
    }

    [Fact]
    public void A_heavy_but_single_sideways_line_is_not_enough()
    {
        // 权重再大也不能由单行文字决定整页方向。
        var analysis = Analyze(0, (90, 5000), (0, 40), (0, 40));

        Assert.Equal(PageOrientationVerdict.Undetermined, analysis.Verdict);
    }

    [Fact]
    public void Mixed_directions_below_the_share_threshold_stay_undetermined()
    {
        var analysis = Analyze(0, (0, 100), (0, 100), (90, 100), (270, 100));

        Assert.Equal(PageOrientationVerdict.Undetermined, analysis.Verdict);
    }

    [Fact]
    public void Pages_without_text_are_undetermined()
    {
        var analysis = Analyze(0);

        Assert.Equal(PageOrientationVerdict.Undetermined, analysis.Verdict);
        Assert.Equal(0, analysis.SampleCount);
    }

    [Fact]
    public void Non_finite_samples_are_ignored()
    {
        var analysis = Analyze(0, (double.NaN, 100), (0, 100), (0, 90), (0, 80));

        Assert.Equal(PageOrientationVerdict.Upright, analysis.Verdict);
        Assert.Equal(3, analysis.SampleCount);
    }

    private static PageOrientationAnalysis Analyze(int pageRotation, params (double Rotation, double Weight)[] samples) =>
        PageOrientationDetector.Analyze(
            pageRotation,
            samples.Select(sample => new TextDirectionSample(sample.Rotation, sample.Weight)));
}
