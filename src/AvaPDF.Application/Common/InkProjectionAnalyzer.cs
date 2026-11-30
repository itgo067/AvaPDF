namespace AvaPDF.Application.Common;

public enum InkProjectionVerdict
{
    /// <summary>Projections look like horizontal lines of text.</summary>
    Upright,

    /// <summary>Projections look like vertical lines of text: the page is lying on its side.</summary>
    Sideways,

    /// <summary>Too little contrast or too little ink to say anything.</summary>
    Unclear
}

/// <param name="RowVariation">Coefficient of variation of the ink-per-row series; high for horizontal text lines.</param>
/// <param name="ColumnVariation">Coefficient of variation of the ink-per-column series; high for vertical text lines.</param>
/// <param name="InkShare">Share of pixels counted as ink.</param>
public sealed record InkProjectionResult(
    InkProjectionVerdict Verdict,
    double RowVariation,
    double ColumnVariation,
    double InkShare);

/// <summary>
/// Orientation from ink alone, for pages without any text layer (scans and photos).
/// Rows of text make the row projection peak and dip while the column projection stays flat;
/// a page stored sideways swaps the two. The test therefore compares how uneven the two
/// projections are, and refuses to answer when they are too close to call.
/// It can tell "lying down" from "upright", but never left from right, and never upside down.
/// </summary>
public static class InkProjectionAnalyzer
{
    /// <summary>Below this share of ink the page is blank; above the upper bound it is a solid block.</summary>
    public const double MinimumInkShare = 0.004;
    public const double MaximumInkShare = 0.7;

    /// <summary>The decisive projection must vary at least this much and lead by this ratio.</summary>
    public const double MinimumDecisiveVariation = 0.5;
    public const double MinimumVariationRatio = 1.35;
    public const double MinimumFlattishVariation = 0.05;

    /// <summary>Ink is noticeably darker than the page average; the offset ignores faint paper texture.</summary>
    private const double InkContrastFactor = 0.82;
    private const double InkContrastOffset = 12;

    public static InkProjectionResult Analyze(ReadOnlySpan<byte> luminance, int width, int height)
    {
        if (width < 8 || height < 8 || luminance.Length < width * height)
        {
            return new InkProjectionResult(InkProjectionVerdict.Unclear, 0, 0, 0);
        }

        long total = 0;
        for (var index = 0; index < width * height; index++)
        {
            total += luminance[index];
        }

        var mean = (double)total / (width * height);
        if (mean <= 0)
        {
            return new InkProjectionResult(InkProjectionVerdict.Unclear, 0, 0, 0);
        }

        var inkThreshold = Math.Min(mean * InkContrastFactor, mean - InkContrastOffset);
        if (inkThreshold >= mean - 1)
        {
            return new InkProjectionResult(InkProjectionVerdict.Unclear, 0, 0, 0);
        }

        var rows = new double[height];
        var columns = new double[width];
        long inkPixels = 0;
        for (var y = 0; y < height; y++)
        {
            var rowStart = y * width;
            for (var x = 0; x < width; x++)
            {
                if (luminance[rowStart + x] >= inkThreshold)
                {
                    continue;
                }

                rows[y]++;
                columns[x]++;
                inkPixels++;
            }
        }

        var inkShare = (double)inkPixels / (width * height);
        if (inkShare is < MinimumInkShare or > MaximumInkShare)
        {
            return new InkProjectionResult(InkProjectionVerdict.Unclear, 0, 0, inkShare);
        }

        var rowVariation = Variation(rows);
        var columnVariation = Variation(columns);
        var highest = Math.Max(rowVariation, columnVariation);
        var lowest = Math.Min(rowVariation, columnVariation);
        var decisive = lowest > MinimumFlattishVariation
            && highest >= MinimumDecisiveVariation
            && highest / lowest >= MinimumVariationRatio;

        if (!decisive)
        {
            return new InkProjectionResult(InkProjectionVerdict.Unclear, rowVariation, columnVariation, inkShare);
        }

        return new InkProjectionResult(
            columnVariation > rowVariation ? InkProjectionVerdict.Sideways : InkProjectionVerdict.Upright,
            rowVariation,
            columnVariation,
            inkShare);
    }

    /// <summary>Coefficient of variation: how uneven the series is relative to its own mean.</summary>
    private static double Variation(double[] series)
    {
        var mean = series.Average();
        if (mean <= 0)
        {
            return 0;
        }

        var sum = 0d;
        foreach (var value in series)
        {
            var deviation = value - mean;
            sum += deviation * deviation;
        }

        return Math.Sqrt(sum / series.Length) / mean;
    }
}
