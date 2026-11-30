using AvaPDF.Application.Common;
using Xunit;

namespace AvaPDF.Tests;

public sealed class PdfImageCompressionPolicyTests
{
    [Fact]
    public void A_high_dpi_photo_is_resampled_to_the_target()
    {
        var plan = PdfImageCompressionPolicy.Evaluate(
            Candidate(pixelWidth: 2400, pixelHeight: 3200, displayWidth: 576, displayHeight: 768),
            targetDpi: 150);

        Assert.True(plan.ShouldCompress);
        Assert.Equal(300, plan.EffectiveDpi, 0);
        // 576pt = 8 英寸，2400px → 300 DPI；目标 150 DPI 即 1200px。
        Assert.Equal(1200, plan.TargetWidth);
        Assert.Equal(1600, plan.TargetHeight);
    }

    [Fact]
    public void An_image_below_the_target_is_never_upscaled()
    {
        var plan = PdfImageCompressionPolicy.Evaluate(
            Candidate(pixelWidth: 800, pixelHeight: 1000, displayWidth: 600, displayHeight: 750),
            targetDpi: 150);

        Assert.False(plan.ShouldCompress);
        Assert.Equal(PdfImageSkipReason.AlreadyLowResolution, plan.SkipReason);
        Assert.Equal(0, plan.TargetWidth);
    }

    [Theory]
    [InlineData("CCITTFaxDecode")]
    [InlineData("JBIG2Decode")]
    [InlineData("JPXDecode")]
    [InlineData("LZWDecode")]
    [InlineData("")]
    public void Formats_that_cannot_be_decoded_here_are_skipped(string filter)
    {
        var plan = PdfImageCompressionPolicy.Evaluate(Candidate(filter: filter), targetDpi: 150);

        Assert.Equal(PdfImageSkipReason.UnsupportedFilter, plan.SkipReason);
    }

    [Theory]
    [InlineData("DCTDecode")]
    [InlineData("/DCTDecode")]
    [InlineData("FlateDecode")]
    [InlineData("Fl")]
    public void Jpeg_and_flate_images_are_supported(string filter)
    {
        var plan = PdfImageCompressionPolicy.Evaluate(Candidate(filter: filter), targetDpi: 150);

        Assert.True(plan.ShouldCompress);
    }

    [Fact]
    public void Image_masks_are_skipped()
    {
        var plan = PdfImageCompressionPolicy.Evaluate(Candidate(isImageMask: true), targetDpi: 150);

        Assert.Equal(PdfImageSkipReason.MaskOrTransparency, plan.SkipReason);
    }

    [Fact]
    public void Transparency_masks_are_skipped()
    {
        var plan = PdfImageCompressionPolicy.Evaluate(Candidate(hasTransparencyMask: true), targetDpi: 150);

        Assert.Equal(PdfImageSkipReason.MaskOrTransparency, plan.SkipReason);
    }

    [Fact]
    public void Decode_arrays_are_skipped()
    {
        var plan = PdfImageCompressionPolicy.Evaluate(Candidate(hasExplicitDecode: true), targetDpi: 150);

        Assert.Equal(PdfImageSkipReason.DecodeParameters, plan.SkipReason);
    }

    [Theory]
    [InlineData("DeviceCMYK")]
    [InlineData("ICCBased")]
    [InlineData("Indexed")]
    [InlineData("Separation")]
    public void Colour_spaces_we_do_not_convert_are_skipped(string colorSpace)
    {
        var plan = PdfImageCompressionPolicy.Evaluate(Candidate(colorSpace: colorSpace), targetDpi: 150);

        Assert.Equal(PdfImageSkipReason.UnsupportedColorSpace, plan.SkipReason);
    }

    [Theory]
    [InlineData("DeviceRGB")]
    [InlineData("/DeviceGray")]
    [InlineData("CalRGB")]
    [InlineData(null)]
    public void Rgb_and_grey_images_are_supported(string? colorSpace)
    {
        var plan = PdfImageCompressionPolicy.Evaluate(Candidate(colorSpace: colorSpace), targetDpi: 150);

        Assert.True(plan.ShouldCompress);
    }

    [Fact]
    public void Small_images_are_not_worth_touching()
    {
        var plan = PdfImageCompressionPolicy.Evaluate(
            Candidate(pixelWidth: 120, pixelHeight: 120, displayWidth: 60, displayHeight: 60),
            targetDpi: 150);

        Assert.Equal(PdfImageSkipReason.TooSmall, plan.SkipReason);
    }

    [Fact]
    public void Effective_dpi_uses_the_displayed_size()
    {
        var candidate = Candidate(pixelWidth: 1500, pixelHeight: 2000, displayWidth: 360, displayHeight: 480);

        Assert.Equal(300, PdfImageCompressionPolicy.EffectiveDpi(candidate), 0);
    }

    private static PdfImageCandidate Candidate(
        string? filter = "DCTDecode",
        string? colorSpace = "DeviceRGB",
        int pixelWidth = 2400,
        int pixelHeight = 3200,
        double displayWidth = 576,
        double displayHeight = 768,
        bool isImageMask = false,
        bool hasTransparencyMask = false,
        bool hasUnresolvedTransparencyMask = false,
        bool hasExplicitDecode = false,
        bool hasDecodeParameters = false) =>
        new(
            "Im0",
            filter,
            colorSpace,
            pixelWidth,
            pixelHeight,
            displayWidth,
            displayHeight,
            isImageMask,
            hasTransparencyMask,
            hasUnresolvedTransparencyMask,
            hasExplicitDecode,
            hasDecodeParameters);
}
