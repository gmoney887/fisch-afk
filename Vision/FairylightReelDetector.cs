using OpenCvSharp;

namespace FischMacroCS.Vision;

// The Fairylight Line hangs a string of coloured bulbs under an ordinary dark
// track. Its control bar runs from violet to sky blue with a cyan lower lip, and
// darkens in the middle while the fish is outside it. The fish marker is a slate
// capsule until a bulb lights it: then it glows gold, green or red, and so does
// the meter. The marker's straight sides stay sharp in every colour, so they
// identify it instead.
internal static class FairylightReelDetector
{
    /// <summary>Marker is null while an effect hides its sides; the bar is still where it says.</summary>
    internal readonly record struct Observation(Rect Body, Rect? Marker);

    // Strong hits shake the whole reel, so it is also looked for slightly higher and lower.
    private static readonly double[] Shakes = [0, .005, -.005, .01, -.01];

    /// <param name="active">The reel was just seen, so also look where a hit may have shaken it.</param>
    internal static Observation? Find(Mat crop, int offsetY, double height, bool active)
    {
        Observation? barOnly = null;
        foreach (double shake in active ? Shakes : Shakes[..1])
        {
            if (FindAt(crop, offsetY - (int)Math.Round(height * shake), height) is not { } reel) continue;
            if (reel.Marker.HasValue) return reel;
            barOnly ??= reel;
        }
        return barOnly;
    }

    private static Observation? FindAt(Mat crop, int offsetY, double height)
    {
        int Row(double share) => (int)Math.Round(height * share) - offsetY;
        int reach = (int)Math.Min(crop.Width / 2.0, height * .512);
        if (height < 200 || Row(.835) < 0 || Row(.887) > crop.Height || crop.Type() != MatType.CV_8UC3) return null;
        int left = crop.Width / 2 - reach, width = 2 * reach;

        // The lower part of the bar keeps its blue when the middle darkens.
        using var lower = new Mat(crop, new Rect(left, Row(.865), width, Row(.872) - Row(.865)));
        using var lip = new Mat(crop, new Rect(left, Row(.8745), width, Math.Max(2, Row(.878) - Row(.8745))));
        using var lowerHsv = new Mat();
        using var lipHsv = new Mat();
        Cv2.CvtColor(lower, lowerHsv, ColorConversionCodes.BGR2HSV);
        Cv2.CvtColor(lip, lipHsv, ColorConversionCodes.BGR2HSV);
        double[] blue = Columns(lowerHsv, new Scalar(94, 60, 145), new Scalar(119, 170, 255));
        double[] cyan = Columns(lipHsv, new Scalar(94, 90, 220), new Scalar(112, 190, 255));
        if (cyan.Count(v => v >= .5) < height * .05) return null;
        double[] dark = Columns(lowerHsv, new Scalar(0, 0, 0), new Scalar(179, 255, 125));

        // The marker, the arrow and a bursting bulb each cut the bar, but there
        // is only one bar, so join its pieces.
        double gap = height * .2;
        int least = Math.Max(3, (int)(height * .006));
        (int Left, int Right, int Solid)? body = null;
        int start = -1, last = -1, solid = 0, run = 0, empty = 0, slim = (int)(height * .016);
        for (int x = 0; x <= width; x++)
        {
            bool filled = x < width && Math.Max(blue[x], cyan[x]) >= .6;
            run = filled ? run + 1 : 0;
            // Empty track ends the bar; only an effect can lie across it.
            empty = x < width && !filled && dark[x] >= .8 ? empty + 1 : 0;
            if (start >= 0 && (x == width || empty > slim || x - last > gap))
            {
                if (body is not { } best || solid > best.Solid) body = (start, last + 1, solid);
                start = -1;
            }
            // A few blue columns are no piece of the bar.
            if (run < least) continue;
            if (start < 0) { start = x - run + 1; solid = run - 1; }
            else if (last < x - 1) solid += run - 1;
            last = x;
            solid++;
        }
        if (body is not { } found) return null;
        int length = found.Right - found.Left;
        if (length < height * .1 || length > height * .9 || found.Solid < length * .55) return null;
        if (cyan.Skip(found.Left).Take(length).Count(v => v >= .5) < length * .5) return null;
        // Blue scenery does not lie in a dark track.
        int track = (int)Math.Round(height * .507), middle = width / 2, outside = 0, covered = 0;
        for (int x = Math.Max(0, middle - track); x < Math.Min(width, middle + track); x++)
        {
            if (x >= found.Left - 2 && x < found.Right + 2) continue;
            outside++;
            if (dark[x] >= .5) covered++;
        }
        if (outside < height * .05 || covered < outside * .7) return null;

        int bodyTop = Row(.826), bodyBottom = Row(.878);
        Rect? marker = FindMarker(crop, left, width, Row, height) is { } sides
            ? new Rect(sides.Left, Row(.835), sides.Right - sides.Left, Row(.887) - Row(.835)) : null;
        return new(new Rect(left + found.Left, bodyTop, length, bodyBottom - bodyTop), marker);
    }

