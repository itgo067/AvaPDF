using AvaPDF.Application.Abstractions;
using AvaPDF.Application.Operations;
using AvaPDF.Pdf.OfficeIMO.Features;
using AvaPDF.Pdf.OfficeIMO.Raster;
using Xunit;

namespace AvaPDF.Tests;

public sealed class RotationInspectionTests
{
    [Fact]
    public async Task A_scan_with_upright_ink_is_reported_upright()
    {
        var inspection = await InspectAsync(RotationFixtures.CreateScannedPdf(rotatePage: false));

        var page = Assert.Single(inspection.Pages);
        Assert.Equal(PdfPageOrientationVerdict.Upright, page.Verdict);
        Assert.Equal(PdfOrientationEvidence.Ink, page.Evidence);
    }

    [Fact]
    public async Task A_scan_stored_on_its_side_is_reported_as_a_suspect()
    {
        var inspection = await InspectAsync(RotationFixtures.CreateScannedPdf(rotatePage: true));

        var page = Assert.Single(inspection.Pages);
        Assert.Equal(PdfPageOrientationVerdict.Suspect, page.Verdict);
        Assert.Equal(PdfOrientationEvidence.Ink, page.Evidence);
        // 墨迹分不出左右，所以不给出角度。
        Assert.Equal(0, page.SuggestedClockwiseDegrees);
        Assert.Equal(90, page.CurrentRotationDegrees);
    }

    [Fact]
    public async Task A_blank_page_cannot_be_judged()
    {
        var inspection = await InspectAsync(RotationFixtures.CreateBlankPdf());

        var page = Assert.Single(inspection.Pages);
        Assert.Equal(PdfPageOrientationVerdict.Unknown, page.Verdict);
    }

    [Fact]
    public async Task The_text_layer_wins_over_ink_projection()
    {
        var inspection = await InspectAsync(RotationFixtures.CreateTextPdf());

        var page = Assert.Single(inspection.Pages);
        Assert.Equal(PdfPageOrientationVerdict.Upright, page.Verdict);
        Assert.Equal(PdfOrientationEvidence.TextLayer, page.Evidence);
    }

    [Fact]
    public async Task Inspection_only_covers_the_requested_range()
    {
        var inspection = await InspectAsync(RotationFixtures.CreateMixedPdf(), "2");

        var page = Assert.Single(inspection.Pages);
        Assert.Equal(2, page.PageNumber);
        Assert.Equal(PdfPageOrientationVerdict.Rotate, page.Verdict);
        Assert.Equal(90, page.SuggestedClockwiseDegrees);
    }

    [Fact]
    public async Task Every_selected_page_gets_a_row()
    {
        var inspection = await InspectAsync(RotationFixtures.CreateMixedPdf());

        Assert.Equal([1, 2], inspection.Pages.Select(page => page.PageNumber).ToArray());
        Assert.Equal(PdfPageOrientationVerdict.Upright, inspection.Pages[0].Verdict);
    }

    [Fact]
    public void The_png_reader_decodes_a_rendered_thumbnail()
    {
        var thumbnail = RotationFixtures.RenderThumbnail(RotationFixtures.CreateTextPdf(), dpi: 72);

        Assert.True(PngLuminance.TryRead(thumbnail, out var luminance, out var width, out var height));
        Assert.True(width > 8 && height > 8);
        Assert.Equal(width * height, luminance.Length);

        // 纸是白的，字是黑的：平均值应当偏亮，同时仍有深色像素。
        var mean = luminance.Average(value => (double)value);
        Assert.True(mean > 180, $"mean luminance was {mean:F1}");
        Assert.True(luminance.Min() < 180, $"no ink was decoded; darkest pixel was {luminance.Min()}");
    }

    [Fact]
    public void The_png_reader_expands_one_bit_greyscale()
    {
        // 全白页面会被渲染器压成 1 位灰度 PNG，解码后必须仍然是白纸。
        var thumbnail = RotationFixtures.RenderThumbnail(RotationFixtures.CreateBlankPdf());

        Assert.True(PngLuminance.TryRead(thumbnail, out var luminance, out _, out _));
        Assert.All(luminance, value => Assert.Equal(255, value));
    }

    private static async Task<PdfRotationInspection> InspectAsync(byte[] pdf, string? pageRanges = null) =>
        await new PdfRotationInspector().InspectAsync(Source("source.pdf", pdf), pageRanges, null, CancellationToken.None);

    private static IPdfSource Source(string name, byte[] bytes) =>
        new DelegatePdfSource(name, _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));
}
