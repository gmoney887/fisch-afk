using OpenCvSharp;

namespace FischMacroCS.Vision;

// The Fallen Divinity's angel form draws its reel larger than other rods and
// above the usual place, over white and gold wings. The control bar is a pale
// capsule in a thick gold rim on a white rail, the marker a thin silver sword.
// Its white progress meter lies below the area other rods need.
internal static class FallenDivinityReelDetector
{
    /// <summary>How far down the meter reaches, as a share of the viewport height.</summary>
    internal const double Bottom = .982;

    /// <summary>Marker is null while an effect hides the sword.</summary>
    internal readonly record struct Observation(Rect Body, Rect? Marker);

    internal static Observation? Find(Mat crop, int offsetY, double height)
    {
        if (height < 200 || crop.Type() != MatType.CV_8UC3) return null;
        int top = Math.Max(0, (int)(height * .775) - offsetY), bottom = Math.Min(crop.Height, (int)(height * .925) - offsetY);
        if (bottom - top < height * .08) return null;
        using var band = crop.RowRange(top, bottom);
        using var hsv = new Mat();
        using var gold = new Mat();
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(20, 100, 215), new Scalar(33, 255, 255), gold);
        if (FindRims(gold, height) is not { } rims) return null;

        // The sword's silver core crosses the whole rail and is one exact color.
        int center = (rims.Upper.Start + rims.Upper.End + rims.Lower.Start + rims.Lower.End) / 4;
        int half = (int)Math.Round(height * .024);
        if (center - half < 0 || center + half > band.Height) return null;
        using var rail = band.RowRange(center - half, center + half);
        var sword = FindSword(rail, height);

        // The rounded ends cross the center line as solid gold. The spirals on
        // the rail are slanted there, so they never fill a column.
        half = (int)Math.Round(height * .012);
        using var middle = gold.RowRange(center - half, center + half);
        int[] solid = Columns(middle), upper = Rim(rims.Upper), lower = Rim(rims.Lower);
        var ends = Runs(solid.Length, x => solid[x] >= half * 2 * .9);
        ends.RemoveAll(e => e.End - e.Start < height * .003);
        (int Left, int Right)? bar = null;
        for (int i = 0; i < ends.Count; i++)
            for (int j = i + 1; j < ends.Count; j++) Offer(ends[i].Start, ends[j].End);
        // The sword can hide one end of the bar, which then lies behind it.
        if (bar is null && sword is { } cover)
            foreach (var end in ends)
                Offer(Math.Min(end.Start, (cover.Start + cover.End) / 2), Math.Max(end.End, (cover.Start + cover.End) / 2));
        if (bar is not { } found) return null;

        int bodyTop = top + rims.Upper.Start, bodyBottom = top + rims.Lower.End;
        return new(new Rect(found.Left, bodyTop, found.Right - found.Left, bodyBottom - bodyTop),
            sword is { } seen ? new Rect(seen.Start, bodyTop, seen.End - seen.Start, bodyBottom - bodyTop) : null);

        int[] Rim((int Start, int End) rows)
        {
            using var part = gold.RowRange(rows.Start, rows.End);
            return Columns(part);
        }

