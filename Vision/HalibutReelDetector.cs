using OpenCvSharp;

namespace FischMacroCS.Vision;

// The Halibut Harpoon draws a dark indigo track in a gold frame, a paler violet
// control bar with a dark outline, and a black harpoon as the fish marker. A blue
// disc with a black "!" appears above the track where its harpoons will land.
// Everything is flat pixel art, so exact colours identify each part.
internal static class HalibutReelDetector
{
    /// <summary>
    /// Marker is null while an effect hides the harpoon; the bar is still where it says.
    /// Mark is the disc around the "!", when one is up.
    /// </summary>
    internal readonly record struct Observation(Rect Body, Rect? Marker, Rect? Mark);

    internal static unsafe Observation? Find(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .80) - offsetY);
        int bottom = Math.Min(crop.Height, (int)(height * .94) - offsetY);
        if (height < 200 || bottom - top < height * .04 || crop.Type() != MatType.CV_8UC3) return null;
        if (FindTrack(crop, top, bottom, height) is not { } track) return null;

        // Leave out the brighter waveform along the middle of the track.
        int inset = Math.Max(1, track.Height / 7);
        int upper = track.Top + track.Height * 2 / 5, lower = track.Bottom - track.Height * 2 / 5;
        var bar = new List<(int Left, int Right)>();
        var stems = new List<(int Left, int Right)>();
        var cut = new List<(int Left, int Right)>();
        var slashed = new List<(int Left, int Right)>();
        byte* data = (byte*)crop.Data;
        long stride = crop.Step();
        // The dark corners of the frame beyond the track ends resemble the marker.
        int reach = (int)Math.Min(crop.Width / 2.0, height * .505);
        for (int x = crop.Width / 2 - reach; x < crop.Width / 2 + reach; x++)
        {
            int rows = 0, violet = 0, black = 0, slash = 0;
            for (int y = track.Top + inset; y < track.Bottom - inset; y++)
            {
                byte* p = data + y * stride + x * 3;
                if (IsBlack(p)) black++;
                else if (IsSlash(p)) slash++;
                if (y >= upper && y < lower) continue;
                rows++;
                if (IsBar(p)) violet++;
            }
            if (violet >= rows * .7) Extend(bar, x, 1);
            if (black >= (track.Height - 2 * inset) * .85) Extend(stems, x, 1);
            else if (black >= (track.Height - 2 * inset) * .42) Extend(cut, x, 1);
            if (slash > 0 && black + slash >= (track.Height - 2 * inset) * .75) Extend(slashed, x, 1);
        }

        stems.RemoveAll(s => s.Right - s.Left < height * .004 || s.Right - s.Left > height * .012);
        if (stems.Count == 0)
        {
            // Light blue (Empyrean) and red (Peppermint) slashes go through the
            // middle of the harpoon. A steep one covers the shaft for half a second.
            slashed.RemoveAll(s => s.Right - s.Left < height * .004 || s.Right - s.Left > height * .016);
            stems = slashed;
        }
        if (stems.Count == 0)
        {
            // A red slash can cover about half of the shaft for a moment.
            cut.RemoveAll(s => s.Right - s.Left < height * .004 || s.Right - s.Left > height * .025);
            stems = cut;
        }

        // The marker, the arrows drawn on the bar and passing effects cut the
        // bar into pieces. There is only one bar, so join pieces with short gaps.
        bar.RemoveAll(b => b.Right - b.Left < height * .004);
        (int Left, int Right)? body = null;
        for (int i = 0; i < bar.Count; i++)
        {
            var (left, right) = bar[i];
            while (i + 1 < bar.Count && bar[i + 1].Left - right <= height * .05) right = bar[++i].Right;
            if (body is not { } best || right - left > best.Right - best.Left) body = (left, right);
        }
        if (body is not { } found || found.Right - found.Left < height * .07) return null;

        // The rounded ends and the dark outline lie just outside the flat fill.
        int edge = (int)Math.Round(height * .006);
        int barLeft = Math.Max(0, found.Left - edge), barRight = Math.Min(crop.Width, found.Right + edge);
        return new(new Rect(barLeft, track.Top, barRight - barLeft, track.Height),
            stems.Count == 1 ? new Rect(stems[0].Left, track.Top, stems[0].Right - stems[0].Left, track.Height) : null,
            FindMark(crop, track.Top, height));
    }

    /// <summary>Length of the blue meter fill in viewport heights, including the part an effect has set on fire.</summary>
    internal static unsafe double? MeasureFill(Mat crop, int offsetY, double height)
    {
        int top = Math.Max(0, (int)(height * .90) - offsetY), bottom = Math.Min(crop.Height, (int)(height * .96) - offsetY);
        int left = (int)Math.Round(crop.Width / 2.0 - height * .274), limit = Math.Min(crop.Width, left + (int)(height * .55));
        int origin = left + Math.Max(3, (int)Math.Round(height * .004));
        if (height < 200 || bottom <= top || left < 0 || origin >= limit || crop.Type() != MatType.CV_8UC3) return null;
        byte* data = (byte*)crop.Data;
        long stride = crop.Step();
        // Measure the rows at the origin: the crit effect throws light upward
        // from the leading end, never from here.
        int first = -1, last = -1;
        for (int y = top; y < bottom; y++)
        {
            if (!IsIndigo(data + y * stride + origin * 3)) { if (first >= 0) break; continue; }
            if (first < 0) first = y;
            last = y;
        }
        int thickness = last - first + 1;
        if (first < 0 || thickness < height * .006 || thickness > height * .018) return null;
        // The rest of the meter is opaque black. Fire turns the leading end orange.
        int end = origin;
        for (int x = origin; x < limit; x++)
        {
            int filled = 0;
            for (int y = first; y <= last; y++)
            {
                byte* p = data + y * stride + x * 3;
                if (p[0] >= 60 || p[1] >= 60 || p[2] >= 60) filled++;
            }
            if (filled * 2 < thickness) break;
            end = x;
        }
        return (end - left + 1) / height;
    }

    // The track interior is a run of rows that are mostly indigo (track, bar and
    // waveform alike) across the full track width, with the gold frame above it.
    private static unsafe (int Top, int Bottom, int Height)? FindTrack(Mat crop, int top, int bottom, double height)
    {
        byte* data = (byte*)crop.Data;
        long stride = crop.Step();
        int half = (int)Math.Min(crop.Width / 2.0, height * .48), x0 = crop.Width / 2 - half, x1 = crop.Width / 2 + half;
        int samples = 0;
        for (int x = x0; x < x1; x += 4) samples++;
        int start = -1;
        (int Top, int Bottom, int Height)? best = null;
        for (int y = top; y <= bottom; y++)
        {
            int hits = 0;
            if (y < bottom)
            {
                byte* row = data + y * stride;
                for (int x = x0; x < x1; x += 4)
                    if (IsIndigo(row + x * 3)) hits++;
            }
            if (hits >= samples * .6) { if (start < 0) start = y; continue; }
            if (start >= 0 && y - start >= height * .025 && y - start <= height * .045 && HasGoldFrame(start))
                best = (start, y, y - start);
            start = -1;
        }
        return best;

        bool HasGoldFrame(int trackTop)
        {
            for (int y = Math.Max(0, trackTop - (int)(height * .022)); y < trackTop; y++)
            {
                int gold = 0;
                byte* row = data + y * stride;
                for (int x = x0; x < x1; x += 4)
                {
                    byte* p = row + x * 3;
                    if (p[2] > 140 && p[1] > 95 && p[1] < p[2] - 20 && p[0] < p[1] - 30) gold++;
                }
                if (gold >= samples * .5) return true;
            }
            return false;
        }
    }

    // The disc hovers just above the frame and pulses between dark and bright
    // blue. The night sky and sea behind it are far less saturated.
    private static Rect? FindMark(Mat crop, int trackTop, double height)
    {
        int top = Math.Max(0, trackTop - (int)(height * .105)), bottom = trackTop - (int)(height * .012);
        if (bottom - top < height * .05) return null;
        using var area = crop.RowRange(top, bottom);
        using var hsv = new Mat();
        using var blue = new Mat();
        Cv2.CvtColor(area, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(108, 145, 80), new Scalar(126, 255, 255), blue);
        Cv2.FindContours(blue, out Point[][] shapes, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        Rect? best = null;
        double bestScore = 0;
        foreach (var shape in shapes)
        {
            var r = Cv2.BoundingRect(shape);
            if (r.Width < height * .042 || r.Width > height * .068 || r.Height < height * .042 || r.Height > height * .068) continue;
            double round = Cv2.ContourArea(shape) / (r.Width * (double)r.Height);
            if (round is < .68 or > .88) continue;
            // The black "!" fills most of the narrow middle of the upper half.
            int w = Math.Max(1, r.Width / 14);
            using var stem = new Mat(blue, new Rect(r.X + r.Width / 2 - w / 2, r.Y + r.Height / 4, w, Math.Max(1, r.Height / 4)));
            if (Cv2.CountNonZero(stem) > stem.Total() * .3 || round <= bestScore) continue;
            bestScore = round;
            best = r with { Y = r.Y + top };
        }
        return best;
    }

    private static void Extend(List<(int Left, int Right)> runs, int x, int gap)
    {
        if (runs.Count > 0 && x - runs[^1].Right <= gap) runs[^1] = (runs[^1].Left, x + 1);
        else runs.Add((x, x + 1));
    }

    private static unsafe bool IsBar(byte* p) => p[0] is >= 142 and <= 182 && p[1] is >= 60 and <= 92 && p[2] is >= 70 and <= 104;
    private static unsafe bool IsBlack(byte* p) => p[0] < 45 && p[1] < 45 && p[2] < 45 &&
        Math.Max(p[0], Math.Max(p[1], p[2])) - Math.Min(p[0], Math.Min(p[1], p[2])) < 15;
    // Track, bar and waveform are violet: their green never reaches their red by this much.
    // Light blue or pure red; both darken as they fade.
    private static unsafe bool IsSlash(byte* p) => p[1] >= p[2] + 12 && p[1] * 2 >= p[0] && p[0] >= 60 ||
        p[2] >= 90 && p[2] >= p[0] * 2 && p[2] >= p[1] * 3;
    private static unsafe bool IsIndigo(byte* p) => p[0] > 90 && p[0] > p[1] * 1.8 && p[0] > p[2] * 1.7;
}