    /// <summary>
    /// Bulbs hang below the track in the order red, gold, green. Other rods have the
    /// same blue bar and slate marker, but not these.
    /// </summary>
    internal static bool HasLights(Mat crop, int offsetY, double height)
    {
        // Below the dark filament in the upper half of a bulb.
        int top = (int)Math.Round(height * .896) - offsetY, bottom = (int)Math.Round(height * .909) - offsetY;
        int reach = (int)Math.Min(crop.Width / 2.0, height * .5);
        if (top < 0 || bottom <= top || bottom > crop.Height || MeasureFill(crop, offsetY, height) is null) return false;
        using var band = new Mat(crop, new Rect(crop.Width / 2 - reach, top, 2 * reach, bottom - top));
        using var hsv = new Mat();
        Cv2.CvtColor(band, hsv, ColorConversionCodes.BGR2HSV);
        var bulbs = new List<(int X, int Colour)>();
        void Add(int colour, params double[][] masks)
        {
            int start = -1;
            for (int x = 0; x <= 2 * reach; x++)
            {
                bool on = x < 2 * reach && masks.Any(m => m[x] >= .6);
                if (on) { if (start < 0) start = x; continue; }
                if (start >= 0 && x - start >= height * .008 && x - start <= height * .026) bulbs.Add(((start + x) / 2, colour));
                start = -1;
            }
        }
        Add(0, Columns(hsv, new Scalar(0, 140, 50), new Scalar(6, 255, 255)), Columns(hsv, new Scalar(170, 140, 50), new Scalar(179, 255, 255)));
        Add(1, Columns(hsv, new Scalar(16, 140, 50), new Scalar(32, 255, 255)));
        Add(2, Columns(hsv, new Scalar(55, 140, 35), new Scalar(80, 255, 255)));
        bulbs.Sort();
        int inOrder = 0;
        for (int i = 1; i < bulbs.Count; i++)
            if (bulbs[i].X - bulbs[i - 1].X >= height * .08 && bulbs[i].Colour == (bulbs[i - 1].Colour + 1) % 3) inOrder++;
        return inOrder >= 2;
    }

    /// <summary>Length of the meter fill in viewport heights, white, lit by a bulb or on fire.</summary>
    internal static double? MeasureFill(Mat crop, int offsetY, double height)
    {
        int top = (int)Math.Round(height * .9255) - offsetY, bottom = (int)Math.Round(height * .932) - offsetY;
        int left = (int)Math.Round(crop.Width / 2.0 - height * .273), width = (int)(height * .546);
        if (height < 200 || top < 0 || bottom <= top || bottom > crop.Height || left < 0 || left + width > crop.Width) return null;
        using var strip = new Mat(crop, new Rect(left, top, width, bottom - top));
        using var hsv = new Mat();
        Cv2.CvtColor(strip, hsv, ColorConversionCodes.BGR2HSV);
        double[] bright = Columns(hsv, new Scalar(0, 0, 170), new Scalar(179, 255, 255));
        int end = 0, gap = Math.Max(2, (int)Math.Round(height * .004));
        for (int x = 0; x < width && x - end <= gap; x++)
            if (bright[x] >= .5) end = x + 1;
        return end >= height * .008 ? end / height : null;
    }

    // Two sharp vertical sides one marker width apart, which also stick out above
    // or below the bar. The ends of the bar and of the track do not do that.
    private static (int Left, int Right)? FindMarker(Mat crop, int left, int width, Func<double, int> row, double height)
    {
        // Compare across the thin pale outline around the marker.
        int step = Math.Max(1, (int)Math.Round(height * .003));
        double[] Sides(double from, double to)
        {
            int top = Math.Max(0, row(from)), bottom = Math.Min(crop.Height, row(to));
            using var a = new Mat(crop, new Rect(left, top, width - step, bottom - top));
            using var b = new Mat(crop, new Rect(left + step, top, width - step, bottom - top));
            using var difference = new Mat();
            Cv2.Absdiff(a, b, difference);
            using var flat = new Mat();
            Cv2.InRange(difference, new Scalar(0, 0, 0), new Scalar(20, 20, 20), flat);
            return Columns(flat).Select(v => 1 - v).ToArray();
        }
        double[] inside = Sides(.829, .872), below = Sides(.8795, .8875), above = Sides(.8125, .8235);
        double wanted = height * .0106, slack = Math.Max(1, height * .002);
        (int Left, int Right)? best = null;
        double bestScore = 0;
        for (int x = 0; x < inside.Length; x++)
        {
            if (inside[x] < .55) continue;
            for (int far = x + (int)Math.Ceiling(wanted - slack); far <= x + wanted + slack && far < inside.Length; far++)
            {
                double outer = Math.Max(Math.Min(below[x], below[far]), Math.Min(above[x], above[far]));
                if (inside[far] < .55 || outer < .6) continue;
                double score = inside[x] + inside[far] + outer;
                if (score <= bestScore) continue;
                bestScore = score;
                best = (left + x + step / 2, left + far + step / 2);
            }
        }
        return best;
    }

    private static double[] Columns(Mat hsv, Scalar low, Scalar high)
    {
        using var mask = new Mat();
        Cv2.InRange(hsv, low, high, mask);
        return Columns(mask);
    }

    // Share of each column that the mask covers.
    private static double[] Columns(Mat mask)
    {
        using var columns = new Mat();
        Cv2.Reduce(mask, columns, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_64F);
        columns.GetArray(out double[] shares);
        for (int x = 0; x < shares.Length; x++) shares[x] /= 255;
        return shares;
    }
}
