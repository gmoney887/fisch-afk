using FischMacroCS.Core;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Tests;

public class AppraisalTests(Xunit.Abstractions.ITestOutputHelper output)
{
    // Replays a saved appraisal-debug window.png: set APPRAISAL_PROBE to its folder, plus
    // APPRAISAL_PROBE_ITEM and APPRAISAL_PROBE_MUTATION. Does nothing otherwise.
    [Fact]
    public async Task ProbeSavedAppraisal()
    {
        string? folder = Environment.GetEnvironmentVariable("APPRAISAL_PROBE");
        if (string.IsNullOrEmpty(folder)) return;
        using var window = Cv2.ImRead(System.IO.Path.Combine(folder, "window.png"));
        // window.png is captured after the failed look, so it can show a later frame. Replay
        // the exact held.png that was read, in its place on the window, when it was saved.
        string heldFile = System.IO.Path.Combine(folder, "held.png");
        if (System.IO.File.Exists(heldFile))
        {
            using var held = Cv2.ImRead(heldFile);
            int h(double f) => (int)Math.Round(window.Height * f);
            var box = new Rect(window.Width / 2 - h(.38), h(.48), held.Width, held.Height);
            if (box.Right <= window.Width && box.Bottom <= window.Height)
                using (var target = new Mat(window, box)) held.CopyTo(target);
        }
        await Task.Run(() =>
        {
            using var vision = new AppraisalVision(window.Width, window.Height,
                Environment.GetEnvironmentVariable("APPRAISAL_PROBE_ITEM") ?? "",
                Environment.GetEnvironmentVariable("APPRAISAL_PROBE_MUTATION") ?? "", r => new Mat(window, r), default);
            var result = vision.Held();
            foreach (var note in vision.Notes) output.WriteLine(note);
            output.WriteLine($"RESULT: {result}");
            // A second look, as after a roll: it uses the remembered name position when the first found it.
            var again = vision.Held();
            foreach (var note in vision.Notes) output.WriteLine("2nd: " + note);
            output.WriteLine($"RESULT 2nd: {again}");
            // And the menu, as it was when its first option was last looked for.
            string choiceFile = System.IO.Path.Combine(folder, "choice.png");
            if (!System.IO.File.Exists(choiceFile)) return;
            using var menu = Cv2.ImRead(choiceFile);
            int h(double f) => (int)Math.Round(window.Height * f);
            var corner = new Point(window.Width / 2 - h(.06), h(.40));
            using (var target = new Mat(window, new Rect(corner, menu.Size()))) menu.CopyTo(target);
            output.WriteLine($"CHOICE in choice.png: {(vision.Choice() is { } quote ? $"{quote.Button - corner}, {quote.Cost} C$" : "none")}");
        });
    }

