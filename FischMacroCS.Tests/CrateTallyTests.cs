using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class CrateTallyTests
{
    private const int Width = 616, Height = 548; // Notification region at 1369 pixels.

    /// <summary>A recognized line that ends at the notification's right margin.</summary>
    private static AppraisalTextReader.Word[] Line(string text, int y, int right = 591)
    {
        int width = text.Length * 8;
        return [new(text, new Rect(right - width, y, width, 18))];
    }

    private static List<CrateRewardReader.Item>? Newest(params AppraisalTextReader.Word[][][] views)
    {
        using var region = new Mat(Height, Width, MatType.CV_8UC3, Scalar.Black);
        int next = 0;
        return CrateRewardReader.ReadNewest(region, 1369, (_, _) => views[Math.Min(next++, views.Length - 1)]);
    }

    [Fact]
    public void OnlyTheNewestOfTwoNotificationsIsRead()
    {
        var items = Newest([Line("Opened Giant Holly Bait Crate", 398), Line("x6 Garbage (Bait)", 423),
            Line("e ed-Giant-leicled-Bait-Crate", 448), Line("x2 Worm (Bait)", 474)]);
        Assert.Equal([new("Worm (Bait)", 2)], items);
    }

    [Fact]
    public void SeveralItemLinesAreReadInOrder()
    {
        var items = Newest([Line("Opened Bait Crate", 398), Line("x12 Worm (Bait)", 423), Line("Trout", 448), Line("+1,377 CS", 474)]);
        Assert.Equal([new("Worm (Bait)", 12), new("Trout", 1), new("C$", 1377)], items);
    }

    [Fact]
    public void ACrateWithoutAnItemLineIsReadableButEmpty() =>
        Assert.Empty(Newest([Line("Opened Giant Mastered Bloop Cosmetic Crate", 468)])!);

    [Fact]
    public void TextWithoutAnOpenedHeadingIsNotAReward()
    {
        Assert.Null(Newest([[]]));
        Assert.Null(Newest([Line("Are you sure?", 413, 574)]));
        Assert.Null(Newest([Line("Fischmas rod!", 200), Line("x2 Worm (Bait)", 474)]));
    }

    [Fact]
    public void ViewsOutvoteALostCountAndAMisreadName()
    {
        var items = Newest(
            [Line("Opened Bait Crate", 448), Line("x5 (nstant Catcher (Bait)", 474)],
            [Line("Opened Bait Crate", 448), Line("Instant Catcher (Bait)", 474)],
            [Line("Opened Bait Crate", 448), Line("x5 Instant Catcher (Bait)", 474)],
            [Line("nothing useful", 474)]);
        Assert.Equal([new("Instant Catcher (Bait)", 5)], items);
    }

    [Theory]
    [InlineData("+185 cs", "C$", 185)]
    [InlineData("x6 Soper Fiak.es (Bait)", "Super Flakes (Bait)", 6)]
    [InlineData("x3 (nstant Catcher (Balt)", "Instant Catcher (Bait)", 3)]
    [InlineData("x6SeaweeU(Bäit)", "Seaweed (Bait)", 6)]
    [InlineData("+92 C", "C$", 92)]
    [InlineData("+52 Peppermints", "Peppermints", 52)]
    [InlineData("+1,208 Pepperrnints", "Peppermints", 1208)]
    [InlineData("+33 'Pepper mints", "Peppermints", 33)]
    [InlineData("+28 Peeppernnints", "Peppermints", 28)]
    [InlineData("x2 Peppermint Mocha", "Peppermint Mocha", 2)]
    [InlineData("Snowball Pufferflsh", "Snowball Pufferfish", 1)]
    [InlineData("Christmas Lights", "Christmas Lights", 1)]
    [InlineData("+63 0", "C$", 63)]
    [InlineData("x5 SharkHead (Bai0", "Shark Head (Bait)", 5)]
    [InlineData("x2 Seaweed (Baitb", "Seaweed (Bait)", 2)]
    [InlineData("6 RapidCatcher(Baifb", "Rapid Catcher (Bait)", 6)]
    [InlineData("3 Fish Head (Bai0", "Fish Head (Bait)", 3)]
    [InlineData("x4 Fish Head", "Fish Head (Bait)", 4)]
    [InlineData("Abyssacud{", "Abyssacuda", 1)]
    [InlineData("Minnow", "Minnow", 1)] // Also a bait.
    [InlineData("Mahi Mahi", "Mahi Mahi", 1)]
    [InlineData("Baitfish", "Baitfish", 1)] // Not in the list of known fish.
    [InlineData("x4 Moon Berry (Bait)", "Moon Berry (Bait)", 4)] // Not in the list of known baits.
    public void MisreadItemsAreCorrected(string text, string name, int count) =>
        Assert.Equal([new(name, count)], Newest([Line("Opened Bait Crate", 448), Line(text, 474)]));

    [Fact]
    public void ARowThatNoViewCanReadIsReportedInsteadOfLost()
    {
        var region = new[] { Line("Opened Common Crate", 409), Line("+270 C$", 434), Line("Minnow", 474) };
        Assert.Equal([new("C$", 270), new("Unread item", 1, false), new("Minnow", 1)],
            Newest(region, region, region, region, region, region, region, region, []));
    }

    [Fact]
    public void SeveralOfOneFishAreAllCounted()
    {
        AppraisalTextReader.Word[][] View(string text) => [Line("Opened Common Crate", 448), Line(text, 474)];
        Assert.Equal([new("White Bass", 2)], Newest(View("x2 White Bass")));
        // Half of the views lose the amount.
        Assert.Equal([new("White Bass", 2)], Newest(View("x2 White Bass"), View("White Bass"), View("x2 White Bass"), View("White Bass")));
    }

    [Fact]
    public void ALostLowestRowIsReportedInsteadOfLost() =>
        Assert.Equal([new("C$", 114), new("Unread item", 1, false)], Newest([Line("Opened Common Crate", 428), Line("+114 C$", 454)]));

    [Fact]
    public void PeppermintsAlwaysHaveAnAmount()
    {
        AppraisalTextReader.Word[][] View(string text) => [Line("Opened Workshop Present", 448), Line(text, 474)];
        // The sign is read as a digit in one kind of view.
        Assert.Equal([new("Peppermints", 52)], Newest(View("+52 Peppermints"), View("+52 Peppermints"), View("452 Peppermints"), View("+52 Peppermints"), View("+52 Peppermints"), View("452 Peppermints")));
        Assert.All(Newest(View("Peppermints"))!, i => Assert.False(i.Certain));
        // The last ones float by below the list in large letters.
        Assert.Equal([new("Peppermints", 69), new("Sugar Cookie", 1)],
            Newest([Line("Opened Workshop Present", 428), Line("+69 Peppermints", 454), Line("Sugar Cookie", 474), Line("+20 Peppermints", 514)]));
    }

    [Fact]
    public void AnAmountThatMayHaveLostADigitIsUncertain()
    {
        AppraisalTextReader.Word[][] View(string text) => [Line("Opened Bait Crate", 448), Line(text, 474)];
        Assert.All(Newest(View("x15 Worm (Bait)"), View("5 Worm (Bait)"))!, i => Assert.False(i.Certain));
    }

    [Theory]
    [InlineData("x9 Minnow (Bait)", "39 Minnow (Bait)", "Minnow (Bait)", 9)]
    [InlineData("+5,029 C$", "45,029 C$", "C$", 5029)]
    public void ASignThatIsReadAsADigitIsNotPartOfTheAmount(string right, string wrong, string name, int count)
    {
        AppraisalTextReader.Word[][] View(string text) => [Line("Opened Bait Crate", 448), Line(text, 474)];
        Assert.Equal([new(name, count)], Newest(View(right), View(right), View(wrong), View(right), View(right), View(wrong)));
        // The sign was only seen in one kind of view, so the longer amount can be the right one.
        Assert.All(Newest(View(right), View(wrong), View(wrong), View(right), View(wrong), View(wrong))!, i => Assert.False(i.Certain));
    }

    [Theory]
    [InlineData("Hadd cak", "Haddock")]
    [InlineData("Gudp.eot", "Gudgeon")]
    public void AFishThatIsProbablyMisreadIsCorrectedButUncertain(string text, string name) =>
        Assert.Equal([new(name, 1, false)], Newest([Line("Opened Common Crate", 448), Line(text, 474)]));

    [Fact]
    public void AnEarlierLookOnlyCompletesTheSameReward()
    {
        List<CrateRewardReader.Item> latest = [new("C$", 1, false), new("Unread bait", 1, false), new("Cod", 1)];
        Assert.Equal([new("C$", 68), new("Worm (Bait)", 5), new("Cod", 1)], CrateRewardReader.Complete(latest, [new("C$", 68), new("Worm (Bait)", 5), new("Cod", 1)]));
        Assert.Equal(latest, CrateRewardReader.Complete(latest, [new("C$", 68), new("Worm (Bait)", 5), new("Carp", 1)]));
        Assert.Equal(latest, CrateRewardReader.Complete(latest, [new("C$", 68), new("Cod", 1)]));
        Assert.Equal([new("Worm (Bait)", 5, false)], CrateRewardReader.Complete([new("Worm (Bait)", 5)], [new("Worm (Bait)", 61)]));
    }

    [Fact]
    public void TheTwoCurrenciesAreNotMixedUp()
    {
        AppraisalTextReader.Word[][] View(string text) => [Line("Opened Shady Crate", 448), Line(text, 474)];
        var (shady, common) = (View("+60 S$"), View("+60 C$"));
        Assert.Equal([new("S$", 60)], Newest(shady));
        Assert.Equal([new("C$", 60)], Newest(common));
        // Any view that sees the other letter, or none that sees it at all, leaves the currency open.
        Assert.Equal([new("S$", 60, false)], Newest(shady, common, shady, shady, shady, shady, shady));
        Assert.Equal([new("C$", 60, false)], Newest(common, shady, common, common, common, common, common));
        Assert.All(Newest(View("+60 $"))!, i => Assert.False(i.Certain));
        Assert.All(Newest(View("+60 5$"))!, i => Assert.False(i.Certain));
        Assert.All(Newest(View("+60 S"))!, i => Assert.False(i.Certain));
        // The same money floating by below the list is not another item.
        Assert.Equal([new("S$", 60)], Newest([Line("Opened Shady Crate", 448), Line("+60 S$", 474), Line("+60 S$", 514)]));
    }

    [Fact]
    public void AMisreadItemIsNotAHeading()
    {
        AppraisalTextReader.Word[][] View(string second) => [Line("Opened Common Crate", 414), Line("+365 C$", 434), Line(second, 454), Line("White Bass", 474)];
        var right = View("x6 Minnow (Bait)");
        Assert.Equal([new("C$", 365), new("Minnow (Bait)", 6), new("White Bass", 1)], Newest(View("x6 Minnow Crate"), right, right, View("x6 Minnow Crate"), right, right, right, []));
    }

    [Fact]
    public void ARewardThatIsStillMovingInIsNotEmpty()
    {
        AppraisalTextReader.Word[][] view = [Line("Opened Thankful Bait Crate", 470), Line("(Bait)", 494)];
        Assert.False(Assert.Single(Newest(view)!).Certain);
    }

    [Fact]
    public void RowsThatOnlyOneLookShowsAreKept()
    {
        CrateRewardReader.Item money = new("C$", 365), minnow = new("Minnow (Bait)", 6), worm = new("Worm (Bait)", 2), bass = new("White Bass", 1), trout = new("Trout", 1),
            unread = new("Unread item", 1, false);
        // A later look that lost the upper rows. The earlier one is complete, so nothing is left unread.
        Assert.Equal([money, minnow, worm, bass, trout], CrateRewardReader.Merge([bass, unread], [money, minnow, worm, bass, trout]));
        Assert.Equal([money, minnow, worm, bass], CrateRewardReader.Merge([minnow, worm, bass], [money, minnow, unread]));
        // Nothing in common: these can be two rewards.
        Assert.Equal([trout], CrateRewardReader.Merge([trout], [money, minnow]));
        Assert.Equal([money, minnow], CrateRewardReader.Merge([trout with { Certain = false }], [money, minnow]));
        // One look saw items and the other none.
        Assert.Equal([trout with { Certain = false }], CrateRewardReader.Merge([], [trout]));
        Assert.Equal([trout], CrateRewardReader.Merge([trout], []));
        // The same rows with one amount that differs stay in place, and that amount is uncertain.
        Assert.Equal([money, worm with { Certain = false }, bass], CrateRewardReader.Merge([worm, bass], [money, worm with { Count = 21 }, bass]));
    }

    [Fact]
    public void AWorseLastLookDoesNotReplaceAnEarlierOne()
    {
        AppraisalTextReader.Word[][] List(params string[] items) =>
            [Line("Opened Common Crate", 474 - 20 * items.Length), .. items.Select((item, i) => Line(item, 474 - 20 * (items.Length - 1 - i)))];
        var looks = new Dictionary<int, AppraisalTextReader.Word[][]>
        {
            [10] = List("x5 Flakes (Bait)"), [20] = List("+365 C$", "x6 Minnow (Bait)", "White Bass"), [30] = List("e t s", "k W", "White Bass"),
            [40] = List("+77 S$"), [50] = [Line("Opened Shady Crate", 468)],
        };
        using var tally = new CrateTally((image, _) => looks.GetValueOrDefault(Look(image), []));
        void Open(params int[] numbers)
        {
            tally.Opened();
            foreach (int look in numbers)
            {
                using var frame = new Mat(1369, 2400, MatType.CV_8UC3, Scalar.Black);
                Cv2.Rectangle(frame, new Rect(2000, 800, look, 1), Scalar.White, -1);
                tally.Reward(frame);
            }
        }
        Open(10); Open(10, 20, 30); Open(40, 50); Open(40);
        string summary = tally.Summary()!.ReplaceLineEndings("\n");
        Assert.Contains("Items obtained\n  365 C$\n  154 S$\n", summary);
        Assert.Contains("  6 × Minnow (Bait)\n  5 × Flakes (Bait)\n  1 × White Bass", summary);
        Assert.DoesNotContain("did not list", summary);
    }
    [Fact]
    public void AnEarlierLookAtTheStackBeforeIsNotUsed()
    {
        AppraisalTextReader.Word[][] Bait(string item) => [Line("Opened Bait Crate", 448), Line(item, 474)];
        var looks = new Dictionary<int, AppraisalTextReader.Word[][]>
        {
            [10] = Bait("x4 Worm (Bait)"), [20] = Bait("Worm (Bait)"), [30] = Bait("x6 Seaweed (Bait)"), [40] = Bait("Seaweed (Bait)"),
        };
        using var tally = new CrateTally((image, _) => looks.GetValueOrDefault(Look(image), []));
        void Open(params int[] numbers)
        {
            tally.Opened();
            foreach (int look in numbers)
            {
                using var frame = new Mat(1369, 2400, MatType.CV_8UC3, Scalar.Black);
                Cv2.Rectangle(frame, new Rect(2000, 800, look, 1), Scalar.White, -1);
                tally.Reward(frame);
            }
        }
        Open(10); Open(10, 20); Open(30, 40);
        string summary = tally.Summary()!;
        Assert.Contains("6 × Seaweed (Bait)", summary);
        Assert.Contains("5 × Worm (Bait)", summary); // 4 of the first stack, and an unreadable amount.
        Assert.Contains("1 item line could not be read for sure, so its amount is an estimate", summary);
    }

    [Theory]
    [InlineData("D i s (Bai", "Unread bait")]
    [InlineData("eoa", "Unread item")]
    [InlineData("Reel in the rare Twinkling Shark, with better chances while using a$58 CS", "Unread item")]
    public void NoiseIsNotReportedAsAnItem(string text, string name) =>
        Assert.Equal([new(name, 1, false)], Newest([Line("Opened Bait Crate", 448), Line(text, 474)]));

    [Fact]
    public void AnAmountThatTheViewsDisagreeOnIsMarkedUncertain()
    {
        AppraisalTextReader.Word[][] View(string text) => [Line("Opened", 448, 425), Line(text, 474)];
        var plain = View("Squid (Bait)");
        Assert.Equal([new("Squid (Bait)", 1, false)], Newest(plain, plain, View("x49 Squid (Bait)"), plain, View("x10 Squid (Bait)"), plain, plain, plain, []));
        // Seen once and never contradicted: an estimate, unless it looks like added digits.
        Assert.Equal([new("Squid (Bait)", 6, false)], Newest(plain, View("x6 Squid (Bait)"), plain, plain, plain, plain, plain, plain, []));
        Assert.Equal([new("Squid (Bait)", 1, false)], Newest(plain, View("x49 Squid (Bait)"), plain, plain, plain, plain, plain, plain, []));
        // A closer look at the row settles it.
        Assert.Equal([new("Squid (Bait)", 6)], Newest(plain, View("x6 Squid (Bait)"), plain, plain, plain, plain, plain, plain, [Line("x6 Squid (Bait)", 20)]));
    }

    [Fact]
    public void ALostBaitAmountIsReadFromTheRowAloneOrMarkedUncertain()
    {
        AppraisalTextReader.Word[][] whole = [Line("Opened", 448, 425), Line("Seaweed (Bait)", 474)];
        Assert.Equal([new("Seaweed (Bait)", 5)], Newest(whole, whole, whole, whole, whole, whole, whole, whole, [Line("x5 Seaweed (Bait)", 20)]));
        Assert.Equal([new("Seaweed (Bait)", 1, false)], Newest(whole));
    }

    [Theory]
    [InlineData("Open x1 [Quality Bait Crate]?", "Quality Bait Crate", 1)]
    [InlineData("Open x94 (Bait Crate]?", "Bait Crate", 94)]
    [InlineData("Open xi fCommon Crate}?", "Common Crate", 1)]
    [InlineData("Open x1,204 [Carbon Crate]?", "Carbon Crate", 1204)]
    // The opening bracket is read as a digit or letter, and scenery distorts the name.
    [InlineData("Open x11Quality Bait Crate]?", "Quality Bait Crate", 1)]
    [InlineData("Open x1 '(Common Cratéj?", "Common Crate", 1)]
    [InlineData("Open x1fCarbbncCrate]?", "Carbon Crate", 1)]
    [InlineData("Open xd (Common Crate]?", "Common Crate", 1)]
    [InlineData("Open XIO (Common Crate]?", "Common Crate", 10)]
    [InlineData("Open x11 [Bait Crate]?", "Bait Crate", 11)]
    [InlineData("Open x2 [Moonlit Crate]?", "Moonlit Crate", 2)] // Not in the list of known crates.
    public void PromptGivesTheTypeAndCount(string text, string crate, int count)
    {
        using var prompt = new Mat(68, 684, MatType.CV_8UC3, Scalar.Black);
        Assert.Equal((crate, count), CrateRewardReader.ReadPrompt(prompt, 1369, (_, _) => [Line(text, 20)]));
    }

    // Each prompt and each look is a frame with a white strip of that many pixels, which every view keeps as black or white.
    private static int Look(Mat image)
    {
        using var gray = new Mat();
        Cv2.CvtColor(image, gray, ColorConversionCodes.BGR2GRAY);
        int white = Cv2.CountNonZero(gray);
        return Math.Min(white, image.Rows * image.Cols - white);
    }

    [Fact]
    public void SummaryAddsUpTheWholeRun()
    {
        var prompts = new List<string>(["Open x3 [Bait Crate]?", "Open x1 [Common Crate]?", "Open x2 [Bait Crate]?", "Open x1 [Bait Crate]?", "Open x1 [Bloop Cosmetic Crate]?"]);
        // The first stack's latest look is blank, so its earlier one is used. The third is never readable.
        AppraisalTextReader.Word[][] Bait(string item) => [Line("Opened Bait Crate", 448), Line(item, 474)];
        var rewards = new Dictionary<int, AppraisalTextReader.Word[][]>
        {
            [10] = Bait("x6 Worm (Bait)"), [20] = [], [30] = Bait("+377 C$"), [40] = [], [50] = Bait("x4 Worm (Bait)"), [60] = [Line("Opened Bloop Cosmetic Crate", 468)],
        };

        using var tally = new CrateTally((image, _) => image.Rows < 100 ? [Line(prompts[Look(image) - 1], 20)] : rewards.GetValueOrDefault(Look(image), []));
        int stack = 0;
        void Open(params int[] looks)
        {
            using (var dialog = new Mat(1369, 2400, MatType.CV_8UC3, Scalar.Black))
            {
                Cv2.Rectangle(dialog, new Rect(1200, 600, ++stack, 1), Scalar.White, -1);
                tally.Confirming(dialog);
            }
            tally.Opened();
            foreach (int look in looks)
            {
                using var frame = new Mat(1369, 2400, MatType.CV_8UC3, Scalar.Black);
                Cv2.Rectangle(frame, new Rect(2000, 800, look, 1), Scalar.White, -1);
                tally.Reward(frame);
            }
        }
        Assert.Null(tally.Summary());
        Open(10, 20); Open(30); Open(40); Open(50); Open(60);
        string summary = tally.Summary()!.ReplaceLineEndings("\n");
        Assert.StartsWith("Opened 8 crates from 5 stacks.", summary);
        Assert.Contains("Crates opened\n  6 × Bait Crate\n  1 × Bloop Cosmetic Crate\n  1 × Common Crate", summary);
        Assert.Contains("Items obtained\n  377 C$\n  10 × Worm (Bait)", summary);
        Assert.Contains("items from 1 stack could not be read", summary);
        Assert.Contains("did not list an item for 1 stack.", summary);
    }

    [Fact]
    public void ASummaryOfOtherItemsNamesThem()
    {
        var prompts = new List<string>(["Open x22 [Workshop Present]?", "Open x1 [Holiday Present]?", "nothing readable"]);
        var rewards = new Dictionary<int, AppraisalTextReader.Word[][]>
        {
            // "Opened" is lost in the first heading. Only the name of what was opened tells that it is one.
            [10] = [Line("Big Mastered Workshop Present", 448), Line("x6 Worm (Bait)", 474)],
            [20] = [Line("Opened Holiday Present", 448), Line("+377 C$", 474)],
            [30] = [Line("Giant Workshop Present", 448), Line("x4 Worm (Bait)", 474)],
        };
        using var tally = new CrateTally((image, _) => image.Rows < 100 ? [Line(prompts[Look(image) - 1], 20)] : rewards.GetValueOrDefault(Look(image), []), "present");
        for (int stack = 1; stack <= 3; stack++)
        {
            using var dialog = new Mat(1369, 2400, MatType.CV_8UC3, Scalar.Black);
            Cv2.Rectangle(dialog, new Rect(1200, 600, stack, 1), Scalar.White, -1);
            tally.Confirming(dialog);
            tally.Opened();
            using var frame = new Mat(1369, 2400, MatType.CV_8UC3, Scalar.Black);
            Cv2.Rectangle(frame, new Rect(2000, 800, stack * 10, 1), Scalar.White, -1);
            tally.Reward(frame);
        }
        using var cell = new Mat(69, 69, MatType.CV_8UC3, Scalar.Black);
        tally.Skipped([cell]);
        string summary = tally.Summary()!.ReplaceLineEndings("\n");
        Assert.StartsWith("Opened 24 items from 3 stacks.", summary);
        Assert.Contains("Items opened\n  22 × Workshop Present\n  1 × Holiday Present\n  1 × Unread item type", summary);
        Assert.Contains("Items obtained\n  377 C$\n  10 × Worm (Bait)\n", summary);
        Assert.Contains("Stacks that could not be opened\n  1 × present", summary);
        Assert.DoesNotContain("could not be read", summary);
    }

    [Theory]
    [InlineData("Open x22 [Workshop Present]?", "Workshop Present", 22)]
    [InlineData("Open xi fStrongbox}?", "Strongbox", 1)]
    [InlineData("Open x1 [Santa's Gift]?", "Santa's Gift", 1)]
    public void ThePromptNamesOtherItems(string text, string item, int count)
    {
        using var prompt = new Mat(68, 684, MatType.CV_8UC3, Scalar.Black);
        Assert.Equal((item, count), CrateRewardReader.ReadPrompt(prompt, 1369, (_, _) => [Line(text, 20)]));
        Assert.True(CrateRewardReader.AsksToOpen(prompt, 1369, (_, _) => [Line(text, 20)]));
    }

    [Theory]
    [InlineData("Sell x22 [Workshop Present]?")]
    [InlineData("Are you sure?")]
    public void OnlyAPromptThatAsksToOpenCounts(string text)
    {
        using var prompt = new Mat(68, 684, MatType.CV_8UC3, Scalar.Black);
        Assert.False(CrateRewardReader.AsksToOpen(prompt, 1369, (_, _) => [Line(text, 20)]));
    }

    [Fact]
    public void SkippedStacksAreListedByTheirType()
    {
        AppraisalTextReader.Word[][] Label(params string[] words) => words.Select((w, i) => new[] { new AppraisalTextReader.Word(w, new Rect(10, 10 + 13 * i, 40, 10)) }).ToArray();
        int reads = 0;
        // Four views of each cell: a readable one, one that loses a word half of the time, and one that is never readable.
        AppraisalTextReader.Word[][][] views = [.. Enumerable.Repeat(Label("Thankful", "Bait", "Crate", "8Kg"), 4),
            Label("Bait", "Crate"), Label("Thankful", "Bait", "Crate"), Label("Bait", "Crate"), Label("Thankfui", "Bait", "Crate"), [], [], Label("Cra"), []];
        using var tally = new CrateTally((_, _) => views[reads++]);
        using var cell = new Mat(69, 69, MatType.CV_8UC3, Scalar.Black);
        tally.Skipped([cell, cell, cell]);
        string summary = tally.Summary()!.ReplaceLineEndings("\n");
        Assert.StartsWith("Opened 0 crates from 0 stacks.", summary);
        Assert.Contains("Stacks that could not be opened\n  2 × Thankful Bait Crate\n  1 × Unread crate type", summary);
    }

    [Fact]
    public void AStackThatWasNotOpenedIsNotCounted()
    {
        using var tally = new CrateTally((_, _) => []);
        tally.Opened(); tally.Opened(); tally.NotOpened();
        Assert.StartsWith("Opened 1 crate from 1 stack.", tally.Summary());
    }
}
