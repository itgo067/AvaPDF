using AvaPDF.Application.Common;
using AvaPDF.Application.Operations;
using AvaPDF.Domain;
using OfficeIMO.Pdf;

namespace AvaPDF.Pdf.OfficeIMO.Features;

/// <summary>
/// Trims the visible area of the selected pages. Cropping changes the page's crop box only:
/// content outside the visible area is still in the file, which is why "reset" can bring it back.
/// </summary>
public sealed class CropPdfHandler : PdfOperationHandler<CropPdfRequest>
{
    private const double PointsPerMillimeter = 72.0 / 25.4;

    /// <summary>The visible area must keep at least this much of both dimensions.</summary>
    private const double MinimumVisiblePoints = 36;

    public override PdfOperationKind Kind => PdfOperationKind.Crop;

    protected override async Task<PdfOperationResult> HandleAsync(
        CropPdfRequest request,
        IProgress<PdfOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        OfficePdf.RequirePdf(request.Source);
        if (request.Mode is not (PdfCropMode.Insets or PdfCropMode.Reset))
        {
            throw new ArgumentException("不支持的裁剪方式。 ");
        }

        if (request.Unit is not (PdfCropUnit.Millimeters or PdfCropUnit.Points))
        {
            throw new ArgumentException("不支持的裁剪单位。 ");
        }

        var (left, bottom, right, top) = ToPoints(request);
        if (request.Mode == PdfCropMode.Insets)
        {
            ValidateInsets(request, left, bottom, right, top);
        }

        OfficePdf.Report(progress, 15, "正在读取 PDF");
        var document = await OfficePdf.LoadAsync(request.Source, cancellationToken).ConfigureAwait(false);
        var pageCount = OfficePdf.GetPageCount(document, cancellationToken);
        var pages = PageRangeExpression.Resolve(request.PageRanges, pageCount, allowEmpty: true, distinct: true);
        var selection = string.IsNullOrWhiteSpace(request.PageRanges)
            ? Enumerable.Range(1, pageCount).ToArray()
            : pages.ToArray();
        var target = PdfPageSelection.From(selection);

        if (request.Mode == PdfCropMode.Insets)
        {
            EnsurePagesKeepVisibleArea(document, selection, left, bottom, right, top, cancellationToken);
        }

        OfficePdf.Report(progress, 45, request.Mode == PdfCropMode.Insets ? $"正在裁剪 {selection.Length} 页" : $"正在恢复 {selection.Length} 页的裁剪区域");
        var edit = request.Mode == PdfCropMode.Insets
            ? PdfPageAttributeEdit.CropMargins(left, bottom, right, top, target)
            : PdfPageAttributeEdit.ResetCrop(target);
        var result = document.Pages.ApplyAttributes([edit]);

        var fileName = $"{OfficePdf.Stem(request.Source)}-cropped.pdf";
        OfficePdf.Report(progress, 80, "正在写入裁剪结果");
        await OfficePdf.SaveAsync(result, request.Output, fileName, cancellationToken).ConfigureAwait(false);
        OfficePdf.Report(progress, 100, "裁剪完成");

        var message = request.Mode == PdfCropMode.Insets
            ? $"已裁剪 {selection.Length} 页（左 {Format(request.Left)}、下 {Format(request.Bottom)}、右 {Format(request.Right)}、上 {Format(request.Top)} {UnitLabel(request.Unit)}）。裁剪只改变可见区域，页面内容仍保留在文件中。"
            : $"已恢复 {selection.Length} 页的完整可见区域。";
        return PdfOperationResult.Single(fileName, message);
    }

    private static (double Left, double Bottom, double Right, double Top) ToPoints(CropPdfRequest request)
    {
        var factor = request.Unit == PdfCropUnit.Millimeters ? PointsPerMillimeter : 1;
        return (request.Left * factor, request.Bottom * factor, request.Right * factor, request.Top * factor);
    }

    private static void ValidateInsets(CropPdfRequest request, double left, double bottom, double right, double top)
    {
        if (request.Left < 0 || request.Bottom < 0 || request.Right < 0 || request.Top < 0)
        {
            throw new ArgumentException("裁剪留白不能为负数。 ");
        }

        if (left + bottom + right + top <= 0)
        {
            throw new ArgumentException("请输入至少一边的裁剪留白。 ");
        }

        foreach (var (value, name) in new[] { (request.Left, "左"), (request.Bottom, "下"), (request.Right, "右"), (request.Top, "上") })
        {
            if (value > 5_000)
            {
                throw new ArgumentException($"{name}侧留白过大。 ");
            }
        }
    }

    private static void EnsurePagesKeepVisibleArea(
        PdfDocument document,
        IReadOnlyList<int> selection,
        double left,
        double bottom,
        double right,
        double top,
        CancellationToken cancellationToken)
    {
        // 只需要页面尺寸，不触发文字层解码；字体映射不支持的 PDF 也能裁剪。
        var pages = OfficePdf.GetPageGeometry(document, cancellationToken);
        foreach (var page in pages.Where(page => selection.Contains(page.PageNumber)))
        {
            if (page.Width - left - right < MinimumVisiblePoints || page.Height - bottom - top < MinimumVisiblePoints)
            {
                throw new ArgumentException($"第 {page.PageNumber} 页裁剪后可见区域过小，请减小留白。 ");
            }
        }
    }

    private static string UnitLabel(PdfCropUnit unit) => unit == PdfCropUnit.Millimeters ? "毫米" : "点";

    private static string Format(double value) => value.ToString("0.##");
}
