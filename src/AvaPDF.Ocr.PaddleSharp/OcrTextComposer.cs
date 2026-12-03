using System.Text;
using AvaPDF.Application.Abstractions;

namespace AvaPDF.Ocr.PaddleSharp;

/// <summary>One detected text box, reduced to the numbers the composer needs.</summary>
internal readonly record struct OcrFragment(
    string Text,
    double Score,
    double MinX,
    double MinY,
    double MaxX,
    double MaxY)
{
    public double Height => Math.Max(1, MaxY - MinY);

    public double CenterY => (MinY + MaxY) / 2;
}

/// <summary>
/// Puts detected boxes back into reading order: group boxes that share a baseline into one line,
/// order every line top-down, then join boxes left-to-right. A space is only inserted where Latin
/// words are separated by a wide gap, because Chinese text has no word spaces.
/// </summary>
internal static class OcrTextComposer
{
    private const double LineOverlapRatio = 0.5;
    private const double WordGapRatio = 0.5;

    public static PdfOcrResult Compose(IEnumerable<OcrFragment> fragments)
    {
        ArgumentNullException.ThrowIfNull(fragments);
        var boxes = fragments.Where(fragment => !string.IsNullOrWhiteSpace(fragment.Text)).ToList();
        if (boxes.Count == 0)
        {
            return PdfOcrResult.Empty;
        }

        var lines = new List<List<OcrFragment>>();
        foreach (var box in boxes.OrderBy(box => box.CenterY))
        {
            var line = lines.FirstOrDefault(candidate => SharesLine(candidate, box));
            if (line is null)
            {
                lines.Add([box]);
            }
            else
            {
                line.Add(box);
            }
        }

        var text = new StringBuilder();
        foreach (var line in lines
                     .OrderBy(line => line.Min(box => box.MinY))
                     .ThenBy(line => line.Min(box => box.MinX)))
        {
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            AppendLine(text, line);
        }

        var characters = boxes.Sum(box => box.Text.Length);
        var confidence = characters == 0
            ? 0
            : boxes.Sum(box => box.Score * box.Text.Length) / characters;
        return new PdfOcrResult(text.ToString(), confidence);
    }

    private static bool SharesLine(List<OcrFragment> line, OcrFragment box)
    {
        var top = line.Min(item => item.MinY);
        var bottom = line.Max(item => item.MaxY);
        var overlap = Math.Min(bottom, box.MaxY) - Math.Max(top, box.MinY);
        var shortest = Math.Min(bottom - top, box.Height);
        return overlap > 0 && overlap >= shortest * LineOverlapRatio;
    }

    private static void AppendLine(StringBuilder text, List<OcrFragment> line)
    {
        double? previousRight = null;
        var previousHeight = 0.0;
        var previousCharacter = '\0';
        foreach (var box in line.OrderBy(item => item.MinX))
        {
            var content = box.Text.Trim();
            if (content.Length == 0)
            {
                continue;
            }

            if (previousRight is not null
                && box.MinX - previousRight.Value > Math.Max(box.Height, previousHeight) * WordGapRatio
                && NeedsSpace(previousCharacter, content[0]))
            {
                text.Append(' ');
            }

            text.Append(content);
            previousRight = box.MaxX;
            previousHeight = box.Height;
            previousCharacter = content[^1];
        }
    }

    /// <summary>Latin words need a space; anything touching a CJK or full-width character does not.</summary>
    private static bool NeedsSpace(char previous, char next) => !IsWide(previous) && !IsWide(next);

    private static bool IsWide(char character) => character switch
    {
        >= '\u2E80' and <= '\u9FFF' => true,
        >= '\uF900' and <= '\uFAFF' => true,
        >= '\uFF00' and <= '\uFFEF' => true,
        _ => false
    };
}
