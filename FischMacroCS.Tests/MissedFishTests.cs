using System.IO;
using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public sealed class MissedFishTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "missed-fish-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }

    private static List<MissedFishReader.Loss> Parse(params string[] rows) =>
        MissedFishReader.Parse(rows.Select((r, i) => (r, new Rect(16, 100 + 14 * i, 400, 12))).ToArray());

    [Fact]
    public void AWrappedMessageIsReadUpToTheNextOne()
    {
        var loss = Assert.Single(Parse(
            "[System] Someone has perfectly caught a Common 5.4kg", "Sockeye Salmon!",
            "[System] Angler_1's catch streak of 288 has ended while", "catching a Shiny Solarblaze Garland Glowfish.",
            "[System] Someone has perfectly caught an Uncommon 5.6kg"));
        Assert.Equal(("Angler_1", 288, "Shiny Solarblaze Garland Glowfish"), (loss.Player, loss.Streak, loss.Fish));
    }

    [Theory]
    [InlineData("[System] Angler's catch streak of 40 has ended while catching a", "Diamond Discus.", 40, "Diamond Discus")]
    [InlineData("(System) Anglers catch streak of 4O has ended while", "catching a Big Sardine", 40, "Big Sardine")]
    [InlineData("[Systeml Angler's catch streak of l1 has ended while", "catching a Merry Lantem Loach.", 11, "Merry Lantern Loach")]
    [InlineData("[System] Angler's catch streak of 1,204 has ended while", "catching an Ornarnentfin Sculpin.", 1204, "Ornamentfin Sculpin")]
    public void SlightlyMisreadMessagesStillGiveTheFish(string first, string second, int streak, string fish)
    {
        var loss = Assert.Single(Parse(first, second, "[Global] Someone has caught a Divine Secret"));
        Assert.Equal((streak, fish), (loss.Streak!.Value, loss.Fish));
    }

    [Fact]
    public void AnUnreadNameIsNotTakenFromTheNextMessage() =>
        Assert.Equal("", Assert.Single(Parse("[System] Angler's catch streak of 40 has ended while", "[System] Someone has caught a Shell!")).Fish);

    private static MissedFishReader.Loss Loss(string player, int streak, string fish) => new(player, streak, fish, true, default);

    [Fact]
    public void AnotherPlayersLostFishIsNotReported()
    {
        var mine = Loss("Angler", 288, "Garland Glowfish");
        var other = Loss("Someone", 40, "Diamond Discus");
        Assert.Equal(mine, MissedFishReader.Own([mine, other], 288, null, true));
        Assert.Null(MissedFishReader.Own([other], 288, null, true));
        Assert.Null(MissedFishReader.Own([other], null, null, true));
        Assert.Null(MissedFishReader.Own([other], null, "Angler", false));
        Assert.Equal(mine, MissedFishReader.Own([mine, other], null, "Angler", false));
        // The same streak twice needs the name.
        Assert.Null(MissedFishReader.Own([mine, Loss("Someone", 288, "Carp")], 288, null, true));
        Assert.Equal(mine, MissedFishReader.Own([mine, Loss("Someone", 288, "Carp")], 288, "Angler", true));
    }

    [Theory]
    [InlineData(3440, 1369, 1)] [InlineData(1920, 1080, 1.5)] [InlineData(800, 600, 1)] [InlineData(400, 300, 2)]
    public void TheChatRegionStaysInsideTheWindow(int width, int height, double scale)
    {
        var region = MissedFishReader.Region(width, height, scale);
        Assert.Equal(region, region & new Rect(0, 0, width, height));
        Assert.True(region.Width > 0 && region.Height > 0);
    }

    private static AppraisalTextReader.Word[][] Lines(params string[] rows) => rows.Select((r, i) =>
        new[] { new AppraisalTextReader.Word(r, new Rect(16, 100 + 14 * i, 400, 12)) }).ToArray();

    private static AppraisalTextReader.Word[][] Words(params string[] rows) => rows.Select((r, i) =>
        r.Split(' ').Select((w, n) => new AppraisalTextReader.Word(w, new Rect(32 + 16 * string.Join(' ', r.Split(' ')[..n]).Length, 6 + 28 * i, 16 * w.Length, 24))).ToArray()).ToArray();

    [Theory] [InlineData(1369)] [InlineData(1080)] [InlineData(720)]
    public void AFaintBannerBehindTheBarStillGivesTheStreak(int height)
    {
        using var source = Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "reel_streak_ended.png"));
        using var top = new Mat(source, new Rect(0, 0, source.Width, (int)(1369 * .11)));
        using var banner = new Mat();
        Cv2.Resize(top, banner, default, height / 1369.0, height / 1369.0, InterpolationFlags.Area);
        var reader = new AppraisalTextReader();
        Assert.Equal(3557, MissedFishReader.BannerStreak(banner, height, (image, scale) => reader.Read(image, scale, CancellationToken.None)));
    }

    [Fact]
    public async Task MissesAreKeptByNameAndNeverCountedTwice()
    {
        string[] chat = ["[System] Angler's catch streak of 25 has ended while", "catching a Shiny Garland Glowfish."];
        // Only the middle of the banner is read, and the message is read a second time in a close look at twice the size.
        var log = new MissedFishLog(_directory, (image, _) => image.Cols < 500 ? Lines("Your catch streak of 25 has ended.")
            : image.Rows > 90 ? Lines(chat) : Words(chat));
        Mat Banner() => new(80, 600, MatType.CV_8UC3, Scalar.Black);
        Mat Chat() => new(480, 560, MatType.CV_8UC3, Scalar.Black);
        var time = new DateTime(2026, 12, 28, 16, 28, 0);
        var fight = new MissedFishLog.Fight("session_x", 123, "Wishkeeper", 21.4, 3, "test-build");
        await log.Add(time, true, Banner(), 1369, Chat(), 1, fight);
        await log.Add(time.AddSeconds(20), false, null, 1369, Chat(), 1); // Still the same message.
        await log.Add(time.AddSeconds(40), true, null, 1369, null, 1);
        var entries = new MissedFishLog(_directory).Load();
        Assert.Equal(["Shiny Garland Glowfish", null, null], entries.Select(e => e.Fish));
        Assert.Equal([true, false, true], entries.Select(e => e.Confirmed));
        Assert.True(entries[0].Sure);
        Assert.Equal(25, entries[0].Streak);
        Assert.Equal(fight, entries[0].Fight);
        // Only the message itself is kept when it was found.
        using var picture = Cv2.ImRead(Path.Combine(_directory, entries[0].Picture!));
        Assert.InRange(picture.Height, 20, 60);
        Assert.Null(entries[2].Picture);
        Assert.StartsWith("1 × Garland Glowfish", MissedFishLog.Summary(entries));
    }

    [Fact]
    public async Task WithoutTextRecognitionThePictureIsStillKept()
    {
        var log = new MissedFishLog(_directory, (_, _) => throw new InvalidOperationException("No text recognition"));
        await log.Add(DateTime.Now, true, null, 1369, new Mat(480, 560, MatType.CV_8UC3, Scalar.Black), 1);
        var entry = Assert.Single(log.Load());
        Assert.Null(entry.Fish);
        Assert.True(File.Exists(Path.Combine(_directory, entry.Picture!)));
    }

    /// <summary>A chat whose close looks read the second row as given, one after the other.</summary>
    private static MissedFishReader.Loss Closely(params string[] looks)
    {
        const string first = "[System] Angler's catch streak of 25 has ended while";
        int look = 0;
        using var chat = new Mat(480, 560, MatType.CV_8UC3, Scalar.Black);
        // "_" stands for a letter that no look saw, so what follows keeps its place.
        return Assert.Single(MissedFishReader.Read(chat, 1, (image, _) => image.Rows > 90
            ? Lines(first, "catching a Big Fish.")
            : Words(first, "catching a " + looks[look++ % looks.Length])
                .Select(row => row.SelectMany(Seen).ToArray()).ToArray()));

        static IEnumerable<AppraisalTextReader.Word> Seen(AppraisalTextReader.Word word)
        {
            for (int from = 0; from < word.Text.Length;)
            {
                int to = word.Text.IndexOf('_', from);
                if (to < 0) to = word.Text.Length;
                if (to > from) yield return new(word.Text[from..to], new Rect(word.Bounds.X + 16 * from, word.Bounds.Y, 16 * (to - from), 24));
                from = to + 1;
            }
        }
    }

    [Fact]
    public void AnUnknownWordIsNotTurnedIntoAKnownOne()
    {
        var loss = Closely("Big Holiday Coal Cod.");
        Assert.Equal(("Big Holiday Coal Cod", true), (loss.Fish, loss.Sure));
    }

    [Fact]
    public void ANameThatNoLookReadExactlyIsNotCertain()
    {
        // Every look misreads it in its own way. The nearest known word is a guess.
        var loss = Closely("Big Holidey Cod.", "Big Heliday Cod.", "Big Holidax Cod.", "Big Hotiday Cod.", "Big Halidau Cod.");
        Assert.False(loss.Sure);
    }

    [Fact]
    public void LettersLostInTheMiddleAreFilledInByAnotherLook()
    {
        var loss = Closely("Big Pu__erfish.", "Big Pu__erfish.", "Big Pu__erfish.", "Big Pu__erfish.", "Big Pu__erfish.",
            "Big Pu__erfish.", "Big Pu__erfish.", "Big Pu__erfish.", "Big Pu__erfish.", "Big Pufferfish.");
        Assert.Equal(("Big Pufferfish", false), (loss.Fish, loss.Sure));
    }

    [Fact]
    public void AccentsFromTheSceneryAreIgnored() => Assert.Equal("Merry Blue Dragon", Closely("Mérry Blue Dragon.").Fish);

    [Theory] [InlineData(true)] [InlineData(false)]
    public async Task TheFirstLossIsListedWithoutItsBannerButNotAsCertain(bool confirmed)
    {
        string[] chat = ["[System] Angler's catch streak of 25 has ended while", "catching a Shiny Garland Glowfish."];
        var log = new MissedFishLog(_directory, (image, _) => image.Rows > 90 ? Lines(chat) : Words(chat));
        await log.Add(DateTime.Now, confirmed, null, 1369, new Mat(480, 560, MatType.CV_8UC3, Scalar.Black), 1);
        var entry = Assert.Single(log.Load());
        Assert.Equal((confirmed ? "Shiny Garland Glowfish" : null, false, null), (entry.Fish, entry.Sure, entry.Player));
    }
}