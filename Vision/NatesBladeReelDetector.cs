using OpenCvSharp;

namespace FischMacroCS.Vision;

// Nate's Blade draws a flat red control bar in a near-black red track. A fish on
// fire, or a slash across it, hides the outline of its gold fish and breaks the
// edges of the bar and the meter. The flat colours of bar and track still tell
// where both are, and the fish stays the brightest thing between them.
internal static class NatesBladeReelDetector
{
    /// <summary>Marker is null when nothing in the track is bright enough to be the fish.</summary>
    internal readonly record struct Observation(Rect Body, Rect? Marker, bool Meter);

    internal static Observation? Find(Mat crop, int offsetY, double height)
    {
        int Row(double share) => (int)Math.Round(height * share) - offsetY;
        int half = (int)(height * .505), left = crop.Width / 2 - half, width = 2 * half;
        if (height < 200 || left < 0 || Row(.835) < 0 || Row(.87) > crop.Height || crop.Type() != MatType.CV_8UC3) return null;
        using var track = new Mat(crop, new Rect(left, Row(.835), width, Row(.87) - Row(.835)));
        double[] red = Columns(track, new Scalar(28, 28, 166), new Scalar(52, 52, 194));
        double[] dark = Columns(track, new Scalar(0, 0, 30), new Scalar(14, 14, 140));

        double gap = height * .2;
        int least = Math.Max(3, (int)(height * .006));
        (int Left, int Right, int Solid)? body = null;
        int start = -1, last = -1, solid = 0, run = 0, empty = 0;
        for (int x = 0; x <= width; x++)
        {
            if (x < width && dark[x] >= .8) empty++;
            run = x < width && red[x] >= .8 ? run + 1 : 0;
            // Empty track ends the bar at once; only an effect can lie across it.
            bool ended = x < width && last >= 0 && dark[x] >= .8 && x - last > least;
            if (start >= 0 && (x == width || ended || x - last > gap))
            {
                if (body is not { } best || solid > best.Solid) body = (start, last + 1, solid);
                start = -1;
            }
            if (run < least) continue;
            if (start < 0) { start = x - run + 1; solid = run - 1; }
            else if (last < x - 1) solid += run - 1;
            last = x;
            solid++;
        }
        if (body is not { } found) return null;
        int length = found.Right - found.Left;
        // Bar and empty track together account for nearly the whole rail.
        if (length < height * .1 || found.Solid < length * .45 || found.Solid + empty < width * .6) return null;

        // The fish is gold, and pale yellow or white where it burns. The fire around it is orange.
        double[] gold = Columns(track, new Scalar(0, 165, 235), new Scalar(255, 255, 255));
        double[] pale = Columns(track, new Scalar(0, 200, 235), new Scalar(255, 255, 255));
        for (int x = 0; x < width; x++) gold[x] += pale[x];
        int size = Math.Max(3, (int)Math.Round(height * .03));
        double sum = 0, most = 0;
        int at = -1, ties = 0;
        for (int x = 0; x < width; x++)
        {
            sum += gold[x];
            if (x >= size) sum -= gold[x - size];
            if (x < size - 1) continue;
            if (sum > most + 1e-6) { most = sum; at = x - size + 1; ties = 0; }
            else if (at >= 0 && Math.Abs(sum - most) <= 1e-6 && x - size + 1 == at + ties + 1) ties++;
        }
        Rect? marker = most >= size * .4
            ? new Rect(left + at + ties / 2, Row(.8355), size, Row(.87) - Row(.8355)) : null;
        return new(new Rect(left + found.Left, Row(.826), length, Row(.878) - Row(.826)), marker, HasMeter(crop, offsetY, height));
    }

    private static bool HasMeter(Mat crop, int offsetY, double height)
    {
        int top = (int)Math.Round(height * .9255) - offsetY, bottom = (int)Math.Round(height * .932) - offsetY;
        int left = (int)Math.Round(crop.Width / 2.0 - height * .27), width = (int)(height * .54);
        if (top < 0 || bottom <= top || bottom > crop.Height || left < 0 || left + width > crop.Width) return false;
        using var strip = new Mat(crop, new Rect(left, top, width, bottom - top));
        double[] red = Columns(strip, new Scalar(0, 0, 30), new Scalar(30, 30, 180));
        return red.Count(v => v >= .7) >= width * .5;
    }

    // Share of each column within a colour range.
    private static double[] Columns(Mat area, Scalar low, Scalar high)
    {
        using var mask = new Mat();
        using var columns = new Mat();
        Cv2.InRange(area, low, high, mask);
        Cv2.Reduce(mask, columns, ReduceDimension.Row, ReduceTypes.Avg, MatType.CV_64F);
        columns.GetArray(out double[] shares);
        for (int x = 0; x < shares.Length; x++) shares[x] /= 255;
        return shares;
    }
}
