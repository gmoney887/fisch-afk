using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;
using System.IO;

namespace FischMacroCS.Tests;

/// <summary>Synthetic scenes only: recorded harpoon frames show chat and player names.</summary>
public class HarpoonAssistTests
{
    private static bool TryFind(Mat scene, out Rect bounds)
    {
        var found = HarpoonButtonDetector.FindAll(scene);
        bounds = found.Count == 1 ? found[0].Bounds : default;
        return found.Count == 1;
    }

    private static Mat Lettering(HarpoonButtonKind kind)
    {
        using var stream = typeof(HarpoonButtonDetector).Assembly.GetManifestResourceStream($"FischMacroCS.Assets.harpoon_{kind.ToString().ToLowerInvariant()}.png")!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return Cv2.ImDecode(bytes.ToArray(), ImreadModes.Color);
    }

    internal static Mat Scene(int width, int height)
    {
        // Murky green water with soft texture, as behind the recorded buttons.
        var scene = new Mat(height, width, MatType.CV_8UC3);
        var random = new RNG(17);
        random.Fill(scene, DistributionType.Uniform, new Scalar(40, 70, 20), new Scalar(80, 120, 50));
        Cv2.GaussianBlur(scene, scene, new Size(9, 9), 0);
        return scene;
    }

    /// <summary>Draws the button at a diameter; the recorded lettering spans about 70% of it. Active gives it the blue rim.</summary>
    internal static void DrawButton(Mat scene, Point center, int diameter, bool active = false, HarpoonButtonKind kind = HarpoonButtonKind.Pull, Scalar? rim = null)
    {
        Cv2.Circle(scene, center, (int)(diameter * .58), rim ?? (active ? new Scalar(250, 170, 70) : new Scalar(105, 100, 95)), -1, LineTypes.AntiAlias);
        Cv2.Circle(scene, center, (int)(diameter * .42), kind == HarpoonButtonKind.Curse ? new Scalar(33, 46, 7) : new Scalar(27, 25, 24), -1, LineTypes.AntiAlias);
        DrawWord(scene, center, diameter, kind);
    }

    private static void DrawWord(Mat scene, Point center, int diameter, HarpoonButtonKind kind = HarpoonButtonKind.Pull)
    {
        using var source = Lettering(kind);
        using var word = new Mat();
        double scale = diameter / 200.0;
        Cv2.Resize(source, word, new Size(), scale, scale, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear);
        using var target = new Mat(scene, new Rect(center.X - word.Width / 2, center.Y - word.Height / 2, word.Width, word.Height));
        word.CopyTo(target);
    }

    private static void DrawRing(Mat scene, Point center, int radius)
    {
        Cv2.Circle(scene, center, radius / 2, new Scalar(255, 220, 90), -1, LineTypes.AntiAlias);
        Cv2.Circle(scene, center, radius, new Scalar(255, 170, 70), 6, LineTypes.AntiAlias);
    }

    [Theory]
    [InlineData(1920, 1080, 960, 540, 157, false)]
    [InlineData(1920, 1080, 400, 850, 120, true)]
    [InlineData(1920, 1080, 1500, 200, 200, false)]
    [InlineData(3440, 1369, 1890, 1022, 200, false)]
    [InlineData(3440, 1369, 2125, 949, 157, false)]
    [InlineData(3440, 1369, 1100, 300, 220, true)]
    [InlineData(1280, 720, 640, 400, 110, false)]
    public void ButtonIsFoundAtItsCentre(int width, int height, int x, int y, int diameter, bool active)
    {
        using var scene = Scene(width, height);
        DrawButton(scene, new Point(x, y), diameter, active);
        Assert.True(TryFind(scene, out var bounds));
        Assert.InRange(bounds.X + bounds.Width / 2, x - 10, x + 10);
        Assert.InRange(bounds.Y + bounds.Height / 2, y - 10, y + 10);
    }

