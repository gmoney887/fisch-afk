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
        "3 Instant Catcher (Bait), 9 Super Flakes (Bait), 3 Rapid Catcher (Bait), 4 Squid (Bait), 17 Maggot (Bait)", 1, 5)]
    [InlineData("crate_summary_overlap_mixed.png", 890, "270 C$, 6 Seaweed (Bait), 3 Bagel (Bait), 1 Carp, 1 Sockeye Salmon, 1 Minnow", 0, 2)]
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

    // Daylight scenery is about as bright as the lettering. Places are in the 3424x1353 window it was recorded in.
    [Theory]
    [InlineData("crate_summary_sand.png", 3104, 832, "68 C$, 5 Seaweed (Bait), 3 Magnet (Bait), 5 Shrimp (Bait), 3 Flakes (Bait), 2 Worm (Bait), 1 Cod", 0)]
    [InlineData("crate_summary_two_fish.png", 3104, 916, "150 C$, 4 Minnow (Bait), 3 Flakes (Bait), 2 White Bass", 0)]
    [InlineData("crate_summary_money_day.png", 3104, 976, "90 C$", 0)]
    [InlineData("crate_summary_long_list.png", 3184, 518, "13798 C$, 62 Rapid Catcher (Bait), 56 Seaweed (Bait), 59 Squid (Bait), 46 Magnet (Bait), " +
        "71 Minnow (Bait), 67 Shrimp (Bait), 44 Maggot (Bait), 56 Flakes (Bait), 50 Bagel (Bait), 46 Worm (Bait), 46 Insect (Bait), 17 White Bass, " +
        "15 Pumpkinseed, 14 Carp, 10 Cod, 17 Sockeye Salmon, 14 Gudgeon, 13 Minnow, 13 Mackerel, 11 Chub, 10 Trout, 9 Sea Bass, 7 Haddock", 3)]
    public void RewardsInDaylightAreRead(string file, int x, int y, string expected, int uncertain)
    {
        using var crop = Fixture(file);
        using var frame = new Mat(1353, 3424, MatType.CV_8UC3, new Scalar(30, 20, 20));
        using (var place = new Mat(frame, new Rect(x, y, crop.Width, crop.Height))) crop.CopyTo(place);
        var reader = new AppraisalTextReader();
        using var region = CrateRewardReader.Notification(frame);
        var items = CrateRewardReader.ReadNewest(region, frame.Height, (image, scale) => reader.Read(image, scale, default))!;
        var wanted = expected.Split(", ");
        Assert.Equal(wanted.Length, items.Count);
        Assert.All(wanted.Zip(items), p => Assert.True(!p.Second.Certain || $"{p.Second.Count} {p.Second.Name}" == p.First, $"{p.First} was read as {p.Second}"));
        Assert.True(items.Count(i => !i.Certain) <= uncertain, string.Join(", ", items));
    }

    // Pale snow behind lists of 24 lines. The second list is still moving in: its rows are closer together, and its first one is covered.
    [Theory]
    [InlineData("crate_summary_snow.png", 535, "2913 C$, 30 Rapid Catcher (Bait), 9 Magnet (Bait), 5 Squid (Bait), 11 Seaweed (Bait), 9 Minnow (Bait), " +
        "4 Shrimp (Bait), 25 Maggot (Bait), 39 Flakes (Bait), 12 Bagel (Bait), 25 Worm (Bait), 14 Insect (Bait), 9 Cod, 6 White Bass, 5 Pumpkinseed, " +
        "3 Carp, 8 Gudgeon, 8 Sea Bass, 5 Chub, 5 Haddock, 4 Sockeye Salmon, 3 Mackerel, 3 Trout, 2 Minnow", 0)]
    [InlineData("crate_summary_moving.png", 560, "10137 C$, 57 Rapid Catcher (Bait), 43 Magnet (Bait), 45 Squid (Bait), 21 Seaweed (Bait), 44 Minnow (Bait), " +
        "54 Shrimp (Bait), 58 Maggot (Bait), 56 Flakes (Bait), 19 Bagel (Bait), 41 Worm (Bait), 45 Insect (Bait), 13 Pumpkinseed, 9 White Bass, 9 Cod, " +
        "9 Carp, 12 Haddock, 11 Sockeye Salmon, 10 Trout, 8 Chub, 8 Sea Bass, 8 Gudgeon, 7 Mackerel, 6 Minnow", 9)]
    public void LongListsOverSnowAreRead(string file, int y, string expected, int uncertain)
    {
        using var crop = Fixture(file);
        using var frame = OnScreen(crop, 3090, y, 1369);
        var reader = new AppraisalTextReader();
        using var region = CrateRewardReader.Notification(frame);
        var items = CrateRewardReader.ReadNewest(region, frame.Height, (image, scale) => reader.Read(image, scale, default))!;
        var wanted = expected.Split(", ");
        Assert.Equal(wanted.Length, items.Count);
        Assert.All(wanted.Zip(items), p => Assert.True(!p.Second.Certain || $"{p.Second.Count} {p.Second.Name}" == p.First, $"{p.First} was read as {p.Second}"));
        Assert.True(items.Count(i => !i.Certain) <= uncertain, string.Join(", ", items));
    }

    // Holiday baits have dark blue names that are as bright as the scenery. S$ is a second currency, which also floats by in large digits.
    [Theory]
    [InlineData("crate_summary_holiday_three.png", 3130, 947, "28 Pumpkin Pie Bits (Bait), 14 Stuffing Pieces (Bait), 10 Mini Pinecones (Bait)", 0)]
    [InlineData("crate_summary_holiday_two.png", 3090, 967, "7 Mistletoe Cluster (Bait), 9 Candy Cane Cluster (Bait)", 0)]
    [InlineData("crate_summary_gingerbread.png", 3090, 967, "9 Gingerbread Grub (Bait), 5 Candy Cane Cluster (Bait)", 0)]
    [InlineData("crate_summary_barnacle.png", 3130, 947, "2 UFO (Bait), 3 Singularity (Bait), 3 Barnacle Cluster (Bait)", 0)]
    [InlineData("crate_summary_shady_list.png", 3130, 947, "58 S$, 2 Golden Coin (Bait), 5 Singularity (Bait)", 1)]
    [InlineData("crate_summary_shady_money.png", 3130, 987, "60 S$", 1)]
    [InlineData("crate_summary_dim_baits.png", 3130, 827, "3 Super Flakes (Bait), 2 Rapid Catcher (Bait), 15 Minnow (Bait), 3 Squid (Bait), 14 Magnet (Bait), " +
        "6 Maggot (Bait), 8 Worm (Bait), 5 Insect (Bait), 6 Garbage (Bait)", 3)]
    public void HolidayAndShadyRewardsAreRead(string file, int x, int y, string expected, int uncertain)
    {
        using var crop = Fixture(file);
        foreach (int height in new[] { 1369, 1080, 1009 })
        {
            using var frame = OnScreen(crop, x, y, height);
            var reader = new AppraisalTextReader();
            using var region = CrateRewardReader.Notification(frame);
            var items = CrateRewardReader.ReadNewest(region, frame.Height, (image, scale) => reader.Read(image, scale, default))!;
            var wanted = expected.Split(", ");
            string actual = $"{height}: {string.Join(", ", items)}";
            Assert.True(wanted.Length == items.Count, actual);
            Assert.All(wanted.Zip(items), p => Assert.True(!p.Second.Certain || $"{p.Second.Count} {p.Second.Name}" == p.First, $"{p.First} was read as {p.Second}"));
            Assert.DoesNotContain(items, i => i.Name == "C$");
            // Text of a smaller window has lost detail.
            if (height == 1369) Assert.True(items.Count(i => !i.Certain) <= uncertain, actual);
        }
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
