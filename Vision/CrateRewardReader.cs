using System.Text.RegularExpressions;
using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>Reads the "Open xN [Crate]?" prompt and the "Opened ... Crate" notification with its item lines.</summary>
internal static partial class CrateRewardReader
{
    /// <param name="Certain">False when a bait shows no readable amount, so that it is counted as one.</param>
    public sealed record Item(string Name, int Count, bool Certain = true);

    // Positions are in viewport heights: the prompt is centered, the notification hangs on the right edge
    // and grows upwards, so its newest entry is always the lowest one.
    public static Mat Prompt(Mat frame) => Crop(frame, frame.Width / 2.0 / frame.Height - .25, .42, .50, .05);
    public static Mat Notification(Mat frame) => Crop(frame, frame.Width / (double)frame.Height - .45, .40, .45, .40);

    private static Mat Crop(Mat frame, double left, double top, double width, double height)
    {
        var bounds = new Rect((int)(left * frame.Height), (int)(top * frame.Height), (int)(width * frame.Height), (int)(height * frame.Height));
        using var region = new Mat(frame, bounds & new Rect(0, 0, frame.Width, frame.Height));
        return region.Clone();
    }

    /// <summary>The crate type and how many of it the dialog is about to open.</summary>
    public static (string Crate, int Count)? ReadPrompt(Mat prompt, int viewportHeight, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        foreach (double scale in new[] { 2.0, 3.0 })
            foreach (var line in read(prompt, scale * 1369 / viewportHeight))
            {
                var match = PromptText().Match(string.Join(' ', line.Select(w => w.Text)));
                if (match.Success && Number(match.Groups[1].Value) is { } count) return (Tidy(match.Groups[2].Value), count);
            }
        return null;
    }

    /// <summary>
    /// The items of the newest notification, or null when it is not readable. Empty means that the
    /// notification names a crate without listing an item, as cosmetic crates do.
    /// </summary>
    public static List<Item>? ReadNewest(Mat region, int viewportHeight, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        double unit = viewportHeight / 1369.0;
        var readings = new List<List<(string Name, int? Count, Rect Row)>>();
        foreach (var (prepare, scale) in Views)
        {
            using var view = prepare(region, unit);
            if (Items(read(view, scale / unit), region.Width, unit) is { } items) readings.Add(items);
            // Two views that agree completely are enough.
            if (readings.Count > 1 && readings.GroupBy(r => string.Join('\n', r.Select(i => (i.Name, i.Count)))).Any(g => g.Count() > 1)) break;
        }
        if (readings.Count == 0) return null;
        int lines = MostCommon(readings.Select(r => r.Count));
        readings.RemoveAll(r => r.Count != lines);
        return Enumerable.Range(0, lines).Select(i =>
        {
            string name = MostCommon(readings.Select(r => r[i].Name));
            // The amount is a small separate word that is sometimes lost, but never invented.
            var counts = readings.Select(r => r[i].Count).OfType<int>().ToArray();
            if (counts.Length > 0) return new Item(name, MostCommon(counts));
            // Fish are listed without an amount. Bait always has one, so look closer.
            if (!name.EndsWith("(Bait)", StringComparison.Ordinal)) return new Item(name, 1);
            int? amount = Amount(region, readings[0][i].Row, unit, read);
            return new Item(name, amount ?? 1, amount != null);
        }).ToList();
    }

    // Reads one row on its own, enlarged and with a clear margin.
    private static int? Amount(Mat region, Rect row, double unit, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        int reach = (int)(60 * unit), margin = (int)Math.Ceiling(4 * unit);
        var strip = new Rect(row.X - reach, row.Y - margin, row.Width + reach + margin, row.Height + 2 * margin) & new Rect(0, 0, region.Width, region.Height);
        using var close = new Mat(region, strip);
        foreach (var (prepare, scale) in CloseViews)
        {
            using var view = prepare(close, unit);
            using var padded = new Mat();
            int border = (int)Math.Ceiling(12 * unit);
            Cv2.CopyMakeBorder(view, padded, border, border, border, border, BorderTypes.Replicate);
            string text = string.Join(' ', read(padded, scale / unit).SelectMany(l => l).OrderBy(w => w.Bounds.X).Select(w => w.Text));
            var match = CountText().Match(text);
            if (match.Success && Number(match.Groups[1].Value) is { } count) return count;
        }
        return null;
    }

    private static readonly (Func<Mat, double, Mat> Prepare, double Scale)[] CloseViews =
        [(Dark, 3), (Thin, 3), (Dark, 4), (Thin, 4), ((m, _) => m.Clone(), 4), (Thin, 2)];

    private static readonly (Func<Mat, double, Mat> Prepare, double Scale)[] Views =
        [(Dark, 2), (Dark, 3), ((m, _) => m.Clone(), 3), (Thin, 2), (Thin, 3)];

    private static Mat Brightest(Mat image)
    {
        var channels = Cv2.Split(image);
        var brightest = channels[0].Clone();
        foreach (var channel in channels) { Cv2.Max(brightest, channel, brightest); channel.Dispose(); }
        return brightest;
    }

