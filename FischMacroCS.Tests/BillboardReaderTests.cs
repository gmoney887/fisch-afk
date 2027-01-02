using FischMacroCS.Vision;
using OpenCvSharp;
using static FischMacroCS.Vision.BillboardReader;

namespace FischMacroCS.Tests;

// Crops of the held item from Garret's appraisal run on December 30, 2026, see Fixtures/PROVENANCE.md.
// They need no Windows OCR.
public class BillboardReaderTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int WindowHeight = 1369;

    private Reading Read(string fixture, double scale = 1, string wanted = "Mourned", string item = "Moonstone")
    {
        using var crop = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "appraisal-billboard", fixture + ".png"));
        using var frame = new Mat();
        Cv2.Resize(crop, frame, default, scale, scale, InterpolationFlags.Area);
        using var reader = new BillboardReader(item, wanted, (int)(WindowHeight * scale));
        var reading = reader.Read(frame, frame.Width / 2.0, default);
        output.WriteLine($"{fixture} x{scale}: {reading}");
        // The next look starts from the remembered place and says the same.
        if (reading.Outcome == Outcome.Plain) Assert.Equal(Outcome.Plain, reader.Read(frame, frame.Width / 2.0, default).Outcome);
        return reading;
    }

    // The app logged every one of these as a plain Moonstone. 1369, 1080 and 720 pixel tall windows.
    [Theory]
    [InlineData("fallen", "Fallen")]
    [InlineData("alpha", "Alpha")]
    [InlineData("electric", "Electric")]
    [InlineData("big-crimson", "Big Crimson")]
    [InlineData("darkened", "Darkened", false)]
    [InlineData("albino", "Albino")]
    [InlineData("entrenched", "Entrenched")]
    [InlineData("bioluminescent", "Bioluminescent")]
    public void ReadsMutationsBehindTheDialogue(string fixture, string line, bool small = true)
    {
        foreach (double scale in small ? new[] { 1, .789, .526 } : new[] { 1, .789 })
        {
            var reading = Read(fixture, scale);
            Assert.Equal((Outcome.Other, line), (reading.Outcome, reading.Line));
        }
    }

    // Seasonal, red to green in one word. Not being in the list stopped a run on January 1, 2027.
    [Theory]
    [InlineData("Mythical", false)]
    [InlineData("Holiday", true)]
    public void ReadsHoliday(string wanted, bool found)
    {
        foreach (double scale in new[] { 1, .789 })
        {
            var reading = Read("holiday-driftwood", scale, wanted, "Driftwood");
            Assert.Equal((found ? Outcome.Target : Outcome.Other, "Holiday"), (reading.Outcome, reading.Line));
        }
        // The weight is too faint against the glow in a 720 pixel tall window: that must not pass for no mutation.
        Assert.NotEqual(Outcome.Plain, Read("holiday-driftwood", .526, wanted, "Driftwood").Outcome);
    }

    // Too dark to read in a 720 pixel tall window: that must not pass for no mutation.
    [Fact]
    public void SaysSoWhenAMutationIsTooSmallToRead() =>
        Assert.NotEqual(Outcome.Plain, Read("darkened", .526).Outcome);

    [Theory]
    [InlineData("plain")]
    [InlineData("plain-later")]
    public void SeesThatThereIsNoMutation(string fixture)
    {
        foreach (double scale in new[] { 1, .789, .526 }) Assert.Equal(Outcome.Plain, Read(fixture, scale).Outcome);
    }

    [Theory]
    [InlineData("darkened", "Darkened")]
    [InlineData("entrenched", "Entrenched")]
    [InlineData("big-crimson", "crimson")]
    // Nobody has captured a Mourned yet: these are drawn into a real capture, in dark gray.
    [InlineData("drawn-mourned", "Mourned")]
    [InlineData("drawn-shiny-mourned", "Mourned")]
    public void StopsOnTheWantedMutation(string fixture, string wanted) =>
        Assert.Equal(Outcome.Target, Read(fixture, 1, wanted).Outcome);

    // Black on black: nobody can read it, but the smaller name gives it away.
    [Fact]
    public void IsUnsureAboutAnInvisibleMutation() => Assert.Equal(Outcome.Unsure, Read("drawn-mourned-black").Outcome);
}