    [Theory]
    [InlineData(200)] [InlineData(140)]
    public void OnlyABlueRimMakesAButtonReady(int diameter)
    {
        foreach (var kind in new[] { HarpoonButtonKind.Pull, HarpoonButtonKind.Curse })
        foreach (bool blue in new[] { true, false })
        {
            using var scene = Scene(3440, 1369);
            var center = new Point(1890, 900);
            DrawButton(scene, center, diameter, blue, kind);
            var whole = Assert.Single(HarpoonButtonDetector.FindAll(scene));
            Assert.Equal(kind, whole.Kind);
            Assert.Equal(blue, whole.Ready);
            using var bgra = new Mat();
            Cv2.CvtColor(scene, bgra, ColorConversionCodes.BGR2BGRA);
            Assert.Equal(blue, Assert.Single(HarpoonButtonDetector.FindAll(bgra)).Ready);

            // The engine looks at only the surroundings while it waits.
            var region = new Rect(center.X - 220, center.Y - 220, 440, 440);
            using var piece = new Mat(scene, region);
            var cropped = Assert.Single(HarpoonButtonDetector.FindAll(piece, new Rect(0, 0, 440, 440), 1369));
            Assert.Equal(kind, cropped.Kind);
            Assert.Equal(blue, cropped.Ready);
            Assert.InRange(cropped.Center.X + region.X, center.X - 10, center.X + 10);
            Assert.InRange(cropped.Center.Y + region.Y, center.Y - 10, center.Y + 10);
        }
    }

    [Fact]
    public void ButtonIsFoundBesideTheExpandingRingAndInBgraCaptures()
    {
        using var scene = Scene(3440, 1369);
        DrawRing(scene, new Point(1400, 850), 300);
        DrawButton(scene, new Point(1890, 1022), 200);
        Assert.True(TryFind(scene, out var bounds));
        Assert.InRange(bounds.X + bounds.Width / 2, 1880, 1900);
        using var bgra = new Mat();
        Cv2.CvtColor(scene, bgra, ColorConversionCodes.BGR2BGRA);
        Assert.True(TryFind(bgra, out var same));
        Assert.Equal(bounds, same);
    }

    [Fact]
    public void TextlessRingIsRejected()
    {
        using var scene = Scene(3440, 1369);
        Assert.False(TryFind(scene, out _));
        DrawRing(scene, new Point(2130, 660), 120);
        Assert.False(TryFind(scene, out _));
    }

    [Fact]
    public void EveryPullAndCurseButtonIsFound()
    {
        using var scene = Scene(3440, 1369);
        DrawButton(scene, new Point(1200, 500), 200);
        DrawButton(scene, new Point(2200, 900), 200);
        DrawButton(scene, new Point(1530, 440), 190, kind: HarpoonButtonKind.Curse);
        DrawButton(scene, new Point(1730, 840), 160, kind: HarpoonButtonKind.Curse);
        var found = HarpoonButtonDetector.FindAll(scene);
        Assert.Equal(2, found.Count(b => b.Kind == HarpoonButtonKind.Pull));
        Assert.Equal(2, found.Count(b => b.Kind == HarpoonButtonKind.Curse));
        foreach (var expected in new[] { new Point(1200, 500), new Point(2200, 900), new Point(1530, 440), new Point(1730, 840) })
            Assert.Contains(found, b => Math.Abs(b.Center.X - expected.X) <= 10 && Math.Abs(b.Center.Y - expected.Y) <= 10);
    }

    [Fact]
    public void LetteringWithoutItsDarkDiscIsRejected()
    {
        using var scene = new Mat(1080, 1920, MatType.CV_8UC3, new Scalar(120, 200, 170));
        DrawWord(scene, new Point(960, 540), 200);
        Assert.False(TryFind(scene, out _));
        // The same word on its disc, on the same background, is a button.
        DrawButton(scene, new Point(960, 540), 200);
        Assert.True(TryFind(scene, out _));
    }

    [Fact]
    public void MissingFramesAreRejected()
    {
        using var empty = new Mat();
        Assert.False(TryFind(empty, out _));
        using var blank = new Mat(720, 1280, MatType.CV_8UC3, Scalar.Black);
        Assert.False(TryFind(blank, out _));
    }

    private static HarpoonButton At(int x, int y, HarpoonButtonKind kind = HarpoonButtonKind.Pull) => new(kind, new Rect(x - 55, y - 15, 110, 30));

