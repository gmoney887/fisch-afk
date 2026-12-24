using OpenCvSharp;
using System.IO;

namespace FischMacroCS.Vision;

public enum HarpoonButtonKind { Pull, Curse }
/// <summary>What the circle around the lettering looks like. Colors are the measured HSV of rim and disc, for the recording.</summary>
public readonly record struct HarpoonLook(bool Lit = false, bool Grey = true, bool PurpleRim = false, bool PurpleDisc = false, string? Colors = null);
/// <summary>Bounds are the lettering.</summary>
public readonly record struct HarpoonButton(HarpoonButtonKind Kind, Rect Bounds, HarpoonLook Look = default)
{
    /// <summary>A purple PULL! takes catch progress away when pressed. Never press or point at it.</summary>
    public bool Trap => Kind == HarpoonButtonKind.Pull && (Look.PurpleRim || Look.PurpleDisc);
    /// <summary>The rim has lit up: the game accepts a press. Its colour depends on the harpoon gun.</summary>
    public bool Ready => Look.Lit && !Trap;
    public Point Center => new(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2);
}

/// <summary>Matches the PULL! and CURSE! lettering and the circular button interior around it.</summary>
public static class HarpoonButtonDetector
{
    private static readonly Lazy<Mat> Pull = new(() => Load("harpoon_pull"));
    private static readonly Lazy<Mat> Curse = new(() => Load("harpoon_curse"));

