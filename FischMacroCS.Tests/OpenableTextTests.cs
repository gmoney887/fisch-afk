using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

/// <summary>Searching the inventory for something other than crates.</summary>
public class OpenableTextTests
{
    // Windows of ordinary, narrow and wide shapes. The inventory scales with the height.
    public static TheoryData<int, int> Windows => new() { { 3440, 1369 }, { 3424, 1353 }, { 2560, 1369 }, { 1920, 1080 }, { 1440, 1080 }, { 1920, 1009 }, { 3840, 2089 } };

    private static Mat Fixture(string name) => Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    /// <summary>The recorded inventory with 36 stacks of Workshop Presents, in a window of this size.</summary>
    private static Mat Presents(int width, int height)
    {
        using var panel = Fixture("openable_workshop_presents.png");
        using var screen = new Mat(1369, (int)Math.Round(width * 1369.0 / height), MatType.CV_8UC3, new Scalar(30, 20, 20));
        using (var place = new Mat(screen, new Rect(screen.Width / 2 - 331, 932, panel.Width, panel.Height))) panel.CopyTo(place);
        var frame = new Mat();
        Cv2.Resize(screen, frame, new Size(width, height), 0, 0, height < 1369 ? InterpolationFlags.Area : InterpolationFlags.Cubic);
        return frame;
    }

    private static CrateVision Vision(IOpenableText text) => new(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Workflows"), search: text);

    private static AppraisalTextReader.Word[][] Words(string text) => [[new(text, new Rect(0, 0, 10, 10))]];

    [Theory]
    [MemberData(nameof(Windows))]
    public void EveryPresentIsPickedCellByCell(int width, int height)
    {
        using var frame = Presents(width, height);
        using var text = new OpenableText("workshop present", (_, _) => Words("workshop present"));
        using var vision = Vision(text);
        Assert.NotNull(vision.Find(frame, "bag"));
        Assert.NotNull(vision.Find(frame, "search"));
        Assert.Null(vision.Find(frame, "dialog"));
        Assert.False(vision.Empty(frame));
        double unit = height / 1369.0;
        for (int cell = 0; cell < 27; cell++)
        {
            var point = vision.Crate(frame, cell);
            Assert.NotNull(point);
            Assert.InRange(point.Value.X, width / 2.0 + (-276 + cell % 9 * 69 - 12) * unit, width / 2.0 + (-276 + cell % 9 * 69 + 12) * unit);
            Assert.InRange(point.Value.Y, (932 + 126 + cell / 9 * 69 - 14) * unit, (932 + 126 + cell / 9 * 69 + 14) * unit);
            Assert.False(vision.Selected(frame, point.Value));
        }
    }

    [Theory]
    [InlineData("crate")]
    [InlineData("workshop presen")]
    [InlineData("workshop presents")]
    [InlineData("")]
    public void NothingIsPickedWhileTheFieldHoldsAnotherText(string shown)
    {
        using var frame = Presents(3440, 1369);
        using var text = new OpenableText("workshop present", (_, _) => Words(shown));
        using var vision = Vision(text);
        Assert.Null(vision.Find(frame, "search"));
        Assert.Null(vision.Crate(frame, 0));
        Assert.False(vision.Empty(frame));
    }

    [Fact]
    public void TheFieldIsOnlyReadAgainWhenItChanges()
    {
        int reads = 0;
        using var text = new OpenableText("workshop present", (_, _) => { reads++; return Words("workshop present"); });
        using var vision = Vision(text);
        using var frame = Presents(3440, 1369);
        for (int i = 0; i < 5; i++) Assert.NotNull(vision.Find(frame, "search"));
        int first = reads;
        Assert.InRange(first, 1, 6); // One look at the field.
        var header = vision.Find(frame, "bag")!.Value;
        Cv2.Rectangle(frame, new Rect(1760, header.Y + 36, 60, 24), Scalar.Black, -1);
        vision.Find(frame, "search");
        Assert.True(reads > first);
        // An empty field needs no reading at all.
        int before = reads;
        Cv2.Rectangle(frame, new Rect(1716, header.Y + 30, 300, 36), Scalar.Black, -1);
        Assert.Null(vision.Find(frame, "search"));
        Assert.Equal(before, reads);
    }

    [Fact]
    public void ABlinkingCursorDoesNotChangeTheField()
    {
        int reads = 0;
        using var text = new OpenableText("crates", (_, _) => { reads++; return Words("crates"); });
        using var frame = Fixture("crate_wrong-filter.png");
        using var vision = Vision(text);
        Assert.NotNull(vision.Find(frame, "search"));
        int first = reads;
        var header = vision.Find(frame, "bag")!.Value;
        Cv2.Rectangle(frame, new Rect(1768, header.Y + 30, 5, 34), Scalar.Black, -1);
        Assert.NotNull(vision.Find(frame, "search"));
        Assert.Equal(first, reads);
    }

    [Fact]
    public void ReadingsThatLoseTheLastLetterDoNotCount()
    {
        int reads = 0;
        using var text = new OpenableText("crate", (_, _) => Words(reads++ % 2 == 0 ? "crate" : "crates"));
        using var vision = Vision(text);
        using var frame = Fixture("crate_wrong-filter.png");
        Assert.Null(vision.Find(frame, "search"));
    }

    [Fact]
    public void ADialogWithAnotherTitleHasToAskToOpen()
    {
        using var frame = Fixture("crate_ui_15.png");
        Cv2.Rectangle(frame, new Rect(1500, 515, 440, 60), Scalar.Black, -1); // "Open Crates"
        string prompt = "Sell x1 [Workshop Present]?";
        using var text = new OpenableText("present", (_, _) => Words(prompt));
        using var vision = Vision(text);
        Assert.Null(vision.Find(frame, "dialog"));
        prompt = "Open x1 [Workshop Present]?";
        Assert.NotNull(vision.Find(frame, "dialog"));
        prompt = "unreadable"; // For a moment.
        Assert.NotNull(vision.Find(frame, "dialog"));
        using var world = new Mat(frame.Size(), frame.Type(), Scalar.Black);
        Assert.Null(vision.Find(world, "dialog"));
        Assert.Null(vision.Find(frame, "dialog")); // The next dialog has to ask as well.
    }

    [Theory]
    [InlineData("workshop present", true)]
    [InlineData("Workshop Present|", true)]
    [InlineData("workshoppresentl", true)]
    [InlineData("workshop presents", false)]
    [InlineData("present", false)]
    public void TheCursorIsNotALetter(string shown, bool matches)
    {
        using var text = new OpenableText("workshop present", (_, _) => []);
        Assert.Equal(matches, text.Matches(shown));
    }

    [Theory]
    [InlineData("  Workshop   Present ", "workshop present")]
    [InlineData("strongbox", "strongbox")]
    [InlineData("a", null)]
    [InlineData("", null)]
    [InlineData("santa's", null)] // Not on every keyboard under the same key.
    [InlineData("a text that is much longer than the search field", null)]
    public void OnlyTextThatCanBeTypedIsAccepted(string typed, string? expected) => Assert.Equal(expected, OpenableText.Usable(typed));
}
