using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>Recorded reward text through the real Windows text recognition.</summary>
public class CrateRewardOcrTests
{
    private static Mat Fixture(string name) => Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static Mat OnScreen(Mat crop, int x, int y, int height)
    {
        using var screen = new Mat(1369, 3440, MatType.CV_8UC3, new Scalar(30, 20, 20));
        using (var place = new Mat(screen, new Rect(x, y, crop.Width, crop.Height))) crop.CopyTo(place);
        var scaled = new Mat();
        Cv2.Resize(screen, scaled, new Size((int)Math.Round(3440 * height / 1369.0), height), 0, 0, InterpolationFlags.Area);
        return scaled;
    }

    private static string? Read(Mat frame)
    {
        var reader = new AppraisalTextReader();
        using var region = CrateRewardReader.Notification(frame);
        var items = CrateRewardReader.ReadNewest(region, frame.Height, (image, scale) => reader.Read(image, scale, default));
        return items == null ? null : string.Join(", ", items.Select(i => $"{i.Count} {i.Name}"));
    }

    [Theory]
    [InlineData("crate_summary_two.png", "2 Worm (Bait)")] // The previous stack's reward is still fading above it.
    [InlineData("crate_summary_bait.png", "5 Flakes (Bait)")]
    [InlineData("crate_summary_money.png", "377 C$")]
    [InlineData("crate_summary_cosmetic.png", "")]
    public void RecordedRewardsAreRead(string file, string expected)
    {
        using var crop = Fixture(file);
        using var frame = OnScreen(crop, 2824, 930, 1369);
        Assert.Equal(expected, Read(frame));
    }

    // The game's own event window shows its text and buttons right behind these rewards.
    [Theory]
    [InlineData("crate_summary_overlap_long.png", 805, "4 Shark Head (Bait), 6 Fish Head (Bait), 6 Weird Algae (Bait), 7 Night Shrimp (Bait), " +
        "3 Instant Catcher (Bait), 9 Super Flakes (Bait), 3 Rapid Catcher (Bait), 4 Squid (Bait), 17 Maggot (Bait)", 1, 4)]
    [InlineData("crate_summary_overlap_mixed.png", 890, "270 C$, 6 Seaweed (Bait), 3 Bagel (Bait), 1 Carp, 1 Sockeye Salmon, 1 Minnow", 0, 1)]
    [InlineData("crate_summary_overlap_heading.png", 965, "1 Sturgeon, 1 Amberjack", 0, 0)]
    public void RewardsOverOtherTextAreReadOrMarkedUncertain(string file, int y, string expected, int unreadNames, int uncertainAmounts)
    {
        using var crop = Fixture(file);
        using var frame = OnScreen(crop, 3090, y, 1369);
        var reader = new AppraisalTextReader();
        using var region = CrateRewardReader.Notification(frame);
        var items = CrateRewardReader.ReadNewest(region, frame.Height, (image, scale) => reader.Read(image, scale, default))!;
        string actual = string.Join(", ", items);
        var wanted = expected.Split(", ").Select(e => (Count: int.Parse(e[..e.IndexOf(' ')]), Name: e[(e.IndexOf(' ') + 1)..])).ToArray();
        Assert.True(wanted.Length == items.Count, actual);
        // Some amounts are truly covered by the other text. Nothing wrong may be reported as certain.
        Assert.All(wanted.Zip(items), p => Assert.True(!p.Second.Certain || p.Second.Name == p.First.Name && p.Second.Count == p.First.Count, actual));
        Assert.True(wanted.Zip(items).Count(p => p.Second.Name != p.First.Name) <= unreadNames, actual);
        Assert.True(items.Count(i => !i.Certain) <= uncertainAmounts, actual);
    }

    [Fact]
    public void ARewardOverBrightSandIsRead()
    {
        using var frame = Fixture("crate_ui_16.png");
        Assert.Equal("5 Seaweed (Bait)", Read(frame));
    }

    [Theory]
    [InlineData(1369)]
    [InlineData(1080)]
    public void TheRecordedPromptIsRead(int height)
    {
        using var crop = Fixture("crate_summary_prompt.png");
        using var frame = OnScreen(crop, 1570, 600, height);
        var reader = new AppraisalTextReader();
        using var prompt = CrateRewardReader.Prompt(frame);
        Assert.Equal(("Bait Crate", 1), CrateRewardReader.ReadPrompt(prompt, frame.Height, (image, scale) => reader.Read(image, scale, default)));
    }
}
