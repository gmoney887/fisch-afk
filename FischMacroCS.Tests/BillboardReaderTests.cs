using FischMacroCS.Vision;
using OpenCvSharp;
using static FischMacroCS.Vision.BillboardReader;

namespace FischMacroCS.Tests;

// Crops of the held item from Garret's appraisal run on December 30, 2026, see Fixtures/PROVENANCE.md.
// They need no Windows OCR.
public class BillboardReaderTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int WindowHeight = 1369;

    private Reading Read(string fixture, double scale = 1, string wanted = "Mourned", string item = "Moonstone", string[]? known = null)
    {
        using var crop = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "appraisal-billboard", fixture + ".png"));
        using var frame = new Mat();
        Cv2.Resize(crop, frame, default, scale, scale, InterpolationFlags.Area);
        using var reader = new BillboardReader(item, wanted, (int)(WindowHeight * scale), known);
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

    // Seasonal ones, each of which stopped a run on January 1, 2027, because it was not in the list.
    [Theory]
    [InlineData("holiday-driftwood", "Holiday")]
    [InlineData("countdown-driftwood", "Countdown")]
    public void ReadsSeasonalMutations(string fixture, string line)
    {
        foreach (string wanted in new[] { "Mythical", line })
        {
            foreach (double scale in new[] { 1, .789 })
            {
                var reading = Read(fixture, scale, wanted, "Driftwood");
                Assert.Equal((wanted == line ? Outcome.Target : Outcome.Other, line), (reading.Outcome, reading.Line));
            }
            // The weight is too faint against the glow in a 720 pixel tall window: that must not pass for no mutation.
            Assert.NotEqual(Outcome.Plain, Read(fixture, .526, wanted, "Driftwood").Outcome);
        }
    }

    // A mutation the app has never heard of is spelled out, a letter or two aside, and does not stop a run.
    [Theory]
    [InlineData("holiday-driftwood", "Driftwood")]
    [InlineData("countdown-driftwood", "Driftwood")]
    [InlineData("electric", "Moonstone")]
    [InlineData("entrenched", "Moonstone")]
    [InlineData("darkened", "Moonstone")]
    public void SpellsOutUnknownMutations(string fixture, string item) =>
        Assert.Equal(Outcome.Other, Read(fixture, 1, "Mythical", item, ["Lunar"]).Outcome);

    // Without a list to compare with, the wanted one is still never taken for something else.
    [Theory]
    [InlineData("holiday-driftwood", "Driftwood", "Holiday")]
    [InlineData("countdown-driftwood", "Driftwood", "Countdown")]
    [InlineData("darkened", "Moonstone", "Darkened")]
    [InlineData("drawn-mourned", "Moonstone", "Mourned")]
    [InlineData("drawn-mourned-black", "Moonstone", "Mourned")]
    public void NeverSpellsOutTheWantedOne(string fixture, string item, string wanted)
    {
        foreach (double scale in new[] { 1, .789, .526 })
            Assert.NotEqual(Outcome.Other, Read(fixture, scale, wanted, item, ["Lunar"]).Outcome);
    }

    [Theory]
    [InlineData("big-crimson", "Target")]
    [InlineData("drawn-mourned", "Target")]
    [InlineData("electric", "Other")]
    [InlineData("plain", "Plain")]
    public void StopsOnAnyOfSeveral(string fixture, string expected)
    {
        foreach (double scale in fixture == "drawn-mourned" ? new[] { 1.0 } : new[] { 1, .789, .526 }) // Too dark when smaller.
            Assert.Equal(expected, Read(fixture, scale, "Mythical, mourned, Crimson, Shrouded").Outcome.ToString());
    }

    // Too dark to read in a 720 pixel tall window: that must not pass for no mutation.
    [Fact]
    public void SaysSoWhenAMutationIsTooSmallToRead() =>
        Assert.NotEqual(Outcome.Plain, Read("darkened", .526).Outcome);

    [Theory]
    [InlineData("plain")]
    [InlineData("plain-later")]
    [InlineData("plain-opal", "Opal")] // A short name is large, which made its weight look too small.
    public void SeesThatThereIsNoMutation(string fixture, string item = "Moonstone")
    {
        foreach (double scale in new[] { 1, .789, .526 }) Assert.Equal(Outcome.Plain, Read(fixture, scale, item: item).Outcome);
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
