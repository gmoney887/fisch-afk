using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class SnowHotbarTests
{
    private static Mat Viewport(string name)
    {
        using var crop = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "hotbar-snow", name + ".png"));
        Assert.False(crop.Empty());
        // The recorded scene around the hotbar was bright snow.
        var frame = new Mat(1009, 1920, MatType.CV_8UC3, Scalar.All(name == "rod-selected" ? 255 : 192));
        using var target = new Mat(frame, new Rect(640, 936, crop.Width, crop.Height));
        crop.CopyTo(target);
        return frame;
    }

    [Theory]
    [InlineData("bag-selected", 1)]
    [InlineData("bag-selected-rod-colored", 1)]
    [InlineData("rod-selected", 9)]
    public void SnowBetweenSlotsIsNotASelectionOutline(string name, int selected)
    {
        using var frame = Viewport(name);
        var vision = new VisionProcessor();
        foreach (int slot in new[] { 1, 9 })
        {
            var result = vision.DetectRodEquipped(frame, slot, fullViewportHeight: 1009);
            Assert.True(result.GeometryConfirmed);
            Assert.Equal(slot == selected, result.IsEquipped);
        }
    }

    [Fact]
    public void PlainSnowIsNotAnEquippedRod()
    {
        using var frame = new Mat(1009, 1920, MatType.CV_8UC3, Scalar.All(235));
        Assert.False(new VisionProcessor().DetectRodEquipped(frame, 9, fullViewportHeight: 1009).IsEquipped);
    }
}

public class FishingViewEvidenceTests
{
    private sealed class ManualClock : IClock
    {
        public long Timestamp { get; set; }
        public double ElapsedMilliseconds(long since) => Timestamp - since;
        public void Delay(int milliseconds, CancellationToken cancellation) => Timestamp += milliseconds;
    }

    [Fact]
    public void ShakeButtonProvesFishingForABoundedTime()
    {
        var clock = new ManualClock();
        var safety = new FishingViewSafety(clock);
        safety.Observe(FishingViewStatus.Changed, false, 35000);
        Assert.True(safety.IsSuspected);
        safety.ConfirmShakeButton();
        Assert.False(safety.IsSuspected);
        clock.Timestamp = 5000;
        Assert.False(safety.Observe(FishingViewStatus.Changed, false, 35000));
        clock.Timestamp = 21000;
        Assert.True(safety.Observe(FishingViewStatus.Changed, false, 35000));
    }

    [Fact]
    public void OnlyTheFirstUnprovenChangeRetriesPromptly()
    {
        var safety = new FishingViewSafety(new ManualClock());
        Assert.Equal(1000, safety.NextCooldownMs());
        Assert.Equal(60000, safety.NextCooldownMs());
        Assert.Equal(60000, safety.NextCooldownMs());
        safety.ConfirmShakeButton();
        Assert.Equal(1000, safety.NextCooldownMs());
        Assert.Equal(60000, safety.NextCooldownMs());
        safety.ConfirmCatch();
        Assert.Equal(1000, safety.NextCooldownMs());
    }
}