    // Garret's 11:32 look after a paid roll: OCR missed the purple "Frozen Pike" under the NPC's
    // options. The name's position, remembered from the look before paying, still reads the
    // mutation line. The capture stays on this PC; the test runs where it is present.
    [Fact]
    public async Task ReadsAfterRollFromRememberedNamePosition()
    {
        string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FischAFKPro", "appraisal-debug", "20261220-113211");
        if (!System.IO.File.Exists(System.IO.Path.Combine(folder, "held.png"))) return;
        using var held = Cv2.ImRead(System.IO.Path.Combine(folder, "held.png"));
        using var screen = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(40));
        using (var target = new Mat(screen, new Rect(1200, 657, held.Width, held.Height))) held.CopyTo(target);
        await Task.Run(() =>
        {
            using var vision = new AppraisalVision(3440, 1369, "Frozen Pike", "Frozen", r => new Mat(screen, r), default);
            vision.Remember(held, new Rect(398, 141, 249, 36), kg: new Rect(529, 195, 18, 12));
            var result = vision.Held();
            foreach (var note in vision.Notes) output.WriteLine(note);
            Assert.Equal(AppraisalReading.Other, result.Reading);
        });
    }

    // Garret's 11:32 and 11:42 looks, read cold: OCR missed the purple name, and at 11:32 the
    // Kg line too. The name is found from the split Kg line ("1" | ".5Kg") or from the modifier
    // line above it. Local captures only; the test runs where they are present.
    [Theory]
    [InlineData("20261220-113211")]
    [InlineData("20261220-114257")]
    public async Task FindsNameOnFirstLookWithoutOcrOfIt(string capture)
    {
        string file = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FischAFKPro", "appraisal-debug", capture, "held.png");
        if (!System.IO.File.Exists(file)) return;
        using var held = Cv2.ImRead(file);
        using var screen = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(40));
        using (var target = new Mat(screen, new Rect(1200, 657, held.Width, held.Height))) held.CopyTo(target);
        await Task.Run(() =>
        {
            using var vision = new AppraisalVision(3440, 1369, "Frozen Pike", "Frozen", r => new Mat(screen, r), default);
            var result = vision.Held();
            foreach (var note in vision.Notes) output.WriteLine(note);
            Assert.Equal(AppraisalReading.Other, result.Reading);
        });
    }

    // January 1, 2027: the words of "1. ["Can you appraise it again? [14 C$]"]" as Windows OCR placed them
    // in a 1369x219 picture, 4 degrees askew. The click went to y 164, on "2. How does 'appraising' work?".
    [Fact]
    public void LevelsWordsThatOcrPlacedAskew()
    {
        AppraisalTextReader.Word[][] lines = [[new("1.", new(71, 159, 19, 18)), new("you", new(177, 152, 48, 26)),
            new("appraise", new(233, 139, 112, 34)), new("again?", new(379, 129, 83, 35)), new("C$", new(520, 120, 66, 30))]];
        foreach (double angle in new[] { 4.0, -4.0 })
            foreach (var word in AppraisalTextReader.Level(lines, angle, new Size(1369, 219))[0])
                Assert.InRange(word.Bounds.Y + word.Bounds.Height / 2, 117, 137);
        Assert.Same(lines, AppraisalTextReader.Level(lines, 0, new Size(1369, 219)));
    }

    // January 1, 2027, Drowned Appraiser: the option picked for the last roll still hung above the menu,
    // centred in the window, and was clicked instead of the new option.
    [Theory]
    [InlineData(3440, 1369, "-large", 1650, 658)]
    [InlineData(800, 600, "", 373, 289)]
    public async Task ClicksTheMenuOptionAndNotTheLineJustSaid(int width, int height, string size, int x, int y)
    {
        using var screen = new Mat(height, width, MatType.CV_8UC3, Scalar.All(0));
        using var option = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", $"appraisal-choice{size}.png"));
        void Paste(int left, int top)
        {
            using var region = new Mat(screen, new Rect(left, top, option.Width, option.Height));
            option.CopyTo(region);
        }
        await Task.Run(() =>
        {
            using var vision = new AppraisalVision(width, height, "Driftwood", "Poisoned", r => new Mat(screen, r), default);
            Paste((width - option.Width) / 2, (int)(.405 * height));
            Assert.Null(vision.Choice());
            Paste(x, y);
            var quote = Assert.IsType<AppraisalQuote>(vision.Choice());
            Assert.Equal(3L, quote.Cost);
            Assert.InRange(quote.Button.Y, y, y + option.Height);
            Assert.InRange(quote.Button.X, x, x + option.Width);
        });
    }

    [Theory]
    [InlineData("Mourned", "Target")]
    [InlineData("Shiny mythical", "Target")]
    [InlineData("New Years", "Target")]
    [InlineData("Negative", "Other")]
    [InlineData("Moumed", "Unreadable")] // Near one of them: it must not be rolled past.
    public void StopsOnAnyOfSeveralMutations(string line, string expected) =>
        Assert.Equal(expected, AppraisalWorkflow.Identify(line, "Driftwood", "Mythical, mourned;  New  Years,").Reading.ToString());

    [Fact]
    public void SplitsAndChecksTheList()
    {
        Assert.Equal(["Mythical", "New Years"], AppraisalWorkflow.Wanted(" Mythical,, New  Years ; mythical\r\n"));
        Assert.Empty(AppraisalWorkflow.Wanted(" , "));
        Assert.Equal("Mythical", AppraisalWorkflow.Suggest("Mythcal"));
        Assert.Null(AppraisalWorkflow.Suggest("Qwertyuiop"));
    }

    // Every paid roll is reported once, with its own fee and the result that followed it.
    [Fact]
    public void ReportsEveryPaidRoll()
    {
        var clock = new Clock();
        int clicks = 0;
        var rolls = new List<(string, long)>();
        AppraisalWorkflow.Run(
            () => clicks == 2 ? new(AppraisalReading.Target, "Mythical Driftwood") : new(AppraisalReading.Other, clicks == 0 ? "Driftwood" : "Lunar Driftwood"),
            () => { var ink = new byte[8]; ink[clicks] = 255; return new(8, ink, 1); },
            () => new AppraisalQuote(new Point(3, 5), 5 + clicks), _ => clicks++, ms => clock.Delay(ms, default), clock, default, 0, _ => { },
            (result, fee) => rolls.Add((result.Name, fee)));
        Assert.Equal([("Lunar Driftwood", 5), ("Mythical Driftwood", 6)], rolls);
    }

    [Theory]
    [InlineData("1. [\"Can you appraise it again? [149 C$]\"]", 149L)]
    [InlineData("appraise it again? [5", 5L)] // January 1, 2027: logged as 0 C$.
    [InlineData("you appraise it again? [1,204 CS]", 1204L)]
    [InlineData("1. Can you appraise it again?", null)]
    public void ReadsThePriceOfARoll(string line, long? expected) => Assert.Equal(expected, AppraisalVision.Price(line));

    private sealed class Clock : IClock
    {
        public long Timestamp { get; private set; }
        public double ElapsedMilliseconds(long since) => Timestamp - since;
        public void Delay(int ms, CancellationToken token) { token.ThrowIfCancellationRequested(); Timestamp += ms; }
    }

    [Fact]
    public async Task ReadsRecordedPlainRollAndItsRepeatChoice()
    {
        using var screen = new Mat(600, 800, MatType.CV_8UC3, Scalar.All(0));
        void Paste(string file, int x, int y)
        {
            using var crop = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", file));
            using var region = new Mat(screen, new Rect(x, y, crop.Width, crop.Height));
            crop.CopyTo(region);
        }
        Paste("appraisal-held.png", 298, 323);
        Paste("appraisal-choice.png", 373, 269);
        await Task.Run(() =>
        {
            using var vision = new AppraisalVision(800, 600, "Driftwood", "Poisoned", r => new Mat(screen, r), default);
            Assert.Equal(AppraisalReading.Other, vision.Held().Reading);
            Assert.Equal(3L, vision.Choice()?.Cost);
            Paste("appraisal-cash.png", 679, 553);
            Assert.NotNull(vision.Balance());
            screen.SetTo(Scalar.All(0));
            Paste("appraisal-hexed-held.png", 309, 319);

            Assert.NotEqual(new AppraisalResult(AppraisalReading.Other, "Driftwood"), vision.Held());

        });
    }

    [Fact]
    public async Task RecognizesMaximizedAppraiser()
    {
        using var screen = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(0));
        foreach (var (file, x, y) in new[] { ("held", 1500, 757), ("choice", 1650, 613), ("cash", 3050, 1306) })
        {
            using var crop = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", $"appraisal-{file}-large.png"));
            using var region = new Mat(screen, new Rect(x, y, crop.Width, crop.Height));
            crop.CopyTo(region);
        }
        await Task.Run(() =>
        {
            using var vision = new AppraisalVision(3440, 1369, "Driftwood", "Poisoned", r => new Mat(screen, r), default);
            Assert.Equal(new AppraisalResult(AppraisalReading.Other, "Driftwood"), vision.Held());
            Assert.Equal(3L, vision.Choice()?.Cost);
            var before = Assert.IsType<AppraisalBalance>(vision.Balance());
            Assert.Equal(0, before.Difference(vision.Balance()!));
            using var cashBefore = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "appraisal-cash-before-large.png"));
            using (var panel = new Mat(screen, new Rect(3050, 1306, cashBefore.Width, cashBefore.Height))) cashBefore.CopyTo(panel);
            Assert.True(before.Difference(vision.Balance()!) > .012);
        });
    }

    [Fact]
    public async Task StopsOnWinningFrameEvenUnderTheNpcDialogue()
    {
        using var screen = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(0));
        using var crop = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "appraisal-poisoned-held.png"));
        using (var target = new Mat(screen, new Rect(1550, 753, crop.Width, crop.Height))) crop.CopyTo(target);
        await Task.Run(() =>
        {
            using var vision = new AppraisalVision(3440, 1369, "Driftwood", "Poisoned", r => new Mat(screen, r), default);
            var clock = new Clock();
            string outcome = AppraisalWorkflow.Run(vision.Held, () => throw new Exception("Should already be done"),
                () => throw new Exception("Should not seek another paid choice"), _ => Assert.Fail("Clicked the winning item"),
                ms => clock.Delay(ms, default), clock, default, 0, _ => {});
            Assert.Contains("Found Poisoned Driftwood", outcome);
        });
    }

    [Theory]
    [InlineData("", AppraisalReading.Other)]
    [InlineData("Big Frozen", AppraisalReading.Other)]
    [InlineData("Shiny Poisoned", AppraisalReading.Target)]
    [InlineData("Pois0ned", AppraisalReading.Unreadable)]
    [InlineData("Unpoisoned", AppraisalReading.Unreadable)]
    [InlineData("Shiny Spar•kbn.g", AppraisalReading.Other)]
    [InlineData("Sh'iny S F Ing", AppraisalReading.Other)]
    [InlineData("Shiny Poisonad", AppraisalReading.Unreadable)]
    [InlineData("1.", AppraisalReading.Other)]
    [InlineData("Shiny Sparldi:jg", AppraisalReading.Other)]
    [InlineData("Shiny Poisxdi:jg", AppraisalReading.Unreadable)]
    [InlineData("Shiny Spa", AppraisalReading.Other)]
    [InlineData("Shiny Sparkling Alpria", AppraisalReading.Other)]
    [InlineData("Shiny Poisone", AppraisalReading.Unreadable)]
    [InlineData("Alpha", AppraisalReading.Other)]
    [InlineData("Shiny Sparklin 4'lpha", AppraisalReading.Other)]
    internal void RecognizesWholeMutation(string modifiers, AppraisalReading expected) =>
        Assert.Equal(expected, AppraisalWorkflow.Identify(modifiers, "Driftwood", "poisoned").Reading);

    [Fact]
    public async Task ReadsGlowingStyledNameAndItsModifiers()
    {
        // A purple "Frozen Pike" on a yellow Shiny glow, zoomed out, under the NPC's options.
        using var screen = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(40));
        using var crop = Cv2.ImRead(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "appraisal-frozen-pike-glow.png"));
        using (var target = new Mat(screen, new Rect(1580, 737, crop.Width, crop.Height))) crop.CopyTo(target);
        await Task.Run(() =>
        {
            using var vision = new AppraisalVision(3440, 1369, "Frozen Pike", "Frozen", r => new Mat(screen, r), default);
            var result = vision.Held();
            foreach (var note in vision.Notes) output.WriteLine(note);
            Assert.Equal(new AppraisalResult(AppraisalReading.Other, "Shiny Sparkling Frozen Pike"), result);
            // The next look starts from the name's last position and reads the same.
            var again = vision.Held();
            foreach (var note in vision.Notes) output.WriteLine("2nd: " + note);
            Assert.Equal(result, again);
        });
    }

    [Fact]
    public async Task ReadsModifierLineUnderTheNpcDialogue()
    {
        // Close camera: the NPC's cream "3." and white "["Nevermind."]" lie across "Shiny Sparkling".
        // The crop is kept out of the repository; the test runs where the file is present.
        string file = System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "appraisal-frozen-pike-glow-2.png");
        if (!System.IO.File.Exists(file)) return;
        using var screen = new Mat(1369, 3440, MatType.CV_8UC3, Scalar.All(40));
        using var crop = Cv2.ImRead(file);
        using (var target = new Mat(screen, new Rect(1537, 771, crop.Width, crop.Height))) crop.CopyTo(target);
        await Task.Run(() =>
        {
            using var vision = new AppraisalVision(3440, 1369, "Frozen Pike", "Frozen", r => new Mat(screen, r), default);
            var result = vision.Held();
            foreach (var note in vision.Notes) output.WriteLine(note);
            Assert.Equal(new AppraisalResult(AppraisalReading.Other, "Shiny Sparkling Frozen Pike"), result);
            // The next look starts from the name's last position and reads the same.
            var again = vision.Held();
            foreach (var note in vision.Notes) output.WriteLine("2nd: " + note);
            Assert.Equal(result, again);
        });
    }

    [Theory]
    [InlineData("Frozen Pike", true)]
    [InlineData("frozen pike", true)]
    [InlineData("Froz[AFK]Pike", true)]
    [InlineData("Fro [AFK] Pike", true)]
    [InlineData("FrozlAFKlPike", true)]
    [InlineData("[AFK] Frozen Pike", true)]
    [InlineData("Pike", false)]
    [InlineData("[AFK] Pike", false)]
    [InlineData("Frozen", false)]
    [InlineData("Froz[AFK]Carp", false)]
    [InlineData("Frozen Pike Big", false)]
    public void ReadsItemNameThroughAfkTag(string reading, bool expected) =>
        Assert.Equal(expected, AppraisalWorkflow.NameMatches(reading, "Frozen Pike"));

    [Fact]
    public void RejoinsNameSplitAroundAfkTag()
    {
        var lines = new[]
        {
            new[] { new AppraisalTextReader.Word("Fro", new Rect(100, 52, 40, 30)) },
            new[] { new AppraisalTextReader.Word("[AFK]", new Rect(138, 46, 60, 40)) },
            new[] { new AppraisalTextReader.Word("Pike", new Rect(196, 50, 50, 32)) },
            new[] { new AppraisalTextReader.Word("22.9Kg", new Rect(140, 110, 60, 20)) },
        };
        var row = Assert.Single(AppraisalVision.Rows(lines), r => r.Length == 3);
        Assert.True(AppraisalWorkflow.NameMatches(string.Join(" ", row.Select(w => w.Text)), "Frozen Pike"));
    }

    [Theory]
    [InlineData("target", 3)]
    [InlineData("already-target", 0)]
    [InlineData("unreadable", 1)]
    [InlineData("limit", 2)]
    [InlineData("cancel", 1)]
    [InlineData("stale", 2)] // Nothing was charged and the option is still there: one more click, then stop.
    [InlineData("missed-click", 4)]
    [InlineData("fee", 3)]

    public void RequiresFreshResultBeforeSpendingAgain(string scenario, int expectedClicks)
    {
        var clock = new Clock();
        using var stop = new CancellationTokenSource();
        var plain = new AppraisalResult(AppraisalReading.Other, "Driftwood");
        var target = new AppraisalResult(AppraisalReading.Target, "Poisoned Driftwood");
        int clicks = 0;
        AppraisalBalance? Balance()
        {
            if (scenario == "unreadable" && clicks > 0) return null;
            var ink = new byte[8];
            ink[scenario == "stale" ? 0 : scenario == "missed-click" ? Math.Max(0, clicks - 1) : clicks] = 255;
            return new(8, ink, 1);
        }
        string Run() => AppraisalWorkflow.Run(() => scenario == "already-target" || clicks == (scenario == "missed-click" ? 4 : 3) ? target : plain, Balance,
            () => new AppraisalQuote(new Point(3, 5), scenario == "fee" ? 3 + clicks * 7 + (int)(clock.Timestamp % 5) : 3), _ =>
            {
                clicks++;
                if (scenario == "cancel") stop.Cancel();
                Assert.True(clicks <= expectedClicks);
            }, ms => clock.Delay(ms, stop.Token), clock, stop.Token, scenario == "limit" ? 2 : 0, _ => {});
        if (scenario == "cancel") Assert.Throws<OperationCanceledException>(() => Run());
        else
        {
            string outcome = Run();
            Assert.Contains(scenario switch
            {
                "target" or "already-target" or "fee" or "missed-click" => "Found Poisoned Driftwood",
                "unreadable" => "cash counter",
                "limit" => "Roll limit reached",

                _ => "cash counter"
            }, outcome);
        }
        Assert.Equal(expectedClicks, clicks);
    }
}
