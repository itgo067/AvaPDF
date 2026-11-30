namespace AvaPDF.Application.Common;

/// <summary>One stretch of text and how much weight its direction carries in the vote.</summary>
/// <param name="RotationDegrees">Rotation of the text itself in PDF user space; counter-clockwise is positive.</param>
/// <param name="Weight">Voting weight, normally the advance width so long lines outvote stray labels.</param>
public readonly record struct TextDirectionSample(double RotationDegrees, double Weight);

public enum PageOrientationVerdict
{
    /// <summary>The dominant text direction is already upright on screen.</summary>
    Upright,

    /// <summary>The dominant text direction is sideways or upside down.</summary>
    Rotate,

    /// <summary>Too little usable text to decide; the caller must keep the page as is.</summary>
    Undetermined
}

/// <param name="ClockwiseDegrees">Clockwise page rotation that would make the text upright; 0 unless <see cref="PageOrientationVerdict.Rotate"/>.</param>
public sealed record PageOrientationAnalysis(
    PageOrientationVerdict Verdict,
    int ClockwiseDegrees,
    int SampleCount,
    double Share);

/// <summary>
/// Decides the page orientation from the text layer alone.
/// The vote is weighted by text width and bucketed to quarter turns, because a page whose
/// body text is sideways is wrong while a page with a few decorative labels is not.
/// Without a text layer there is nothing reliable to measure, so the verdict stays undetermined.
/// </summary>
public static class PageOrientationDetector
{
    /// <summary>Fewer samples than this cannot outvote a stray stamp or page number.</summary>
    public const int MinimumSamples = 3;

    /// <summary>The dominant direction must cover this share of the measured text width.</summary>
    public const double MinimumShare = 0.6;

    public static PageOrientationAnalysis Analyze(int pageRotationDegrees, IEnumerable<TextDirectionSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var weights = new double[4];
        var counts = new int[4];
        var totalWeight = 0d;
        var sampleCount = 0;

        foreach (var sample in samples)
        {
            if (!double.IsFinite(sample.RotationDegrees))
            {
                continue;
            }

            var weight = double.IsFinite(sample.Weight) && sample.Weight > 0 ? sample.Weight : 1;
            var bin = QuarterTurnBin(pageRotationDegrees - sample.RotationDegrees);
            weights[bin] += weight;
            counts[bin]++;
            totalWeight += weight;
            sampleCount++;
        }

        if (sampleCount < MinimumSamples || totalWeight <= 0)
        {
            return new PageOrientationAnalysis(PageOrientationVerdict.Undetermined, 0, sampleCount, 0);
        }

        var best = 0;
        for (var index = 1; index < weights.Length; index++)
        {
            if (weights[index] > weights[best])
            {
                best = index;
            }
        }

        var share = weights[best] / totalWeight;
        if (counts[best] < MinimumSamples || share < MinimumShare)
        {
            return new PageOrientationAnalysis(PageOrientationVerdict.Undetermined, 0, sampleCount, share);
        }

        var clockwise = Normalize(-(best * 90));
        return clockwise == 0
            ? new PageOrientationAnalysis(PageOrientationVerdict.Upright, 0, sampleCount, share)
            : new PageOrientationAnalysis(PageOrientationVerdict.Rotate, clockwise, sampleCount, share);
    }

    /// <summary>Maps an angle to the nearest quarter turn, index 0..3 for 0°, 90°, 180°, 270°.</summary>
    private static int QuarterTurnBin(double degrees) => (int)((Math.Round(degrees / 90) % 4 + 4) % 4);

    private static int Normalize(double degrees)
    {
        var normalized = (int)Math.Round(((degrees % 360) + 360) % 360);
        return normalized == 360 ? 0 : normalized;
    }
}