    private static Mat Load(string name)
    {
        using var stream = typeof(HarpoonButtonDetector).Assembly.GetManifestResourceStream($"FischMacroCS.Assets.{name}.png")
            ?? throw new InvalidOperationException($"Missing harpoon reference {name}.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return Cv2.ImDecode(bytes.ToArray(), ImreadModes.Color);
    }

    /// <summary>Every visible button. Several can be on screen at once.</summary>
    public static List<HarpoonButton> FindAll(Mat frame) =>
        frame.Empty() || frame.Height < 200 ? new() : FindAll(frame, SearchArea(frame.Width, frame.Height), frame.Height);

    /// <summary>The same matching inside part of a frame, which may itself be a piece of a window this high.</summary>
    public static List<HarpoonButton> FindAll(Mat frame, Rect search, int windowHeight)
    {
        var buttons = new List<HarpoonButton>();
        if (frame.Empty() || frame.Channels() is not (3 or 4) || windowHeight <= 0) return buttons;
        search &= new Rect(0, 0, frame.Width, frame.Height);
        double scale = Math.Min(1, 800.0 / windowHeight);
        if (search.Width * scale < 1 || search.Height * scale < 1) return buttons;
        using var searched = new Mat(frame, search);
        using var scene = new Mat();
        Cv2.Resize(searched, scene, new Size((int)Math.Round(search.Width * scale), (int)Math.Round(search.Height * scale)), 0, 0, InterpolationFlags.Area);
        Add(HarpoonButtonKind.Pull, Pull.Value, ObservedGlyphMatcher.Ink.White);
        if (buttons.Count == 0) Add(HarpoonButtonKind.Pull, Pull.Value, ObservedGlyphMatcher.Ink.Frost);
        if (buttons.Count == 0) AddIndigo();
        Add(HarpoonButtonKind.Curse, Curse.Value, ObservedGlyphMatcher.Ink.Curse);
        return buttons;

        void Add(HarpoonButtonKind kind, Mat reference, ObservedGlyphMatcher.Ink ink)
        {
            foreach (var word in ObservedGlyphMatcher.FindAll(scene, reference, ink, .94))
            {
                if (word.Height < 8 || !IsOnDarkDisc(scene, word)) continue;
                var bounds = InFrame(word);
                buttons.Add(new(kind, bounds, ReadLook(frame, bounds)));
            }
        }

        void AddIndigo()
        {
            foreach (var word in FindOnIndigoDiscs(scene))
            {
                var bounds = InFrame(word);
                buttons.Add(new(HarpoonButtonKind.Pull, bounds, ReadIndigoLook(frame, bounds)));
            }
        }

        Rect InFrame(Rect word) => new(search.X + (int)Math.Round(word.X / scale), search.Y + (int)Math.Round(word.Y / scale),
            (int)Math.Round(word.Width / scale), (int)Math.Round(word.Height / scale));
    }

    // The Halibut Harpoon Gun writes PULL! in black on a flat indigo disc (HSV 119,157,167).
    // Every recorded one is an ordinary button. The narrow hue range and the black
    // lettering keep it apart from the purple PULL! that must not be pressed.
    private static List<Rect> FindOnIndigoDiscs(Mat scene)
    {
        var words = new List<Rect>();
        using var bgr = new Mat(); using var hsv = new Mat(); using var indigo = new Mat(); using var value = new Mat();
        if (scene.Channels() == 4) Cv2.CvtColor(scene, bgr, ColorConversionCodes.BGRA2BGR); else scene.CopyTo(bgr);
        Cv2.CvtColor(bgr, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(114, 125, 125), new Scalar(124, 190, 200), indigo);
        // The disc lies inside a thin dark ring, which lies inside the indigo rim.
        Cv2.FindContours(indigo, out Point[][] shapes, out _, RetrievalModes.List, ContourApproximationModes.ApproxNone);
        foreach (var shape in shapes)
        {
            if (shape.Length < 60) continue;
            var disc = Cv2.BoundingRect(shape);
            // The scene is 800 px per window height, even when it is only a small piece of the window.
            if (disc.Width < 24 || disc.Width > 270 || Math.Abs(disc.Width - disc.Height) > Math.Max(2, disc.Width * .08) ||
                Math.Abs(Cv2.ContourArea(shape) / (Math.PI / 4 * disc.Width * disc.Height) - 1) > .1) continue;
            if (value.Empty()) Cv2.ExtractChannel(hsv, value, 2);
            using var inside = new Mat(value, disc);
            using var ink = new Mat(); using var lettering = new Mat(disc.Size, MatType.CV_8UC1, Scalar.Black);
            using var circle = new Mat(disc.Size, MatType.CV_8UC1, Scalar.Black);
            Cv2.Circle(circle, new Point(disc.Width / 2, disc.Height / 2), (int)(disc.Width * .45), Scalar.White, -1);
            Cv2.Threshold(inside, ink, 100, 255, ThresholdTypes.BinaryInv);
            ink.CopyTo(lettering, circle);
            foreach (var word in ObservedGlyphMatcher.FindAll(lettering, Pull.Value, ObservedGlyphMatcher.Ink.White, .9))
            {
                var placed = word + disc.Location;
                if (word.Height >= 8 && words.All(w => (w & placed).Width <= 0 || (w & placed).Height <= 0)) words.Add(placed);
            }
        }
        return words;
    }

    // Unlit, the button ends just inside this circle. Lit, a bright rim (HSV 119,157,255) covers it.
    private static HarpoonLook ReadIndigoLook(Mat frame, Rect word)
    {
        using var rim = Circle(frame, word, .79); using var disc = Circle(frame, word, .6);
        using var bright = new Mat();
        Cv2.InRange(rim, new Scalar(112, 100, 190), new Scalar(126, 255, 255), bright);
        return new(Lit: Cv2.CountNonZero(bright) >= Samples * .7, Colors: $"rim {Median(rim)} disc {Median(disc)}");
    }

    // The rim is a dim grey until the button can be pressed, then it lights up in a
    // colour that depends on the harpoon gun, so brightness decides. The Frost Biter
    // covers new buttons in pale ice, whose rim is bright too but neither as bright nor
    // as strongly coloured as a lit one. No recorded ordinary PULL! reads as purple; the
    // red glow of a miss on an icy one comes closest, with 22 samples of 60.
    private static HarpoonLook ReadLook(Mat frame, Rect word)
    {
        using var rim = Circle(frame, word, .73); using var disc = Circle(frame, word, .6);
        return new(
            Lit: Count(rim, new(0, 0, 240), new(180, 255, 255)) >= Samples * .7 || Count(rim, new(0, 140, 190), new(180, 255, 255)) >= Samples * .7,
            // Grey, or grey seen through ice or the blue glow of the last press.
            Grey: Count(rim, new(0, 0, 0), new(180, 60, 189)) + Count(rim, new(88, 61, 0), new(120, 139, 239)) >= Samples * .5,
            PurpleRim: Count(rim, new(120, 60, 50), new(168, 255, 255)) >= Samples * .7,
            PurpleDisc: Count(disc, new(120, 60, 25), new(168, 255, 255)) >= Samples * .7,
            Colors: $"rim {Median(rim)} disc {Median(disc)}");

        static int Count(Mat hsv, Scalar low, Scalar high) { using var mask = new Mat(); Cv2.InRange(hsv, low, high, mask); return Cv2.CountNonZero(mask); }
    }

    private const int Samples = 60;

    private static string Median(Mat hsv)
    {
        var values = Enumerable.Range(0, Samples).Select(i => hsv.At<Vec3b>(0, i)).ToArray();
        return string.Join(',', new Func<Vec3b, byte>[] { v => v.Item0, v => v.Item1, v => v.Item2 }.Select(part => values.Select(part).Order().ElementAt(Samples / 2)));
    }

    /// <summary>HSV samples on a circle around the word, at a radius in word widths.</summary>
    private static Mat Circle(Mat frame, Rect word, double widths)
    {
        double cx = word.X + word.Width / 2.0, cy = word.Y + word.Height / 2.0, radius = word.Width * widths;
        using var samples = new Mat(1, Samples, MatType.CV_8UC3, Scalar.Black);
        for (int i = 0; i < Samples; i++)
        {
            double angle = 2 * Math.PI * i / Samples;
            int x = (int)Math.Round(cx + radius * Math.Cos(angle)), y = (int)Math.Round(cy + radius * Math.Sin(angle));
            if (x < 0 || y < 0 || x >= frame.Width || y >= frame.Height) continue; // Stays black
            if (frame.Channels() == 4)
            {
                var pixel = frame.At<Vec4b>(y, x);
                samples.Set(0, i, new Vec3b(pixel.Item0, pixel.Item1, pixel.Item2));
            }
            else samples.Set(0, i, frame.At<Vec3b>(y, x));
        }
        var hsv = new Mat();
        Cv2.CvtColor(samples, hsv, ColorConversionCodes.BGR2HSV);
        return hsv;
    }

    /// <summary>The game glows blue where a press counted and red where one missed or a button expired.</summary>
    public static string? FlashAt(Mat frame, Point at)
    {
        var patch = new Rect(at.X - 8, at.Y - 8, 17, 17) & new Rect(0, 0, frame.Width, frame.Height);
        if (patch.Width <= 0 || patch.Height <= 0) return null;
        using var area = new Mat(frame, patch);
        var mean = Cv2.Mean(area);
        return mean.Val2 - Math.Max(mean.Val0, mean.Val1) > 30 ? "miss" : mean.Val0 - mean.Val2 > 30 ? "hit" : null;
    }

    /// <summary>
    /// Buttons only appear around the middle of the screen: 784 recorded clicks at
    /// 3440x1369 were within 555 px across and 390 px down of it. Searching only
    /// there leaves less time for them to expire. The margins allow for the disc and
    /// for a layout that scales with the width, the height or not at all.
    /// </summary>
    internal static Rect SearchArea(int width, int height)
    {
        int halfWidth = (int)Math.Max(700, Math.Max(width * .22, height * .5)), halfHeight = (int)Math.Max(500, height * .42);
        return new Rect(width / 2 - halfWidth, height / 2 - halfHeight, 2 * halfWidth, 2 * halfHeight) & new Rect(0, 0, width, height);
    }

    // The lettering sits inside a dark disc. Measure darkness on a circle just
    // outside the word; hover/active buttons are tinted blue by the expanding ring,
    // and the Frost Biter covers new ones in blue ice, which is brighter.
    private static bool IsOnDarkDisc(Mat scene, Rect word)
    {
        int cx = word.X + word.Width / 2, cy = word.Y + word.Height / 2, radius = (int)Math.Round(word.Width * .52);
        var area = new Rect(cx - radius - 1, cy - radius - 1, 2 * radius + 3, 2 * radius + 3);
        if ((area & new Rect(0, 0, scene.Width, scene.Height)) != area) return false;
        using var disc = new Mat(scene, area);
        using var bgr = new Mat(); using var hsv = new Mat(); using var dark = new Mat(); using var ice = new Mat();
        if (disc.Channels() == 4) Cv2.CvtColor(disc, bgr, ColorConversionCodes.BGRA2BGR); else disc.CopyTo(bgr);
        Cv2.CvtColor(bgr, hsv, ColorConversionCodes.BGR2HSV);
        Cv2.InRange(hsv, new Scalar(0, 0, 0), new Scalar(180, 255, 159), dark);
        Cv2.InRange(hsv, new Scalar(94, 40, 0), new Scalar(172, 255, 225), ice);
        Cv2.BitwiseOr(dark, ice, dark);
        using var circle = new Mat(area.Size, MatType.CV_8UC1, Scalar.Black);
        Cv2.Circle(circle, new Point(radius + 1, radius + 1), radius, Scalar.White, 1);
        int samples = Cv2.CountNonZero(circle);
        Cv2.BitwiseAnd(circle, dark, dark);
        return Cv2.CountNonZero(dark) >= samples * 13 / 16.0;
    }
}
