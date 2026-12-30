using FischMacroCS.Core;
using FischMacroCS.Native;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class CrateWorkflowTests
{
    [Fact]
    public void ReusedVisionSurvivesRepeatedInventoryClosureAndViewportChanges()
    {
        using var vision = Vision();
        using var inventory = Frame(14);
        using var reward = Frame(16);
        for (int pass = 0; pass < 12; pass++)
        {
            int height = pass % 2 == 0 ? 1369 : 1009;
            using var opened = new Mat();
            using var closed = new Mat();
            var size = new Size((int)Math.Round(inventory.Width * height / 1369.0), height);
            Cv2.Resize(inventory, opened, size);
            Cv2.Resize(reward, closed, size);
            Assert.NotNull(vision.Find(opened, "bag"));
            Assert.NotNull(vision.Find(opened, "item"));
            Assert.Null(vision.Find(closed, "bag"));
            Assert.NotNull(vision.Find(closed, "opened"));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.NotNull(vision.Find(opened, "bag"));
        }
    }

    [Theory]
    [InlineData("crate_ui_15.png", true)]
    [InlineData("crate_quantity-two.png", true)]
    [InlineData("crate_quantity-blank.png", false)]
    public void BatchQuantityAcceptsMultipleAndRejectsBlank(string file, bool expected)
    {
        using var frame = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
        using var vision = Vision();
        Assert.Equal(expected, vision.QuantityPresent(frame));
    }

    [Fact]
    public void CaptureAndRecognitionTimeCountTowardTheDeadline()
    {
        var clock = new Clock();
        int captures = 0;
        var result = CrateWorkflow.Run(new Game { LostKeys = int.MaxValue }, () =>
        {
            captures++;
            clock.Delay(2200, default); // Simulate slow capture/recognition work.
            return new Mat(100, 100, MatType.CV_8UC3, Scalar.Black);
        }, ms => clock.Delay(ms, default), _ => { }, _ => { }, (_, _) => { }, default, clock: clock);
        Assert.Equal(ActionOutcome.Unknown, result.Outcome);
        Assert.Contains("Inventory did not open", result.Evidence);
        // Three tries of two G presses: a dialog check, then a bag check and one bounded poll per press.
        Assert.InRange(captures, 3, 20);
    }

    [Fact]
    public void AlreadyEquippedLiveCrateIsRecognizedBeforeClicking()
    {
        using var frame = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "crate_selected_current.png"));
        using var vision = Vision();
        Assert.True(vision.Selected(frame, new Point(1645, 1083)));
        Assert.False(vision.Selected(frame, new Point(1577, 1083)));
    }
    // The outline and corners of a selected cell have the color of the crate's rarity: blue, purple, green or gray.
    [Theory]
    [InlineData("crate_selected_limited.png", 3440, 1369, 915, 3)]
    [InlineData("crate_selected_limited_white.png", 3440, 1369, 915, 0)] // With the white outline of the last click.
    [InlineData("crate_selected_quality.png", 3424, 1353, 895, 0)]
    [InlineData("crate_selected_common.png", 3440, 1369, 915, 0)] // Still lit up by the cursor.
    public void OnlyTheSelectedCellIsSelectedInAnyColor(string file, int width, int height, int top, int selected)
    {
        using var crop = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
        using var screen = new Mat(height, width, MatType.CV_8UC3, new Scalar(30, 20, 20));
        using (var place = new Mat(screen, new Rect(width / 2 - 330, top, crop.Width, crop.Height))) crop.CopyTo(place);
        foreach (int viewport in new[] { height, 1080, 1009 })
        {
            using var frame = new Mat();
            Cv2.Resize(screen, frame, new Size((int)Math.Round(width * viewport / (double)height), viewport), 0, 0, InterpolationFlags.Area);
            using var vision = Vision();
            var cells = Enumerable.Range(0, 27).Select(n => vision.Crate(frame, n)!.Value).ToArray();
            Assert.Equal([selected], Enumerable.Range(0, 27).Where(n => vision.Selected(frame, cells[n])));
            // A click on a label lands away from the middle of the cell.
            Assert.True(vision.Selected(frame, cells[selected] + new Point(0, viewport / 70)));
        }
    }
    [Theory]
    [InlineData("crate_reward_mutated.png")]
    [InlineData("crate_reward_silver.png")]
    [InlineData("crate_reward_long_name.png")]
    public void MutatedBaitCrateRewardIsRecognized(string fixture)
    {
        using var frame = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        using var vision = Vision();
        Assert.NotNull(vision.Find(frame, "opened"));
        Assert.NotNull(vision.Find(frame, "reward-word"));
    }
    [Fact]
    public void CurrentLiveRewardIsRecognized()
    {
        using var frame = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "crate_reward_current.png"));
        using var vision = Vision();
        Assert.NotNull(vision.Find(frame, "opened"));
        Assert.NotNull(vision.Find(frame, "reward-word"));
    }
    private static CrateVision Vision() => new(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Workflows"));
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3440, 1440)]
    [InlineData(3840, 2160)]
    public void LongRewardStaysPairedAcrossViewportShapes(int width, int height)
    {
        using var source = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "crate_reward_long_name.png"));
        using var scaled = new Mat();
        Cv2.Resize(source, scaled, new Size((int)Math.Round(source.Width * height / (double)source.Height), height));
        using var frame = new Mat(height, width, MatType.CV_8UC3, Scalar.Black);
        int copyWidth = Math.Min(width, scaled.Width);
        using var sourceRegion = new Mat(scaled, new Rect(scaled.Width - copyWidth, 0, copyWidth, height));
        using var target = new Mat(frame, new Rect(width - copyWidth, 0, copyWidth, height));
        sourceRegion.CopyTo(target);
        using var vision = Vision();
        var opened = vision.Find(frame, "opened");
        var crate = vision.Find(frame, "reward-word");
        Assert.NotNull(opened); Assert.NotNull(crate);
        Assert.True(crate.Value.X > opened.Value.X);
        Assert.InRange(Math.Abs(crate.Value.Y - opened.Value.Y), 0, height * .012);
    }

    private static Mat Frame(int n) => Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", $"crate_ui_{n}.png"));

    [Theory]
    [InlineData("quantity-two")]
    [InlineData("quantity-blank")]
    [InlineData("wrong-filter")]
    [InlineData("fish-search")]
    public void OtherRecordedStatesCannotAuthorizeOpeningOrEmptySuccess(string name)
    {
        using var vision = Vision();
        using var frame = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", $"crate_{name}.png"));
        Assert.Null(vision.Find(frame, "one"));
        Assert.Null(vision.Find(frame, "opened"));
        Assert.False(vision.Empty(frame));
        if (name is "wrong-filter" or "fish-search") Assert.Null(vision.Find(frame, "search"));
        if (name == "fish-search") Assert.Null(vision.Find(frame, "item"));
    }

    [Fact]
    public void BlankResultGridRequiresTheVerifiedFilterAndVisibleBag()
    {
        using var vision = Vision(); using var frame = Frame(14);
        Cv2.Rectangle(frame, new Rect(1400, 1000, 640, 270), Scalar.Black, -1);
        Assert.True(vision.Empty(frame));
        Cv2.Rectangle(frame, new Rect(1720, 950, 300, 45), Scalar.Black, -1);
        Assert.False(vision.Empty(frame));
    }

    [Theory]
    [InlineData(1369)]
    [InlineData(1080)]
    [InlineData(1009)]
    public void RecordedStatesAreRecognizedAtSupportedHeights(int height)
    {
        using var vision = Vision();
        Assert.Empty(vision.MissingTemplates());
        foreach (var (n, names) in new[] { (14, new[] { "bag", "search", "item" }),
            (15, new[] { "dialog", "one", "yes" }), (16, new[] { "opened", "reward-word" }) })
        {
            using var source = Frame(n); using var frame = new Mat();
            Cv2.Resize(source, frame, new Size((int)Math.Round(source.Width * height / 1369.0), height));
            foreach (string name in names) Assert.True(vision.Find(frame, name).HasValue, $"{n}, {name}, {height}, crate={vision.Find(frame, "reward-word")}");
            Assert.False(vision.Empty(frame));
            if (n == 14)
            {
                Assert.True(vision.Selected(frame, new Point((int)(1580 * height / 1369.0), (int)(1045 * height / 1369.0))));
                Assert.False(vision.Selected(frame, new Point((int)(1515 * height / 1369.0), (int)(1045 * height / 1369.0))));
                Assert.Null(vision.Find(frame, "dialog"));
                Assert.Null(vision.Find(frame, "opened"));
            }
            if (n == 15) Assert.Null(vision.Find(frame, "opened"));
            if (n == 16) Assert.Null(vision.Find(frame, "dialog"));
        }
    }

    [Theory]
    [InlineData("crate_inventory_current.png")]
    [InlineData("crate_inventory_native.png")]
    [InlineData("crate_inventory_dense.png")]
    [InlineData("crate_inventory_79_stacks.png")]
    public void CurrentInventoryLayoutIsRecognized(string file)
    {
        using var frame = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
        using var vision = Vision();
        Assert.NotNull(vision.Find(frame, "bag"));
        Assert.NotNull(vision.Find(frame, "search"));
        Assert.NotNull(vision.Find(frame, "item"));
        Assert.False(vision.Empty(frame));
    }
    [Theory]
    [InlineData(1353)]
    [InlineData(1080)]
    [InlineData(1009)]
    public void Dense79StackInventoryFindsACrateInsideTheGrid(int height)
    {
        using var source = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "crate_inventory_79_stacks.png"));
        using var frame = new Mat();
        double scale = height / 1353.0;
        Cv2.Resize(source, frame, new Size((int)Math.Round(source.Width * scale), height));
        using var vision = Vision();
        Assert.NotNull(vision.Find(frame, "search"));
        var item = vision.Find(frame, "item");
        Assert.NotNull(item);
        Assert.InRange(item.Value.X, (int)(1400 * scale), (int)(2020 * scale));
        Assert.InRange(item.Value.Y, (int)(990 * scale), (int)(1265 * scale));
        Assert.False(vision.Empty(frame));
        Assert.Null(vision.Find(frame, "dialog"));
        Assert.Null(vision.Find(frame, "opened"));
    }

    public static TheoryData<string, int, int, int> InventoryCells => new()
    {
        // Fixture, then the first occupied cell's center and the pitch, read off the image by eye.
        { "crate_ui_14.png", 1446, 1039, 69 },
        { "crate_inventory_current.png", 1444, 1090, 69 },
        { "crate_inventory_79_stacks.png", 1437, 1022, 69 },
        { "crate_selected_current.png", 1437, 1074, 69 },
    };

    [Theory]
    [MemberData(nameof(InventoryCells))]
    public void CratesArePickedCellByCellInReadingOrder(string file, int x, int y, int pitch)
    {
        using var frame = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
        using var vision = Vision();
        for (int cell = 0; cell < 27; cell++)
        {
            var point = vision.Crate(frame, cell);
            Assert.NotNull(point);
            Assert.InRange(point.Value.X, x + cell % 9 * pitch - 12, x + cell % 9 * pitch + 12);
            Assert.InRange(point.Value.Y, y + cell / 9 * pitch - 12, y + cell / 9 * pitch + 12);
        }
        Assert.Null(vision.Crate(frame, 27));
    }

    [Theory]
    [InlineData("crate_wrong-filter.png")]
    [InlineData("crate_fish-search.png")]
    [InlineData("crate_ui_15.png")]
    public void NothingIsPickedWithoutTheCrateFilter(string file)
    {
        using var frame = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
        using var vision = Vision();
        Assert.Null(vision.Crate(frame, 0));
    }

    [Fact]
    public void OpeningAStackChangesTheContentsButAMovingSceneDoesNot()
    {
        using var vision = Vision();
        using var frame = Frame(14);
        using var before = vision.Contents(frame)!;
        using var dimmed = new Mat();
        Cv2.AddWeighted(frame, 1, frame, 0, 6, dimmed); // Scenery showing faintly through the panel.
        using var same = vision.Contents(dimmed)!;
        Assert.False(vision.ContentsChanged(before, same));
        // The first stack is gone and the rest moved up one cell.
        using var shifted = frame.Clone();
        using (var from = new Mat(frame, new Rect(1481, 1005, 552, 67)))
        using (var to = new Mat(shifted, new Rect(1412, 1005, 552, 67))) from.CopyTo(to);
        using var after = vision.Contents(shifted)!;
        Assert.True(vision.ContentsChanged(before, after));
        // Only the last visible cell changed.
        using var last = frame.Clone();
        Cv2.Rectangle(last, new Rect(1964, 1143, 67, 67), Scalar.Black, -1);
        using var lastContents = vision.Contents(last)!;
        Assert.True(vision.ContentsChanged(before, lastContents));
    }

    [Fact]
    public void SceneryBehindAnEmptyPanelDoesNotHideThatItIsEmpty()
    {
        using var vision = Vision(); using var frame = Frame(14);
        Cv2.Rectangle(frame, new Rect(1400, 1000, 640, 270), Scalar.All(70), -1);
        Assert.True(vision.Empty(frame));
        Assert.Null(vision.Crate(frame, 0));
    }

    private enum Screen { World, Bag, Dialog }

    /// <summary>A small model of the game: a filtered bag of stacks, one held item and the Open Crates dialog.</summary>
    private sealed class Game : ICrateVision
    {
        public static readonly Point Center = new(50, 65), Field = new(50, 57), Commit = new(50, 40), Yes = new(20, 57), No = new(80, 57);
        public readonly List<string> Stacks = [];
        public readonly List<string> Actions = [];
        public Screen Screen = Screen.World;
        public string? Held, Quantity;
        public bool Missing, Filtered, Focused, EnterKeepsFocus;
        public string Search = "";
        public int Yeses, Opened, LostKeys, LostWorldClicks, LostYeses;
        public bool OpeningDoesNothing, FieldRejectsText, SearchFails, HiddenButtons;
        public string? Unopenable;
        public Func<string, bool> Unselectable = _ => false;
        public Action? AfterOpening;

        public string[] MissingTemplates() => Missing ? ["bag"] : [];
        public Point? Find(Mat frame, string name) => (Screen, name) switch
        {
            (Screen.Bag, "bag") => new Point(10, 10),
            (Screen.Bag, "search") when Filtered => new Point(58, 11),
            (Screen.Dialog, "dialog") => new Point(50, 40),
            (Screen.Dialog, "yes") when !HiddenButtons => Yes,
            _ => null
        };
        private static Point Cell(int index) => new(100 + index, 80);
        public Point? Crate(Mat frame, int skip) => Screen == Screen.Bag && Filtered && skip < Stacks.Count ? Cell(skip) : null;
        public bool Selected(Mat frame, Point item) => Screen == Screen.Bag && item.X - 100 is var i && i >= 0 && i < Stacks.Count && Stacks[i] == Held && !Unselectable(Held);
        public bool Empty(Mat frame) => Screen == Screen.Bag && Filtered && Stacks.Count == 0;
        public bool QuantityPresent(Mat frame) => Screen == Screen.Dialog && !string.IsNullOrEmpty(Quantity);
        public Mat? Contents(Mat frame)
        {
            if (Screen != Screen.Bag) return null;
            var contents = new Mat(1, 64, MatType.CV_8UC1, Scalar.Black);
            for (int i = 0; i < Stacks.Count; i++) contents.Set(0, i, (byte)(Stacks[i].GetHashCode() & 255));
            return contents;
        }
        public bool ContentsChanged(Mat before, Mat after) => Cv2.Norm(before, after) > 0;

        public void Key(char key)
        {
            Actions.Add("key " + key);
            if (LostKeys > 0) { LostKeys--; return; }
            if (key == '\r') { Focused &= EnterKeepsFocus; return; }
            if (Focused) { Search += key; Filtered = false; return; }
            if (Screen == Screen.Dialog) return;
            Screen = Screen == Screen.Bag ? Screen.World : Screen.Bag;
        }
        public void Click(Point p)
        {
            Actions.Add($"click {p.X},{p.Y}");
            Focused = Screen == Screen.Bag && p.X == 58;
            if (Screen == Screen.Bag && p.X >= 100) Held = Held == Stacks[p.X - 100] ? null : Stacks[p.X - 100];
            else if (Screen == Screen.World && p == Center && Held != null && Held != Unopenable)
            {
                if (LostWorldClicks > 0) { LostWorldClicks--; return; }
                Screen = Screen.Dialog; Quantity = FieldRejectsText ? "" : "1";
            }
            else if (Screen == Screen.Dialog && p == No) Screen = Screen.World;
            else if (Screen == Screen.Dialog && p == Yes)
            {
                Yeses++;
                if (LostYeses > 0) { LostYeses--; return; }
                Screen = Screen.World;
                if (OpeningDoesNothing) return;
                Opened++; Stacks.Remove(Held!); Held = null; AfterOpening?.Invoke();
            }
        }
        public void Type(string text)
        {
            Actions.Add("type " + text);
            if (Screen == Screen.Bag) { Search = text; Filtered = !SearchFails; }
            else if (Screen == Screen.Dialog && !FieldRejectsText) Quantity = text;
        }
    }

    private static (WorkflowResult Result, long Milliseconds) Play(Game game, int limit = 999, ICrateObserver? observer = null, string search = CrateWorkflow.CrateSearch)
    {
        var clock = new Clock();
        var result = CrateWorkflow.Run(game, () => { clock.Delay(30, default); return new Mat(100, 100, MatType.CV_8UC3, Scalar.Black); },
            ms => clock.Delay(ms, default), game.Click, game.Key, (text, _) => game.Type(text), default, clock: clock, limit: limit, observer: observer, search: search);
        return (result, clock.Timestamp);
    }

    private static Game WithStacks(int count)
    {
        var game = new Game();
        for (int i = 0; i < count; i++) game.Stacks.Add("stack " + i);
        return game;
    }

    [Fact]
    public void OpensEveryStackUntilTheInventoryIsEmptyWithoutLongWaits()
    {
        var game = WithStacks(20);
        var (result, milliseconds) = Play(game);
        Assert.Equal(ActionOutcome.ConfirmedSuccess, result.Outcome);
        Assert.StartsWith("Empty inventory", result.Evidence);
        Assert.True(result.RewardClaimed);
        Assert.Equal(20, game.Opened);
        Assert.Equal(20, game.Yeses);
        Assert.Equal(Screen.World, game.Screen);
        Assert.Single(game.Actions, "type crate"); // The filter is typed once, not once per stack.
        Assert.Equal(20, game.Actions.Count(a => a == "type " + CrateWorkflow.StackQuantityRequest));
        // The workflow's own waiting, with a game that reacts at once and 30 ms captures.
        Assert.InRange(milliseconds / 20, 0, 2500);
    }

    private sealed class Log : ICrateObserver
    {
        public readonly List<string> Events = [];
        public void Confirming(Mat frame) => Events.Add("confirming");
        public void Opened() => Events.Add("opened");
        public void Reward(Mat frame) => Events.Add("reward");
        public void NotOpened() => Events.Add("not opened");
        public void Skipped(IReadOnlyList<Mat> cells) => Events.Add($"skipped {cells.Count}");
    }

    [Theory]
    [InlineData(999)]
    [InlineData(3)]
    public void EveryOpenedStackIsShownToTheObserverWithItsReward(int limit)
    {
        var log = new Log();
        Play(WithStacks(3), limit, log);
        // Each stack: its dialog, then at least two looks at the reward, except with a limit, where the run ends at once.
        var stacks = string.Join(' ', log.Events).Split("confirming", StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();
        Assert.Equal(3, stacks.Length);
        Assert.All(stacks[..2], s => Assert.Equal("opened reward reward", s));
        Assert.StartsWith("opened reward", stacks[2]);
    }

    [Fact]
    public void AnOpeningThatChangedNothingIsTakenBack()
    {
        var log = new Log();
        var game = WithStacks(6);
        game.OpeningDoesNothing = true;
        Play(game, observer: log);
        Assert.Equal(log.Events.Count(e => e == "opened"), log.Events.Count(e => e == "not opened"));
        Assert.DoesNotContain("reward", log.Events);
    }

    [Fact]
    public void StopsAtTheLimitAfterConfirmingTheLastStack()
    {
        var game = WithStacks(5);
        var (result, _) = Play(game, limit: 2);
        Assert.Equal(ActionOutcome.ConfirmedSuccess, result.Outcome);
        Assert.Equal(2, game.Opened);
        Assert.Equal(3, game.Stacks.Count);
        Assert.Equal(Screen.World, game.Screen);
    }

    [Theory]
    [InlineData("key")]
    [InlineData("world click")]
    [InlineData("yes")]
    public void OneLostInputDoesNotEndTheRun(string lost)
    {
        var game = WithStacks(4);
        if (lost == "key") game.LostKeys = 1;
        if (lost == "world click") game.LostWorldClicks = 1;
        if (lost == "yes") game.LostYeses = 1;
        var (result, _) = Play(game);
        Assert.Equal(ActionOutcome.ConfirmedSuccess, result.Outcome);
        Assert.Equal(4, game.Opened);
    }

    [Fact]
    public void AnUnopenableCrateIsSkippedAndReported()
    {
        var game = WithStacks(4);
        game.Unopenable = "stack 1";
        var (result, _) = Play(game);
        Assert.Equal(ActionOutcome.Unknown, result.Outcome);
        Assert.Equal("Opened 3 crate stack(s). 1 could not be opened.", result.Evidence);
        Assert.Equal(["stack 1"], game.Stacks);
        Assert.Equal(Screen.World, game.Screen);
    }

    [Fact]
    public void AnyOtherSearchTextIsTypedAndOpenedTheSameWay()
    {
        var game = WithStacks(5);
        var (result, _) = Play(game, search: "workshop present");
        Assert.Equal(ActionOutcome.ConfirmedSuccess, result.Outcome);
        Assert.EndsWith("opened 5 stack(s)", result.Evidence);
        Assert.Single(game.Actions, "type workshop present");
        Assert.DoesNotContain("type crate", game.Actions);
    }

    [Fact]
    public void ASearchThatFindsItemsWithoutADialogEndsBeforeUsingThemAllUp()
    {
        var game = WithStacks(9);
        game.LostWorldClicks = int.MaxValue;
        var (result, _) = Play(game, search: "totem");
        Assert.Equal(ActionOutcome.Unknown, result.Outcome);
        Assert.Contains("does not seem to find items that can be opened", result.Evidence);
        Assert.Equal(4, game.Actions.Count(a => a == $"click {Game.Center.X},{Game.Center.Y}")); // Two tries for each of two stacks.
        Assert.Equal(Screen.World, game.Screen);
    }

    [Theory]
    [InlineData(5)] // More in a row than the number of failures that ends a run.
    [InlineData(27)]
    public void CratesThatCannotBeSelectedDoNotKeepTheOthersClosed(int unselectable)
    {
        var game = WithStacks(unselectable + 4);
        game.Unselectable = s => int.Parse(s[6..]) < unselectable;
        var log = new Log();
        var (result, _) = Play(game, observer: log);
        Assert.Equal(ActionOutcome.Unknown, result.Outcome);
        Assert.Equal($"Opened 4 crate stack(s). {unselectable} could not be opened.", result.Evidence);
        Assert.Equal(unselectable, game.Stacks.Count);
        Assert.Equal(4, game.Yeses);
        Assert.Equal($"skipped {unselectable}", log.Events[^1]);
        Assert.Equal(Screen.World, game.Screen);
    }

    [Fact]
    public void ARunWhereNothingCanBeSelectedEndsAfterOnePass()
    {
        var game = WithStacks(27);
        game.Unselectable = _ => true;
        var (result, milliseconds) = Play(game);
        Assert.Equal("Opened 0 crate stack(s). 27 could not be opened.", result.Evidence);
        Assert.Equal(54, game.Actions.Count(a => a.StartsWith("click 1"))); // Two tries for each stack.
        Assert.InRange(milliseconds, 0, 90_000);
        Assert.Equal(Screen.World, game.Screen);
    }

    [Fact]
    public void AStackThatOnlyFailedForAWhileIsOpenedInTheEnd()
    {
        var game = WithStacks(6);
        game.Unselectable = s => game.Opened == 0 && s is "stack 0" or "stack 1" && game.Opened < 2;
        var log = new Log();
        var (result, _) = Play(game, observer: log);
        Assert.Equal(ActionOutcome.ConfirmedSuccess, result.Outcome);
        Assert.Equal(6, game.Opened);
        Assert.DoesNotContain(log.Events, e => e.StartsWith("skipped"));
    }

    [Fact]
    public void AStackThatMovesInFrontOfASkippedOneIsStillOpened()
    {
        var game = WithStacks(5);
        game.Unselectable = s => s == "stack 1";
        game.AfterOpening = () => { if (game.Opened == 2) (game.Stacks[0], game.Stacks[1]) = (game.Stacks[1], game.Stacks[0]); };
        var (result, _) = Play(game);
        Assert.Equal("Opened 4 crate stack(s). 1 could not be opened.", result.Evidence);
        Assert.Equal(["stack 1"], game.Stacks);
    }

    [Fact]
    public void OpeningsThatLeaveTheInventoryUnchangedStopTheRun()
    {
        var game = WithStacks(6);
        game.OpeningDoesNothing = true;
        var (result, _) = Play(game);
        Assert.Equal(ActionOutcome.Unknown, result.Outcome);
        Assert.Contains("inventory did not change", result.Evidence);
        Assert.Equal(3, game.Yeses);
        Assert.Equal(Screen.World, game.Screen);
    }

    [Theory]
    [InlineData("missing", "templates missing")]
    [InlineData("bag", "Inventory did not open")]
    [InlineData("search", "search text was not confirmed")]
    [InlineData("quantity", "quantity field is blank")]
    [InlineData("yes", "dialog remained open")]
    public void PersistentProblemsEndUnconfirmedWithNothingLeftOpen(string problem, string evidence)
    {
        var game = WithStacks(2);
        switch (problem)
        {
            case "missing": game.Missing = true; break;
            case "bag": game.LostKeys = int.MaxValue; break;
            case "search": game.SearchFails = true; break;
            case "quantity": game.FieldRejectsText = true; break;
            case "yes": game.LostYeses = int.MaxValue; break;
        }
        var (result, _) = Play(game);
        Assert.Equal(ActionOutcome.Unknown, result.Outcome);
        Assert.False(result.RewardClaimed);
        Assert.Contains(evidence, result.Evidence);
        Assert.Equal(0, game.Opened);
        Assert.Equal(Screen.World, game.Screen);
        if (problem == "missing") Assert.Empty(game.Actions);
        if (problem == "bag") Assert.DoesNotContain(game.Actions, a => a.StartsWith("click"));
        if (problem == "quantity") Assert.Equal(0, game.Yeses);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheKeyThatClosesAnEmptyInventoryIsNotLeftInTheSearchField(bool enterKeepsFocus)
    {
        var game = new Game { EnterKeepsFocus = enterKeepsFocus };
        var (result, _) = Play(game, search: "workshop present");
        Assert.Equal(ActionOutcome.ConfirmedSuccess, result.Outcome);
        Assert.Equal(Screen.World, game.Screen);
        if (!enterKeepsFocus) Assert.Equal("workshop present", game.Search);
    }

    [Fact]
    public void AnEmptyInventoryOpensNothing()
    {
        var game = new Game();
        var (result, _) = Play(game);
        Assert.Equal(ActionOutcome.ConfirmedSuccess, result.Outcome);
        Assert.False(result.RewardClaimed);
        Assert.DoesNotContain(game.Actions, a => a.Contains(CrateWorkflow.StackQuantityRequest));
    }

    [Fact]
    public void ADialogLeftByAStoppedRunIsClosedWithoutOpeningItsCrate()
    {
        var game = WithStacks(2);
        game.Screen = Screen.Dialog; game.Held = "stack 0"; game.Quantity = "1";
        var (result, _) = Play(game);
        Assert.Equal("click 80,57", game.Actions[0]); // No
        Assert.Equal(ActionOutcome.ConfirmedSuccess, result.Outcome);
        Assert.Equal(2, game.Opened);
    }

    [Fact]
    public void AnExistingDialogWithoutAKnownButtonIsLeftAlone()
    {
        var game = WithStacks(1);
        game.Screen = Screen.Dialog; game.HiddenButtons = true;
        var (result, _) = Play(game);
        Assert.Contains("Close the existing crate dialog", result.Evidence);
        Assert.Empty(game.Actions);
    }

    [Fact]
    public void CancellationStopsTheRun()
    {
        var game = WithStacks(3);
        using var cancel = new CancellationTokenSource();
        var clock = new Clock();
        Assert.ThrowsAny<OperationCanceledException>(() => CrateWorkflow.Run(game,
            () => new Mat(100, 100, MatType.CV_8UC3, Scalar.Black),
            ms => { clock.Delay(ms, cancel.Token); if (game.Opened == 1) cancel.Cancel(); },
            game.Click, game.Key, (text, _) => game.Type(text), cancel.Token, clock: clock, limit: 999));
        Assert.Equal(1, game.Opened);
    }

    private sealed class Clock : IClock
    {
        public long Timestamp { get; private set; }
        public double ElapsedMilliseconds(long start) => Timestamp - start;
        public void Delay(int ms, CancellationToken ct) { ct.ThrowIfCancellationRequested(); Timestamp += ms; }
    }
    private sealed class Desktop(Clock clock, bool fail) : GameDesktop
    {
        public int Activations;
        public override IntPtr FindRobloxWindow() => (IntPtr)42;
        public override bool IsIconic(IntPtr w) => clock.Timestamp < 400;
        public override IntPtr GetForegroundWindow() => !fail && clock.Timestamp >= 750 ? (IntPtr)42 : (IntPtr)1;
        public override bool GetClientRect(IntPtr w, out Win32.RECT rect) { rect = new() { Right = 1920, Bottom = 1080 }; return true; }
        public override uint GetDpiForWindow(IntPtr w) => 96;
        public override void ForceSetForegroundWindow(IntPtr w) => Activations++;
        public override void ShowWindowAsync(IntPtr w, int command) { }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartupWaitsForRestoreButNeverBypassesFocus(bool fail)
    {
        var clock = new Clock(); var desktop = new Desktop(clock, fail);
        if (fail) Assert.Throws<GameplayInterruptedException>(() => GameplayStartup.Acquire(desktop, clock, default, () => { }));
        else Assert.Equal((IntPtr)42, GameplayStartup.Acquire(desktop, clock, default, () => { }).Window);
        Assert.InRange(clock.Timestamp, 750, 1500);
        Assert.True(desktop.Activations >= 3);
    }
}