        void Offer(int left, int right)
        {
            int width = right - left;
            if (width < height * .07 || width > height * 1.08 || width <= (bar is { } best ? best.Right - best.Left : 0)) return;
            // An effect can cover part of the rims.
            int rimmed = Enumerable.Range(left, width).Count(x => upper[x] > 0 && lower[x] > 0);
            if (rimmed >= width * .75) bar = (left, right);
        }
    }

    // The Empyrean enchant draws a light blue slash through the middle of the
    // sword for half a second. The steeper it is, the more of the core it hides.
    private static (int Start, int End)? FindSword(Mat rail, double height)
    {
        int[] silver = ReelColumns.Count(rail, new Scalar(186, 146, 136), new Scalar(216, 182, 172));
        var swords = Runs(silver.Length, x => silver[x] >= rail.Height * .7);
        if (swords.Count == 0)
        {
            using var hsv = new Mat();
            Cv2.CvtColor(rail, hsv, ColorConversionCodes.BGR2HSV);
            int[] slash = ReelColumns.Count(hsv, new Scalar(98, 110, 200), new Scalar(110, 255, 255));
            swords = Runs(silver.Length, x => silver[x] >= rail.Height * .2 && silver[x] + slash[x] >= rail.Height * .7);
            // An upright slash hides the core completely and lies right on it.
            if (swords.Count == 0) swords = Runs(slash.Length, x => slash[x] >= rail.Height * .9);
        }
        return swords.Count == 1 && swords[0].End - swords[0].Start <= height * .012 ? swords[0] : null;
    }

    /// <summary>Length of the meter fill in viewport heights.</summary>
    internal static double? MeasureFill(Mat crop, int offsetY, double height)
    {
        int top = (int)(height * .95) - offsetY, bottom = Math.Min(crop.Height, (int)(height * Bottom) - offsetY);
        int left = (int)Math.Round(crop.Width / 2.0 - height * .286), right = Math.Min(crop.Width, (int)Math.Round(crop.Width / 2.0 + height * .287));
        if (height < 200 || top < 0 || left < 0 || bottom - top < height * .015 || crop.Type() != MatType.CV_8UC3) return null;
        using var strip = new Mat(crop, new Rect(left, top, right - left, bottom - top));
        using var hsv = new Mat();
        using var white = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 0, 244), new Scalar(179, 12, 255), white);
        // The fill is a solid block at the left end. White scenery is not that thin.
        int from = Math.Max(1, (int)Math.Round(height * .004)), length = Math.Max(4, (int)Math.Round(height * .016));
        using var origin = white.ColRange(from, from + length);
        int[] rows = Rows(origin);
        var blocks = Runs(rows.Length, y => rows[y] >= length * .9);
        blocks.RemoveAll(b => b.End - b.Start < height * .008 || b.End - b.Start > height * .016);
        if (blocks.Count != 1) return null;
        // Fire, sparks and slashes tint the rest of the fill, but its empty part stays dark.
        using var bright = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, 170), new Scalar(179, 255, 255), bright);
        using var fill = bright.RowRange(blocks[0].Start, blocks[0].End);
        int[] filled = Columns(fill);
        int needed = (blocks[0].End - blocks[0].Start) * 3 / 4, end = 0, gap = (int)Math.Round(height * .02);
        for (int x = 0; x < filled.Length && x - end <= gap; x++)
            if (filled[x] >= needed) end = x + 1;
        return end / height;
    }

    // The straight parts of the rim are the only long level gold lines here.
    private static ((int Start, int End) Upper, (int Start, int End) Lower)? FindRims(Mat gold, double height)
    {
        using var lines = new Mat();
        using var bridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size((int)(height * .02) | 1, 1));
        using var level = Cv2.GetStructuringElement(MorphShapes.Rect, new Size((int)(height * .06) | 1, 1));
        Cv2.MorphologyEx(gold, lines, MorphTypes.Close, bridge);
        Cv2.MorphologyEx(lines, lines, MorphTypes.Open, level);
        // Leave out the large gold ornaments at both ends of the rail.
        int reach = Math.Min(gold.Width / 2, (int)(height * .47));
        using var inner = lines.ColRange(gold.Width / 2 - reach, gold.Width / 2 + reach);
        int[] rows = Rows(inner);
        var rims = Runs(rows.Length, y => rows[y] >= height * .06);
        rims.RemoveAll(r => r.End - r.Start < height * .003 || r.End - r.Start > height * .02);
        for (int i = 0; i < rims.Count; i++)
            for (int j = i + 1; j < rims.Count; j++)
            {
                double apart = (rims[j].Start + rims[j].End - rims[i].Start - rims[i].End) / 2.0;
                if (apart >= height * .044 && apart <= height * .06) return (rims[i], rims[j]);
            }
        return null;
    }

    private static List<(int Start, int End)> Runs(int length, Func<int, bool> covered)
    {
        var runs = new List<(int Start, int End)>();
        for (int i = 0; i < length; i++)
        {
            if (!covered(i)) continue;
            if (runs.Count > 0 && runs[^1].End == i) runs[^1] = (runs[^1].Start, i + 1);
            else runs.Add((i, i + 1));
        }
        return runs;
    }

    private static int[] Columns(Mat mask) => Sums(mask, ReduceDimension.Row);
    private static int[] Rows(Mat mask) => Sums(mask, ReduceDimension.Column);

    private static int[] Sums(Mat mask, ReduceDimension dimension)
    {
        using var sums = new Mat();
        Cv2.Reduce(mask, sums, dimension, ReduceTypes.Sum, MatType.CV_32S);
        sums.GetArray(out int[] counts);
        for (int i = 0; i < counts.Length; i++) counts[i] /= 255;
        return counts;
    }
}