    [Fact]
    public void ClicksRequireFreshDetectionAndRespectCooldown()
    {
        var policy = new HarpoonClickPolicy();
        Assert.Null(policy.Choose([], 0));
        Assert.NotNull(policy.Choose([At(500, 500)], 0));
        Assert.NotNull(policy.Choose([At(500, 500)], 60)); // Choosing alone is not a press
        policy.Pressed(120);
        Assert.Null(policy.Choose([At(503, 498)], 220)); // Same button while the click registers
        Assert.Null(policy.Choose([], 330));
        policy.Pressed(330); // Nothing was chosen, so nothing was pressed
        Assert.NotNull(policy.Choose([At(500, 500)], 330));
    }

    [Fact]
    public void OtherButtonsAreClickedOldestFirst()
    {
        var policy = new HarpoonClickPolicy();
        var first = At(500, 500); var second = At(900, 700); var late = At(1300, 300);
        Assert.Equal(first, policy.Choose([first], 0));
        Assert.Equal(first, policy.Choose([first, second], 60));
        Assert.Equal(first, policy.Choose([first, second, late], 120));
        policy.Pressed(120);
        Assert.Equal(second, policy.Choose([first, second, late], 180)); // No wait after clicking a different button
        policy.Pressed(180);
        Assert.Equal(late, policy.Choose([second, late], 240));
    }

    [Fact]
    public void AStuckCurseNeverHoldsUpPulls()
    {
        // December 23: one CURSE! stayed up and took ten clicks in a row while
        // three PULL! buttons expired, and the fish got away.
        var policy = new HarpoonClickPolicy();
        var curse = At(1952, 1036, HarpoonButtonKind.Curse); var pull = At(1180, 733); var other = At(1757, 610);
        Assert.Equal(curse, policy.Choose([curse], 0));
        policy.Pressed(120);
        Assert.Null(policy.Choose([curse], 350));
        Assert.Equal(pull, policy.Choose([curse, pull, other], 540)); // PULL! first, though CURSE! has waited longer
        policy.Pressed(540);
        Assert.Equal(other, policy.Choose([curse, pull, other], 750)); // Unclicked before a retry
        policy.Pressed(750);
        int curseClicks = 1;
        for (int at = 900; at < 8000; at += 100)
            if (policy.Choose([curse], at) != null) { policy.Pressed(at); curseClicks++; }
        Assert.Equal(5, curseClicks);
        Assert.Equal(pull, policy.Choose([curse, pull], 8000));
    }

    [Theory]
    [InlineData(255, 0, 170)] [InlineData(120, 40, 80)] [InlineData(200, 60, 200)] // Bright, dark and pinkish purple
    public void APurplePullIsATrap(int blue, int green, int red)
    {
        using var scene = Scene(3440, 1369);
        DrawButton(scene, new Point(1400, 500), 200, rim: new Scalar(blue, green, red));
        DrawButton(scene, new Point(2000, 900), 200);
        DrawButton(scene, new Point(2000, 400), 200, active: true);
        var found = HarpoonButtonDetector.FindAll(scene);
        Assert.Equal(3, found.Count);
        Assert.InRange(Assert.Single(found, b => b.Trap).Center.X, 1390, 1410);
    }

    [Theory] // The colour depends on the harpoon gun.
    [InlineData(255, 80, 20)] [InlineData(250, 230, 90)] [InlineData(120, 250, 110)] [InlineData(60, 190, 250)]
    public void AnyColourOfLitRimIsReady(int blue, int green, int red)
    {
        using var scene = Scene(3440, 1369);
        DrawButton(scene, new Point(1400, 500), 200, rim: new Scalar(blue, green, red));
        DrawButton(scene, new Point(2000, 900), 200, rim: new Scalar(140, 135, 128)); // As bright as a grey rim gets
        var found = HarpoonButtonDetector.FindAll(scene);
        Assert.InRange(Assert.Single(found, b => b.Ready).Center.X, 1390, 1410);
        Assert.Equal(2, found.Count);
    }

