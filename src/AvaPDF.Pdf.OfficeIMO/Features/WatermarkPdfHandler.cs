using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Drawing;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

public sealed class WatermarkPdfHandler : PdfOperationHandler<WatermarkPdfRequest>
{
    private const long MaximumImageBytes = 128L * 1024 * 1024;
    private const int MaximumTextLength = 80;
    private const double MaximumFontSize = 256;

    public override PdfOperationKind Kind => PdfOperationKind.Watermark;

    protected override async Task<PdfOperationResult> HandleAsync(
        WatermarkPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        var text = Validate(request);
        var imageBytes = await ReadImageAsync(request, cancellationToken).ConfigureAwait(false);

        OfficePdf.Report(progress, 15, "正在读取 PDF");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var selectedPages = PageRangeExpression.Resolve(request.PageRanges, pageCount, allowEmpty: true, distinct: true);
        OfficePdf.Report(progress, 45, $"正在为 {selectedPages.Count} 页添加水印");

        var targetPages = string.IsNullOrWhiteSpace(request.PageRanges) ? null : PdfPageSelector.Parse(string.Join(',', selectedPages));
        var result = text is not null
            ? StampText(document, request, text, targetPages, cancellationToken)
            : StampImage(document, request, imageBytes!, targetPages, cancellationToken);

        var fileName = $"{OfficePdf.Stem(request.Source)}-watermarked.pdf";
        OfficePdf.Report(progress, 85, "正在写入水印结果");
        await OfficePdf.SaveAsync(result, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "水印添加完成");
        return PdfOperationResult.Single(fileName, Describe(request, selectedPages.Count));
    }

    /// <summary>
    /// 文字水印走画布贴章：页面坐标原点在左上角，宽高已是考虑页面旋转后的可视尺寸，
    /// 因此旋转斜置或整页平铺都只需要在可视空间里算位置。
    /// </summary>
    private static PdfDocument StampText(
        PdfDocument document,
        WatermarkPdfRequest request,
        string text,
        PdfPageSelector? targetPages,
        CancellationToken cancellationToken)
    {
        var options = new PdfCanvasStampOptions
        {
            TargetPages = targetPages,
            Opacity = request.Opacity,
            BehindContent = request.BehindContent,
            RenderingOptions = CreateRenderingOptions(),
            CancellationToken = cancellationToken
        };

        return document.Stamp.Content(
            (canvas, page) => DrawText(canvas, page, request, text),
            options);
    }

    private static PdfDocument StampImage(
        PdfDocument document,
        WatermarkPdfRequest request,
        byte[] imageBytes,
        PdfPageSelector? targetPages,
        CancellationToken cancellationToken)
    {
        var options = new PdfWatermarkOptions
        {
            ImageBytes = imageBytes,
            TargetPages = targetPages,
            Opacity = request.Opacity,
            RotationDegrees = request.RotationDegrees,
            Width = request.Width ?? 180,
            Height = request.Height ?? 80,
            BehindContent = request.BehindContent,
            CancellationToken = cancellationToken
        };

        return document.Stamp.Watermark(options, null);
    }

    private static void DrawText(
        PdfPageCanvas canvas,
        PdfStampPageContext page,
        WatermarkPdfRequest request,
        string text)
    {
        var style = new PdfCanvasTextBoxStyle
        {
            Align = PdfAlign.Center,
            VerticalAlign = PdfVerticalAlign.Middle,
            FontSize = request.FontSize,
            TextColor = MapColor(request.Color),
            BorderWidth = 0
        };

        var band = Math.Max(request.FontSize * 2, 12);
        var top = (page.Height - band) / 2;

        switch (request.Layout)
        {
            case PdfWatermarkLayout.Center:
                canvas.TextBox(text, 0, top, page.Width, band, style);
                break;
            case PdfWatermarkLayout.Tile:
                DrawTiles(canvas, page, request, text, style);
                break;
            default:
                canvas.Effect(
                    OfficeTransform.RotateDegrees(request.RotationDegrees, page.Width / 2, page.Height / 2),
                    1,
                    rotated => rotated.TextBox(text, 0, top, page.Width, band, style));
                break;
        }
    }