    // Lettering of any color as black on white, for the usual dark surroundings.
    private static Mat Dark(Mat image, double unit)
    {
        using var brightest = Brightest(image);
        return Page(brightest, 110);
    }

    // Only strokes brighter than their surroundings, for bright scenery behind the text.
    private static Mat Thin(Mat image, double unit)
    {
        using var brightest = Brightest(image);
        int size = 2 * Math.Max(2, (int)Math.Round(4 * unit)) + 1;
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(size, size));
        Cv2.MorphologyEx(brightest, brightest, MorphTypes.TopHat, kernel);
        return Page(brightest, 45);
    }

    private static Mat Page(Mat brightness, double threshold)
    {
        var page = new Mat();
        Cv2.Threshold(brightness, brightness, threshold - 1, 255, ThresholdTypes.BinaryInv);
        Cv2.CvtColor(brightness, page, ColorConversionCodes.GRAY2BGR);
        return page;
    }

    private static List<(string Name, int? Count, Rect Row)>? Items(AppraisalTextReader.Word[][] lines, int width, double unit)
    {
        // Recognition can split one row where the gap is wide. Join those parts again.
        var rows = new List<(string Text, Rect Bounds)>();
        foreach (var line in lines.Where(l => l.Length > 0)
            .Select(l => (Text: string.Join(' ', l.Select(w => w.Text)), Bounds: l.Select(w => w.Bounds).Aggregate((a, b) => a | b)))
            .OrderBy(l => l.Bounds.X))
        {
            int same = rows.FindIndex(r => Math.Abs(Middle(r.Bounds) - Middle(line.Bounds)) < 8 * unit && line.Bounds.X - r.Bounds.Right < 40 * unit);
            if (same < 0) rows.Add(line);
            else rows[same] = (rows[same].Text + " " + line.Text, rows[same].Bounds | line.Bounds);
        }
        var items = new List<(string, int?, Rect)>();
        double? below = null;
        foreach (var (text, bounds) in rows.Where(r => width - r.Bounds.Right < 50 * unit || r.Text.StartsWith("Opened", StringComparison.Ordinal)).OrderByDescending(r => Middle(r.Bounds)))
        {
            if (below - Middle(bounds) > 40 * unit) return null; // Not part of the same notification.
            below = Middle(bounds);
            var money = MoneyText().Match(text);
            var counted = CountText().Match(text);
            if (money.Success && Number(money.Groups[1].Value) is { } amount) items.Add(("C$", amount, bounds));
            else if (counted.Success && Number(counted.Groups[1].Value) is { } count) items.Add((Tidy(counted.Groups[2].Value), count, bounds));
            else if (HeadingText().IsMatch(NotLetters().Replace(text, ""))) { items.Reverse(); return items; }
            else if (Tidy(text) is { Length: > 2 } name) items.Add((name, null, bounds));
            else return null;
        }
        return null; // Without its "Opened ... Crate" heading this is some other text.
    }

    private static int Middle(Rect r) => r.Y + r.Height / 2;

    private static T MostCommon<T>(IEnumerable<T> values) where T : notnull =>
        values.GroupBy(v => v).OrderByDescending(g => g.Count()).First().Key; // Stable: ties go to the first view.

    private static string Tidy(string text)
    {
        text = Spaces().Replace(text, " ").Trim(' ', '.', ',', '-', '\'', '•', ':', ';', '|');
        return BaitText().Replace(text, " (Bait)");
    }

    // Digits that the italic game font makes look like letters.
    private static int? Number(string text) => int.TryParse(string.Concat(text.Where(c => c is not (',' or '.')).Select(c => c switch
    { 'G' or 'b' => '6', 'O' or 'o' => '0', 'l' or 'I' or 'i' => '1', 'S' or 's' => '5', 'B' => '8', 'Z' or 'z' => '2', _ => c })),
        System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value) && value > 0 ? value : null;

    [GeneratedRegex(@"[x×]\s*([\dGbOolIiSsBZz.,]+)\s*[\[\(\{fI1l|]?\s*(\w.*?Crate)", RegexOptions.IgnoreCase)] private static partial Regex PromptText();
    [GeneratedRegex(@"^\W*[xX×]\s*([\dGbOolISsBZz.,]+)\s+(.*\w.*)$")] private static partial Regex CountText();
    [GeneratedRegex(@"^\W*([\d.,]+)\s*C\s*[$S5]\W*$")] private static partial Regex MoneyText();
    [GeneratedRegex(@"(Crate|Crae|Crat)$|^Opened|^ate$", RegexOptions.IgnoreCase)] private static partial Regex HeadingText();
    [GeneratedRegex(@"[^A-Za-z]")] private static partial Regex NotLetters();
    [GeneratedRegex(@"\s*[\(\[{]?\s*Ba[il1I]t\s*[\)\]}]?$")] private static partial Regex BaitText();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
