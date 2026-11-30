using OfficeIMO.Pdf;

namespace AvaPDF.Tests;

/// <summary>PDF fixtures shared by the rotation tests.</summary>
internal static class RotationFixtures
{
    /// <summary>One page with three upright paragraphs: enough text spans for the text-layer vote.</summary>
    public static byte[] CreateTextPdf() => PdfDocument.Create(pdf =>
        pdf.Page(builder => builder.Content(content =>
        {
            content.Paragraph(paragraph => paragraph.Text("First paragraph line"));
            content.Paragraph(paragraph => paragraph.Text("Second paragraph line"));
            content.Paragraph(paragraph => paragraph.Text("Third paragraph line"));
        }))).ToBytes();

    /// <summary>Page 1 upright, page 2 carrying nothing but sideways text.</summary>
    public static byte[] CreateMixedPdf()
    {
        var basePdf = PdfDocument.Create(pdf =>
        {
            pdf.Page(builder => builder.Content(content =>
            {
                content.Paragraph(paragraph => paragraph.Text("First paragraph line"));
                content.Paragraph(paragraph => paragraph.Text("Second paragraph line"));
                content.Paragraph(paragraph => paragraph.Text("Third paragraph line"));
            }));
            pdf.Page(builder => builder.Content(content => content.Paragraph(paragraph => paragraph.Text(" "))));
        }).ToBytes();

        return PdfDocument.Load(basePdf)
            .Stamp.Content(
                (canvas, context) => canvas.TextBox(
                    "Sideways line one\nSideways line two\nSideways line three",
                    40,
                    200,
                    480,
                    320,
                    new PdfCanvasTextBoxStyle { FontSize = 20, BorderWidth = 0 },
                    90),
                new PdfCanvasStampOptions { TargetPages = PdfPageSelector.Parse("2") })
            .ToBytes();
    }

    /// <summary>Fake scan: render a dense text page and paste it back as an image, optionally stored sideways.</summary>
    public static byte[] CreateScannedPdf(bool rotatePage)
    {
        // 扫描页要够“实”：行太少时缩略图里墨迹会被插值成灰底，投影就分不出横竖了。
        var scannedPage = PdfDocument.Create(pdf => pdf.Page(builder => builder.Content(content =>
        {
            for (var line = 0; line < 14; line++)
            {
                content.Paragraph(paragraph => paragraph.Text($"Scanned document body line {line + 1} with enough words to fill the width"));
            }
        }))).ToBytes();

        var scanned = RenderThumbnail(scannedPage, dpi: 100);
        var withImage = PdfDocument.Load(CreateBlankPdf())
            .Stamp.Content((canvas, context) => canvas.Image(scanned, 20, 20, context.Width - 40, context.Height - 40))
            .ToBytes();

        return rotatePage ? PdfDocument.Load(withImage).Pages.RotateBy(90, [1]).ToBytes() : withImage;
    }

    public static byte[] CreateBlankPdf() => PdfDocument.Create(pdf =>
        pdf.Page(page => page.Content(content => content.Paragraph(paragraph => paragraph.Text(" "))))).ToBytes();

    public static byte[] RenderThumbnail(byte[] pdf, int dpi = 30) =>
        PdfDocument.Load(pdf)
            .Render.Pages(PdfPageSelection.From([1]), new PdfPageRenderOptions { Dpi = dpi, ContinueOnError = true })[0]
            .Bytes!;

    public static int[] Rotations(byte[] pdf) => PdfDocument.Load(pdf)
        .Read().Pages.Select(page => ((page.RotationDegrees % 360) + 360) % 360)
        .ToArray();
}