    private static void DrawTiles(
        PdfPageCanvas canvas,
        PdfStampPageContext page,
        WatermarkPdfRequest request,
        string text,
        PdfCanvasTextBoxStyle style)
    {
        // 单元格至少要放下旋转后的整行文字，否则上下相邻的水印会互相压字，左右两侧也会被裁切。
        var radians = Math.Abs(request.RotationDegrees) * Math.PI / 180;
        var textWidth = EstimateTextWidth(text, request.FontSize);
        var rotatedWidth = (textWidth * Math.Cos(radians)) + (request.FontSize * Math.Sin(radians));
        var rotatedHeight = (textWidth * Math.Sin(radians)) + (request.FontSize * Math.Cos(radians));
        var cellWidth = Math.Max(rotatedWidth + (request.FontSize * 2), page.Width / 4);
        var cellHeight = Math.Max(rotatedHeight + request.FontSize, request.FontSize * 2.5);
        var columns = Math.Max(1, (int)Math.Floor(page.Width / cellWidth));
        var rows = Math.Max(1, (int)Math.Floor(page.Height / cellHeight));
        var stepX = page.Width / columns;
        var stepY = page.Height / rows;

        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var x = column * stepX;
                var y = row * stepY;
                canvas.Effect(
                    OfficeTransform.RotateDegrees(request.RotationDegrees, x + (stepX / 2), y + (stepY / 2)),
                    1,
                    rotated => rotated.TextBox(text, x, y, stepX, stepY, style));
            }
        }
    }

    private static PdfOptions CreateRenderingOptions()
    {
        // 标准 14 字体只有 WinAnsi 编码，中文必须依赖系统字体回退，否则写入时会直接报编码错误。
        var options = new PdfOptions().UseTextFallbacks(PdfTextFallbackFeatures.Default);
        options.TryUseDefaultDocumentFontFallback(true);
        options.TryRegisterDefaultDocumentMonospaceFontFallback(true);
        const string fallbackFont = "/usr/share/fonts/truetype/droid/DroidSansFallbackFull.ttf";
        if (File.Exists(fallbackFont))
        {
            options.UseFontFamily("Droid Sans Fallback", fallbackFont, fallbackFont, fallbackFont, fallbackFont);
        }
        else
        {
            options.TryRegisterEmbeddedFontFallbacksFromSystem(UnicodeFontFamilies.SystemCandidates);
        }

        return options;
    }

    private static double EstimateTextWidth(string text, double fontSize)
    {
        var width = 0d;
        foreach (var character in text)
        {
            width += character >= '\u2E80' ? 1 : 0.55;
        }

        return width * fontSize;
    }

    private static PdfColor MapColor(PdfWatermarkColor color) => color switch
    {
        PdfWatermarkColor.Red => PdfColor.FromRgb(200, 32, 32),
        PdfWatermarkColor.Blue => PdfColor.FromRgb(32, 80, 200),
        PdfWatermarkColor.Green => PdfColor.FromRgb(32, 140, 80),
        PdfWatermarkColor.Black => PdfColor.FromRgb(24, 24, 24),
        _ => PdfColor.FromRgb(120, 120, 120)
    };

    private static async Task<byte[]?> ReadImageAsync(WatermarkPdfRequest request, CancellationToken cancellationToken)
    {
        if (request.ImageSource is null)
        {
            return null;
        }

        await using var imageInput = await request.ImageSource.OpenReadAsync(cancellationToken).ConfigureAwait(false);
        if (imageInput.CanSeek && imageInput.Length > MaximumImageBytes)
        {
            throw new InvalidDataException("水印图片超过 128 MiB 限制。 ");
        }

        var buffer = new MemoryStream();
        await imageInput.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (buffer.Length > MaximumImageBytes)
        {
            throw new InvalidDataException("水印图片超过 128 MiB 限制。 ");
        }

        return buffer.ToArray();
    }

    /// <summary>Validates the request and returns the trimmed text, or <c>null</c> for image watermarks.</summary>
    private static string? Validate(WatermarkPdfRequest request)
    {
        if (request.Opacity is <= 0 or > 1)
        {
            throw new ArgumentException("水印透明度必须大于 0 且不超过 1。 ");
        }

        if (request.FontSize is <= 0 or > MaximumFontSize)
        {
            throw new ArgumentException($"水印文字大小必须在 0 到 {MaximumFontSize:0} 点之间。 ");
        }

        if (request.RotationDegrees is < -180 or > 180)
        {
            throw new ArgumentException("水印旋转角度需在 -180° 到 180° 之间。 ");
        }

        if (request.Layout is not (PdfWatermarkLayout.Diagonal or PdfWatermarkLayout.Center or PdfWatermarkLayout.Tile))
        {
            throw new ArgumentException("不支持的水印布局。 ");
        }

        if (request.Color is not (PdfWatermarkColor.Gray or PdfWatermarkColor.Red or PdfWatermarkColor.Blue
            or PdfWatermarkColor.Green or PdfWatermarkColor.Black))
        {
            throw new ArgumentException("不支持的水印颜色。 ");
        }

        switch (request.WatermarkKind)
        {
            case PdfWatermarkKind.Text:
                var text = request.Text?.Trim() ?? string.Empty;
                if (text.Length == 0)
                {
                    throw new ArgumentException("请输入水印文字。 ");
                }

                if (text.Length > MaximumTextLength)
                {
                    throw new ArgumentException($"水印文字不能超过 {MaximumTextLength} 个字符。 ");
                }

                return text;
            case PdfWatermarkKind.Image:
                if (request.ImageSource is null)
                {
                    throw new ArgumentException("请选择水印图片。 ");
                }

                return null;
            default:
                throw new ArgumentException("不支持的水印类型。 ");
        }
    }

    private static string Describe(WatermarkPdfRequest request, int pageCount)
    {
        if (request.WatermarkKind == PdfWatermarkKind.Image)
        {
            return $"已为 {pageCount} 页添加图片水印，源文件保持不变。";
        }

        var layout = request.Layout switch
        {
            PdfWatermarkLayout.Tile => "整页平铺",
            PdfWatermarkLayout.Center => "居中水平",
            _ => "居中倾斜"
        };
        var layer = request.BehindContent ? "正文下方" : "正文上方";
        return $"已为 {pageCount} 页添加文字水印（{layout}，{layer}，不透明度 {request.Opacity:P0}），源文件保持不变。";
    }
}
