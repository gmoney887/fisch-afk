using OpenCvSharp;
using FischMacroCS.Core;

namespace FischMacroCS.Vision;

/// <summary>What the crate workflow has to read when it opens something other than crates.</summary>
public interface IOpenableText
{
    /// <summary>Whether the inventory's search field holds the wanted text.</summary>
    /// <param name="header">The "Appraise Fish" button above the field.</param>
    bool Filtered(Mat frame, Point header);
    /// <summary>Whether the prompt of the dialog asks to open something.</summary>
    bool AsksToOpen(Mat frame);
}

/// <summary>
/// The search text is anything the user typed, so there is no template for it. It is read with the text recognition
/// that already reads rewards. The workflow looks at the field many times, so a field that did not change is not read again.
/// </summary>
internal sealed class OpenableText(string search, Func<Mat, double, AppraisalTextReader.Word[][]> read) : IOpenableText, IDisposable
{
    public const int MaximumLength = 40;

    /// <summary>The text as it can be typed into the game, or null when it cannot be searched for.</summary>
    public static string? Usable(string text)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        // A shorter text would match nearly everything in the inventory.
        return text.Length is >= 3 and <= MaximumLength && text.All(c => char.IsAsciiLetterOrDigit(c) || c == ' ') ? text : null;
    }

    private readonly string _wanted = Shape(search);
    private Mat? _field;
    private bool _filtered;

    public bool Filtered(Mat frame, Point header)
    {
        double unit = frame.Height / 1369.0;
        // From the middle of the panel up to the question mark.
        var bounds = Rect.FromLTRB((int)(frame.Width / 2.0 - 4 * unit), (int)(header.Y + 30 * unit), (int)(frame.Width / 2.0 + 294 * unit), (int)(header.Y + 64 * unit));
        if ((bounds & new Rect(0, 0, frame.Width, frame.Height)) != bounds) return false;
        using var field = new Mat(frame, bounds);
        using var region = field.Clone();
        var ink = Ink(region);
        RemoveCursor(region, ink, unit);
        if (_field != null && _field.Size() == ink.Size())
        {
            using var difference = new Mat();
            Cv2.BitwiseXor(_field, ink, difference);
            // Less than the smallest letter.
            if (Cv2.CountNonZero(difference) < 12 * unit * unit) { ink.Dispose(); return _filtered; }
        }
        _field?.Dispose();
        _field = ink;
        return _filtered = Reads(region, ink, unit);
    }

    private bool Reads(Mat region, Mat ink, double unit)
    {
        if (Cv2.CountNonZero(ink) == 0) return false;
        using var page = new Mat();
        using (var inverted = new Mat()) { Cv2.BitwiseNot(ink, inverted); Cv2.CvtColor(inverted, page, ColorConversionCodes.GRAY2BGR); }
        // One reading can lose the last letter, and then another text looks like the wanted one. The other readings show it.
        int right = 0, longer = 0;
        var seen = new List<string>();
        foreach (double scale in new[] { 2.0, 3, 4 })
            foreach (var view in new[] { region, page })
            {
                string text = string.Join(' ', read(view, scale / unit).SelectMany(l => l).OrderBy(w => w.Bounds.X).Select(w => w.Text));
                if (Matches(text)) right++;
                else if (Shape(text).StartsWith(_wanted, StringComparison.Ordinal)) longer++;
                seen.Add(text);
            }
        if (right > 2 * longer) return true;
        SessionLogger.Instance.Log("CRATE-SEARCH", $"Search field reads as: {string.Join(" | ", seen.Distinct())}");
        return false;
    }

    // The cursor is a thin line that is much higher than any letter. It blinks and spoils the letter in front of it.
    private static void RemoveCursor(Mat region, Mat ink, double unit)
    {
        using var line = new Mat();
        using (var high = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(1, (int)Math.Round(19 * unit)))) Cv2.MorphologyEx(ink, line, MorphTypes.Open, high);
        if (Cv2.CountNonZero(line) == 0) return;
        using (var around = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 5))) Cv2.Dilate(line, line, around);
        using var background = new Mat();
        Cv2.BitwiseNot(ink, background);
        region.SetTo(Cv2.Mean(region, background), line);
        ink.SetTo(Scalar.Black, line);
    }

    // What is left of a cursor can look like one more thin letter.
    internal bool Matches(string text) => Shape(text) is var shape && (shape == _wanted || shape == _wanted + "l");

    // Letters that look the same count as the same.
    private static string Shape(string text) => string.Concat(text.ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '|')
        .Select(c => c switch { 'i' or '1' or '|' => 'l', '0' => 'o', _ => c }));

    private static Mat Ink(Mat region)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(region, hsv, ColorConversionCodes.BGR2HSV);
        var ink = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, 140), new Scalar(180, 60, 255), ink);
        return ink;
    }

    public bool AsksToOpen(Mat frame)
    {
        using var prompt = CrateRewardReader.Prompt(frame);
        return CrateRewardReader.AsksToOpen(prompt, frame.Height, read);
    }

    public void Dispose() => _field?.Dispose();
}
