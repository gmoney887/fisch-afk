using OpenCvSharp;

namespace FischMacroCS.Vision;

// The Fallen Divinity draws its reel larger than other rods and above the usual
// place. In the angel form the control bar is a pale capsule in a thick gold rim
// on a white rail, in the devil form a grey capsule in a thick black rim on a
// dark purple rail. The marker is a thin sword in both. The white progress meter
// lies below the area other rods need.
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
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        return FindAngel(band, hsv, top, height) ?? FindDevil(hsv, top, height);
    }

    private static Observation? FindAngel(Mat band, Mat hsv, int top, double height)
    {
        using var gold = new Mat();
        Cv2.InRange(hsv, new Scalar(20, 100, 215), new Scalar(33, 255, 255), gold);
        if (FindRims(gold, height, .02) is not { } rims) return null;

        // The sword's silver core crosses the whole rail and is one exact color.
        int center = Center(rims), half = (int)Math.Round(height * .024);
        if (center - half < 0 || center + half > band.Height) return null;
        using var rail = band.RowRange(center - half, center + half);
        var sword = FindSword(rail, height);
        return FindBar(gold, rims, sword, height) is { } bar ? Observe(bar, rims, sword, top) : null;
    }

    private static Observation? FindDevil(Mat hsv, int top, double height)
    {
        using var black = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, 0), new Scalar(179, 255, 12), black);
        // The rail has black veins too. A wider bridge would join them to the rim.
        if (FindRims(black, height, .013) is not { } rims) return null;
        var sword = FindDevilSword(hsv, rims, height);
        if (FindBar(black, rims, sword, height) is not { } bar) return null;

        // Unlike the purple rail, the inside of the bar has almost no color.
        int center = Center(rims), half = (int)Math.Round(height * .012), rim = (int)Math.Round(height * .012);
        using var inside = new Mat(hsv, new Rect(bar.Left + rim, center - half, bar.Right - bar.Left - rim * 2, half * 2));
        using var grey = new Mat();
        Cv2.InRange(inside, new Scalar(0, 0, 60), new Scalar(179, 42, 135), grey);
        return Cv2.CountNonZero(grey) >= inside.Width * inside.Height * .6 ? Observe(bar, rims, sword, top) : null;
    }

    private static int Center(((int Start, int End) Upper, (int Start, int End) Lower) rims)
        => (rims.Upper.Start + rims.Upper.End + rims.Lower.Start + rims.Lower.End) / 4;

    private static Observation Observe((int Left, int Right) bar, ((int Start, int End) Upper, (int Start, int End) Lower) rims, (int Start, int End)? sword, int top)
    {
        int bodyTop = top + rims.Upper.Start, bodyHeight = rims.Lower.End - rims.Upper.Start;
        return new(new Rect(bar.Left, bodyTop, bar.Right - bar.Left, bodyHeight),
            sword is { } seen ? new Rect(seen.Start, bodyTop, seen.End - seen.Start, bodyHeight) : null);
    }

    private static (int Left, int Right)? FindBar(Mat rimColor, ((int Start, int End) Upper, (int Start, int End) Lower) rims, (int Start, int End)? sword, double height)
    {
        // The rounded ends cross the center line in one solid color. The
        // ornaments on the rail are slanted there, so they never fill a column.
        int center = Center(rims), half = (int)Math.Round(height * .012);
        if (center - half < 0 || center + half > rimColor.Height) return null;
        using var middle = rimColor.RowRange(center - half, center + half);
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
        return bar;

        int[] Rim((int Start, int End) rows)
        {
            using var part = rimColor.RowRange(rows.Start, rows.End);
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
            // A steep or upright slash can hide the core completely. It crosses
            // the sword at half height.
            if (swords.Count == 0)
            {
                int half = Math.Max(1, (int)Math.Round(height * .002));
                using var middle = hsv.RowRange(rail.Height / 2 - half, rail.Height / 2 + half);
                int[] crossing = ReelColumns.Count(middle, new Scalar(98, 110, 200), new Scalar(110, 255, 255));
                swords = Runs(crossing.Length, x => crossing[x] == half * 2);
            }
        }
        return swords.Count == 1 && swords[0].End - swords[0].Start <= height * .012 ? swords[0] : null;
    }

    // The devil's sword has the purple grey of the rail's highlights. It is the
    // only bright line that crosses the rail and both of its dark edges. A slash
    // over it is bright as well and leaves it whole.
    private static (int Start, int End)? FindDevilSword(Mat hsv, ((int Start, int End) Upper, (int Start, int End) Lower) rims, double height)
    {
        using var bright = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, 85), new Scalar(179, 255, 255), bright);
        using var rail = bright.RowRange(rims.Upper.Start, rims.Lower.End);
        using var upper = bright.RowRange(rims.Upper.Start, rims.Upper.End);
        using var lower = bright.RowRange(rims.Lower.Start, rims.Lower.End);
        int[] across = Columns(rail), above = Columns(upper), below = Columns(lower);
        var swords = Runs(across.Length, x => across[x] >= rail.Height * .85 && above[x] >= upper.Height * .8 && below[x] >= lower.Height * .8);
        return swords.Count == 1 && swords[0].End - swords[0].Start <= height * .012 ? swords[0] : null;
    }

    /// <summary>Length of the meter fill in viewport heights.</summary>
    internal static double? MeasureFill(Mat crop, int offsetY, double height)
    {
        // The devil's meter lies a little above the angel's.
        int top = (int)(height * .935) - offsetY, bottom = Math.Min(crop.Height, (int)(height * Bottom) - offsetY);
        int left = (int)Math.Round(crop.Width / 2.0 - height * .286), right = Math.Min(crop.Width, (int)Math.Round(crop.Width / 2.0 + height * .287));
        if (height < 200 || top < 0 || left < 0 || bottom - top < height * .015 || crop.Type() != MatType.CV_8UC3) return null;
        using var strip = new Mat(crop, new Rect(left, top, right - left, bottom - top));
        using var hsv = new Mat();
        using var white = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 0, 244), new Scalar(179, 12, 255), white);
        // Fire colors the fill from its tip, and a short one as far as its left end.
        using var burning = new Mat();
        Cv2.InRange(hsv, new Scalar(0, 0, 244), new Scalar(18, 255, 255), burning);
        Cv2.BitwiseOr(white, burning, white);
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
        int needed = ((blocks[0].End - blocks[0].Start) * 3 + 3) / 4, end = 0, gap = (int)Math.Round(height * .02);
        for (int x = 0; x < filled.Length && x - end <= gap; x++)
            if (filled[x] >= needed) end = x + 1;
        return end / height;
    }

    // The straight parts of the rim are the only long level lines of its color here.
    private static ((int Start, int End) Upper, (int Start, int End) Lower)? FindRims(Mat color, double height, double bridged)
    {
        // Most frames show no reel of this rod and end here.
        if (Rows(color).Count(n => n >= height * .06) < 2) return null;
        using var lines = new Mat();
        using var bridge = Cv2.GetStructuringElement(MorphShapes.Rect, new Size((int)(height * bridged) | 1, 1));
        using var level = Cv2.GetStructuringElement(MorphShapes.Rect, new Size((int)(height * .06) | 1, 1));
        Cv2.MorphologyEx(color, lines, MorphTypes.Close, bridge);
        Cv2.MorphologyEx(lines, lines, MorphTypes.Open, level);
        // Leave out the large ornaments at both ends of the rail.
        int reach = Math.Min(color.Width / 2, (int)(height * .47));
        using var inner = lines.ColRange(color.Width / 2 - reach, color.Width / 2 + reach);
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