    [Theory]
    [InlineData(200)] [InlineData(140)]
    public void AnIcyButtonIsFoundButNotReadyUntilItsRimLights(int diameter)
    {
        // Colours measured on the Frost Biter: disc, rim and the glow around it.
        using var scene = Scene(3440, 1369);
        foreach (var (x, rim) in new[] { (1400, new Scalar(205, 165, 125)), (2000, new Scalar(255, 170, 70)) })
        {
            Cv2.Circle(scene, new Point(x, 700), (int)(diameter * .7), new Scalar(230, 190, 140), -1, LineTypes.AntiAlias);
            Cv2.Circle(scene, new Point(x, 700), (int)(diameter * .58), rim, -1, LineTypes.AntiAlias);
            Cv2.Circle(scene, new Point(x, 700), (int)(diameter * .42), new Scalar(168, 135, 86), -1, LineTypes.AntiAlias);
            using var word = Lettering(HarpoonButtonKind.Pull);
            Cv2.Resize(word, word, new Size(), diameter / 200.0, diameter / 200.0, InterpolationFlags.Area);
            using var grey = new Mat(); using var ink = new Mat();
            Cv2.CvtColor(word, grey, ColorConversionCodes.BGR2GRAY);
            Cv2.Threshold(grey, ink, 150, 255, ThresholdTypes.Binary);
            using var target = new Mat(scene, new Rect(x - word.Width / 2, 700 - word.Height / 2, word.Width, word.Height));
            target.SetTo(new Scalar(244, 220, 195), ink);
        }
        var found = HarpoonButtonDetector.FindAll(scene);
        Assert.Equal(2, found.Count);
        Assert.False(Assert.Single(found, b => b.Center.X < 1700).Ready);
        Assert.True(Assert.Single(found, b => b.Center.X > 1700).Ready);
        Assert.DoesNotContain(found, b => b.Trap);
    }

    [Fact]
    public void ATrapIsNeverChosenEvenWhenAGlowHidesItsColour()
    {
        var policy = new HarpoonClickPolicy();
        var trap = At(500, 500) with { Look = new(PurpleRim: true) }; var pull = At(900, 700);
        Assert.Null(policy.Choose([trap], 0));
        Assert.Null(policy.Choose([At(500, 500) with { Look = new(Lit: true) }], 60));
        Assert.Equal(pull, policy.Choose([trap, pull], 120));
        Assert.Null(policy.Choose([], 300));
        Assert.NotNull(policy.Choose([At(500, 500)], 600)); // Gone long enough to be a new button
    }

    [Fact]
    public void FlashColourTellsAHitFromAMiss()
    {
        // Colours measured in the December 23 recordings.
        using var scene = new Mat(400, 600, MatType.CV_8UC3, Scalar.Black);
        Cv2.Circle(scene, new Point(100, 100), 40, new Scalar(158, 119, 64), -1);
        Cv2.Circle(scene, new Point(300, 100), 40, new Scalar(17, 12, 110), -1);
        Assert.Equal("hit", HarpoonButtonDetector.FlashAt(scene, new Point(100, 100)));
        Assert.Equal("miss", HarpoonButtonDetector.FlashAt(scene, new Point(300, 100)));
        Assert.Null(HarpoonButtonDetector.FlashAt(scene, new Point(500, 300)));
        Assert.Null(HarpoonButtonDetector.FlashAt(scene, new Point(-100, 100)));
    }

    [Theory]
    [InlineData(3440, 1369)] [InlineData(2560, 1440)] [InlineData(1920, 1080)] [InlineData(1280, 720)] [InlineData(800, 600)]
    public void TheSearchCoversEveryRecordedPosition(int width, int height)
    {
        var area = HarpoonButtonDetector.SearchArea(width, height);
        Assert.Equal(area, area & new Rect(0, 0, width, height));
        // The recorded extremes, whether the layout scales with the screen, its height, or stays in pixels.
        foreach (var (sx, sy) in new[] { (width / 3440.0, height / 1369.0), (height / 1369.0, height / 1369.0), (1.0, 1.0) })
        {
            var used = Rect.FromLTRB((int)(width / 2 - 660 * sx), (int)(height / 2 - 480 * sy), (int)(width / 2 + 660 * sx), (int)(height / 2 + 480 * sy)) & new Rect(0, 0, width, height);
            Assert.Equal(used, used & area);
        }
    }
}
