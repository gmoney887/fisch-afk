using System.Text.RegularExpressions;
using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>Reads the "Open xN [Crate]?" prompt and the "Opened ... Crate" notification with its item lines.</summary>
internal static partial class CrateRewardReader
{
    /// <param name="Certain">False when the name or amount is not readable for sure. The amount is then an estimate, or one.</param>
    public sealed record Item(string Name, int Count, bool Certain = true);

    // Positions are in viewport heights: the prompt is centered, the notification hangs on the right edge
    // and grows upwards, so its newest entry is always the lowest one.
    public static Mat Prompt(Mat frame) => Crop(frame, frame.Width / 2.0 / frame.Height - .25, .42, .50, .05);
    public static Mat Notification(Mat frame) => Crop(frame, frame.Width / (double)frame.Height - .45, .25, .45, .55);

    // Room for the notification of an ordinary stack. The rest above it is for lists of up to 30 items.
    private const double UsualHeight = .40;

    // The list grows upwards, so its lowest row always has its middle this far above the end of the region.
    private const double LowestRow = 66;

    // Distances between rows, the usual one first.
    private static readonly double[] PitchesToTry = [20.15, 20, 19.85, 19.7, 19.55, 19.4, 19.25, 19.1, 18.95, 18.8, 18.65, 18.5, 18.35];

    private static Mat Crop(Mat frame, double left, double top, double width, double height)
    {
        var bounds = new Rect((int)(left * frame.Height), (int)(top * frame.Height), (int)(width * frame.Height), (int)(height * frame.Height));
        using var region = new Mat(frame, bounds & new Rect(0, 0, frame.Width, frame.Height));
        return region.Clone();
    }

    /// <summary>The crate type and how many of it the dialog is about to open.</summary>
    public static (string Crate, int Count)? ReadPrompt(Mat prompt, int viewportHeight, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        double unit = viewportHeight / 1369.0;
        var readings = new List<(string Crate, int Count)>();
        foreach (var (prepare, scale) in PromptViews)
        {
            using var view = prepare(prompt, unit);
            foreach (var line in read(view, scale / unit))
            {
                var match = PromptText().Match(Clean(string.Join(' ', line.Select(w => w.Text))));
                if (!match.Success) match = OtherPromptText().Match(Clean(string.Join(' ', line.Select(w => w.Text))));
                if (!match.Success || Number(match.Groups[1].Value) is not { } count) continue;
                string crate = Tidy(match.Groups[2].Value);
                readings.Add((Known(crate, KnownCrates) ?? crate, count));
                break;
            }
            if (readings.Count > 1 && readings.GroupBy(r => r).Any(g => g.Count() > 1)) break;
        }
        return readings.Count == 0 ? null : (MostCommon(readings.Select(r => r.Crate)), MostCommon(readings.Select(r => r.Count)));
    }

    /// <summary>Whether the prompt asks to open something, whatever that is.</summary>
    public static bool AsksToOpen(Mat prompt, int viewportHeight, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        if (viewportHeight < 1300)
        {
            // Strokes of small text are thinner than a pixel, as in a small notification.
            using var enlarged = new Mat();
            double larger = 1369.0 / viewportHeight;
            Cv2.Resize(prompt, enlarged, default, larger, larger, InterpolationFlags.Cubic);
            return AsksToOpen(enlarged, 1369, read);
        }
        double unit = viewportHeight / 1369.0;
        foreach (var (prepare, scale) in PromptViews)
        {
            using var view = prepare(prompt, unit);
            if (read(view, scale / unit).Any(line => OpenText().IsMatch(Clean(string.Join(' ', line.Select(w => w.Text)))))) return true;
        }
        return false;
    }

    /// <summary>The crate type in the white part of an inventory cell's label, or null when it is not readable.</summary>
    public static string? ReadCell(Mat cell, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        double unit = cell.Height / 69.0;
        var crates = new List<string>();
        foreach (var (prepare, scale) in CellViews)
        {
            using var view = prepare(cell, unit);
            // The amount is above the label and the weight is below it.
            var words = read(view, scale / unit).SelectMany(l => l).Where(w => w.Text.Count(char.IsLetter) > 2)
                .OrderBy(w => (int)Math.Round((w.Bounds.Y + w.Bounds.Height / 2) / (13 * unit))).ThenBy(w => w.Bounds.X).Select(w => Clean(w.Text)).ToArray();
            // A modifier can be white as well, so every word has to fit.
            bool Ends(string[] name) => name.Length <= words.Length && name.Zip(words[^name.Length..])
                .All(w => Core.AppraisalWorkflow.Distance(w.First.ToLowerInvariant(), w.Second.ToLowerInvariant()) <= w.First.Length / 4);
            if (KnownCrates.Where(c => Ends(c.Split(' '))).MaxBy(c => c.Length) is { } crate) crates.Add(crate);
        }
        // A lost word turns one type into another, so the longest name that two views agree on counts.
        string? agreed = crates.GroupBy(c => c).Where(g => g.Count() > 1).MaxBy(g => g.Key.Length)?.Key;
        // Every view can lose the "Quality" of a Quality Bait Crate.
        return agreed == "Bait Crate" ? "Bait Crate (kind unclear)" : agreed;
    }

    /// <summary>
    /// The items of the newest notification, or null when it is not readable. Empty means that the
    /// notification names a crate without listing an item, as cosmetic crates do.
    /// </summary>
    /// <param name="opened">What was opened, when that is not a crate. Its name then marks the heading as well.</param>
    public static List<Item>? ReadNewest(Mat region, int viewportHeight, Func<Mat, double, AppraisalTextReader.Word[][]> read, string? opened = null)
    {
        if (viewportHeight < 1300)
        {
            // Strokes and outlines of small text are thinner than a pixel. Enlarge it first, so that the views can tell them apart.
            using var enlarged = new Mat();
            double scale = 1369.0 / viewportHeight;
            Cv2.Resize(region, enlarged, default, scale, scale, InterpolationFlags.Cubic);
            return ReadNewest(enlarged, 1369, read, opened);
        }
        int usual = Math.Min(region.Height, (int)(UsualHeight * viewportHeight));
        using var lower = new Mat(region, new Rect(0, region.Height - usual, region.Width, usual));
        var items = ReadNewest(lower, viewportHeight, read, opened, [], out bool continues, out var views);
        if (items != null || !continues || usual == region.Height) return items;
        // What was read of the lower part still counts. Its uppermost row can be cut off.
        int above = region.Height - usual;
        var known = views.Select(v => v.Where(r => r.Middle > 14 * viewportHeight / 1369.0)
            .Select(r => r with { Bounds = r.Bounds + new Point(0, above) }).ToList()).ToList();
        return ReadNewest(region, viewportHeight, read, opened, known, out _, out _);
    }

    /// <param name="known">What other views read of the same region.</param>
    /// <param name="continues">Whether item rows without a heading reach the top of the region.</param>
    private static List<Item>? ReadNewest(Mat region, int viewportHeight, Func<Mat, double, AppraisalTextReader.Word[][]> read, string? opened, List<List<Row>> known,
        out bool continues, out List<List<Row>> views)
    {
        continues = false;
        double unit = viewportHeight / 1369.0;
        views = [];
        var readings = new List<(List<Item> Items, string View)>();
        foreach (var (prepare, scale) in Views)
        {
            using var view = prepare(region, unit);
            views.Add(Rows(read(view, scale / unit), region.Size(), unit, prepare.Method.Name, opened));
            // Complete views that agree are enough, if they were not prepared in the same way:
            // those can make the same mistake.
            if (Complete(views[^1], region.Height - LowestRow * unit, unit) is not { } items) continue;
            readings.Add((items, prepare.Method.Name));
            if (readings.DistinctBy(r => r.View).Count() > 1 && readings.All(r => r.Items.SequenceEqual(items))
                && !views[^1].TakeWhile(r => !r.Heading).Any(r => MissesAmount(region, r, unit))) return items;
        }
        // Something is behind the text. The heading is the brightest text there, so it can still be found.
        using (var heading = White(region, unit)) views.Add(Rows(read(heading, 2 / unit), region.Size(), unit, nameof(White), opened));
        continues = views.Any(v => v.Count(r => r.Count != null) >= 8 && v.Any(r => r.Count != null && r.Middle < 60 * unit));
        return Combine(region, [.. views, .. known], unit, read);
    }

    /// <summary>
    /// Completes the uncertain rows of the latest look at a notification with an earlier look at it.
    /// Returns the latest look unchanged when the earlier one shows something else.
    /// </summary>
    public static List<Item> Complete(List<Item> latest, List<Item> earlier)
    {
        if (latest.Count != earlier.Count || latest.Zip(earlier).Any(p => !Unread(p.First) && !Unread(p.Second) && p.First.Name != p.Second.Name)) return latest;
        return latest.Zip(earlier, (late, early) =>
            late.Certain && early.Certain ? late with { Certain = late.Count == early.Count }
            : late.Certain || Unread(early) ? late
            : early.Certain || Unread(late) || late.Count == 1 ? early : late).ToList();
    }

    /// <summary>
    /// Everything that two looks at one reward show. A later look can be the worse one: the notification fades, and the
    /// scenery behind it is sharper while the inventory is closed. So rows that only one look has are kept.
    /// </summary>
    public static List<Item> Merge(List<Item> latest, List<Item> earlier)
    {
        if (earlier.Count == 0) return latest;
        // One look saw items and the other saw none, so neither is sure.
        if (latest.Count == 0) return earlier.Select(i => i with { Certain = false }).ToList();
        if (latest.Count == earlier.Count && latest.Zip(earlier).All(p => Unread(p.First) || Unread(p.Second) || p.First.Name == p.Second.Name)) return Complete(latest, earlier);

        // Match the rows up in their order, as many of them as possible.
        static int Match(Item late, Item early) => late.Name == early.Name && !Unread(late) ? late.Count == early.Count ? 5 : 4 : Unread(late) || Unread(early) ? 1 : -1;
        var best = new int[latest.Count + 1, earlier.Count + 1];
        for (int i = latest.Count - 1; i >= 0; i--)
            for (int k = earlier.Count - 1; k >= 0; k--)
            {
                int match = Match(latest[i], earlier[k]);
                best[i, k] = Math.Max(Math.Max(best[i + 1, k], best[i, k + 1]), match < 0 ? 0 : match + best[i + 1, k + 1]);
            }
        var merged = new List<Item>();
        int shared = 0, late = 0, soon = 0;
        while (late < latest.Count || soon < earlier.Count)
        {
            if (late < latest.Count && soon < earlier.Count && Match(latest[late], earlier[soon]) is var match and > 0 && best[late, soon] == match + best[late + 1, soon + 1])
            {
                if (match > 1) shared++;
                merged.Add(Complete([latest[late++]], [earlier[soon++]])[0]);
            }
            else if (soon >= earlier.Count || late < latest.Count && best[late, soon] == best[late + 1, soon]) merged.Add(latest[late++]);
            else merged.Add(earlier[soon++]);
        }
        // Without a common row these can be two rewards. The one that was read better counts.
        if (shared == 0 && latest.Any(i => !Unread(i)) && earlier.Any(i => !Unread(i)))
            return latest.Any(i => i.Certain) || !earlier.Any(i => i.Certain) ? latest : earlier;
        // A look that was read completely also tells how many rows there are.
        return earlier.All(i => i.Certain) ? merged.Where(i => !Unread(i)).ToList() : merged;
    }

    private static bool Unread(Item item) => item.Name.StartsWith("Unread", StringComparison.Ordinal);

    // One view on its own, when every row in it is understood.
    private static List<Item>? Complete(List<Row> rows, double lowest, double unit)
    {
        var items = new List<Item>();
        double below = lowest + 20 * unit;
        foreach (var row in rows)
        {
            if (below - row.Middle > 33 * unit) return null; // A row is missing in between.
            below = row.Middle;
            if (row.Heading) { items.Reverse(); return items; }
            if (row.Name is not { } name) return null;
            if (name == SomeMoney) return null;
            if (name == Peppermints && row.Count == null) return null;
            if (name is Money or ShadyMoney) items.Add(new Item(name, row.Count ?? 1));
            else if (!IsBait(name))
            {
                string fish = Known(name, KnownFish) ?? name;
                if (!ItemName().IsMatch(fish) || fish == name && NearFish(name) != null) return null;
                items.Add(new Item(fish, row.Count ?? 1));
            }
            else if (Known(name, KnownBaits) is { } bait && row.Count is { } count) items.Add(new Item(bait, count));
            else return null;
        }
        return null; // Without its "Opened ... Crate" heading this is some other text.
    }

    // Matches up the rows of all views, and looks closer at what they do not settle.
    private static List<Item>? Combine(Mat region, List<List<Row>> views, double unit, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        // A misread item can look like a heading, which would cut off everything above it.
        int Views(Row at, Func<Row, bool> which) => views.Count(v => v.Any(r => which(r) && Math.Abs(r.Middle - at.Middle) < 7 * unit));
        static bool Item(Row row) => row.Name != null && (row.Count != null || HasAmount(row.Name) || Known(row.Name, KnownFish) != null);
        var headings = views.SelectMany(v => v).Where(r => r.Heading && Views(r, h => h.Heading) >= Views(r, Item)).ToArray();
        if (headings.Length == 0) return null;
        int newest = headings.Max(r => r.Middle);
        double heading = headings.Where(r => newest - r.Middle < 14 * unit).Average(r => r.Middle);
        // Rows have a fixed distance, so the place of the heading tells how many there are.
        // Text from behind lies between them, or is rarely misread the same way twice.
        double lowest = region.Height - LowestRow * unit;
        // While the list is still moving in, its rows are a little closer together. In a long list that adds up to a whole row.
        var middles = views.SelectMany(v => v).Where(r => r.Name != null && r.Middle > heading + 14 * unit).Select(r => lowest - r.Middle).ToArray();
        int OnRows(double pitch) => middles.Count(m => Math.Abs(m / pitch - Math.Round(m / pitch)) < .2);
        double pitch = PitchesToTry[0] * unit, closer = PitchesToTry.Select(p => p * unit).MaxBy(OnRows);
        if (lowest - heading > 9 * pitch && OnRows(closer) > OnRows(pitch) * 1.25) pitch = closer;
        int count = Math.Max(0, (int)Math.Round((lowest - heading - 4 * unit) / pitch));
        // While it moves in, a notification of one item is lower and looks like one without items.
        if (count == 0 && views.Count(v => v.Any(r => Item(r) && r.Middle > heading + 10 * unit)) > 1) count = 1;
        var lines = views.SelectMany(v => v).Where(r => r.Name != null && r.Middle > heading + 14 * unit)
            .Where(r => Math.Abs((lowest - r.Middle) / pitch - Math.Round((lowest - r.Middle) / pitch)) < .35)
            .ToLookup(r => (int)Math.Round((lowest - r.Middle) / pitch));
        var items = new List<Item>();
        for (int above = count - 1; above >= 0; above--)
        {
            var line = lines[above].ToList();
            if (line.Count < 2) items.Add(Settle([], lowest - above * pitch));
            else items.Add(Settle(line, line.Average(r => r.Middle)));
        }
        return items;

        Item Settle(List<Row> seen, double middle)
        {
            var names = seen.Select(r => r.Name!).ToList();
            // The sign in front of an amount can turn into a digit: "x9" into "39", or "+5,029" into "45,029". Other views that see the sign tell.
            var signed = seen.Where(r => r.Count != null && !r.Bare).ToArray();
            int Signs(Row row) => row.Bare ? signed.Where(s => $"{row.Count}"[1..] == $"{s.Count}").DistinctBy(s => s.View).Count() : 0;
            bool SignAsDigit(Row row) => Signs(row) > 1;
            bool contested = seen.Any(r => r.Count != null && Signs(r) == 1); // Either can be right.
            var counts = seen.Where(r => r.Count != null && !SignAsDigit(r)).Select(r => (Count: r.Count!.Value, r.View)).ToList();
            if (seen.Count == 0)
            {
                var white = CloseScales.Select(s => Row.Parse(ReadRow(region, middle, White, s, unit, read), default)).FirstOrDefault(r => r.Name != null);
                if (white?.Name is { } text && (IsBait(text) || white.Count != null)) names.Add(text);
                if (white?.Count is { } amount) counts.Add((amount, nameof(White)));
            }
            if (names.Any(n => n is Money or ShadyMoney or SomeMoney))
            {
                // The currencies differ in one letter, so it has to be seen in views of different kinds and never as the other one.
                var letters = seen.Select(r => (r.Name, r.View)).ToList();
                int Seen(string currency) => letters.Where(r => r.Name == currency).Distinct().Count();
                foreach (var (prepare, scale) in CloseViews)
                {
                    if (Agreed(counts) != null && Math.Max(Seen(Money), Seen(ShadyMoney)) > 1) break;
                    if (Row.Parse(ReadRow(region, middle, prepare, scale, unit, read), default) is not { Name: Money or ShadyMoney or SomeMoney, Count: { } close } row) continue;
                    letters.Add((row.Name, prepare.Method.Name));
                    counts.Add((close, prepare.Method.Name));
                }
                int amount = Agreed(counts) ?? (counts.Count > 0 ? MostCommon(counts.Select(c => c.Count)) : 1);
                var (common, shady) = (Seen(Money), Seen(ShadyMoney));
                if (common == shady && !(common == 0 && names.Contains(Money))) return new Item("Unread item", 1, false);
                return new Item(shady > common ? ShadyMoney : Money, amount, Agreed(counts) != null && !contested && Math.Max(common, shady) > 1 && Math.Min(common, shady) == 0);
            }
            bool bait = names.Any(IsBait), corrected = false;
            string? name = bait
                ? names.Select(n => Known(n, KnownBaits)).OfType<string>().GroupBy(n => n).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key
                : null;
            string? agreed = names.GroupBy(n => n).OrderByDescending(g => g.Count()).FirstOrDefault(g => g.Count() > 1)?.Key;
            if (!bait && agreed != null && names.Count(n => n == agreed) * 3 >= names.Count * 2) name = agreed;
            // Item names are colored and the text behind them is not.
            if (name == null)
            {
                var colored = CloseScales.Select(s => Row.Parse(ReadRow(region, middle, Colored, s, unit, read), default).Name).OfType<string>().ToArray();
                if (bait && !colored.Any(c => Known(c, KnownBaits) != null))
                    colored = [.. CloseScales.Select(s => Row.Parse(ReadRow(region, middle, Tinted, s, unit, read), default).Name).OfType<string>(), .. colored];
                if (bait || names.Count == 0) name = colored.Select(c => Known(c, KnownBaits)).FirstOrDefault(c => c != null);
                // A guess. A few letters are close to every short name, so those do not count.
                if (bait && name == null) corrected = (name = colored.Select(c => Known(c, KnownBaits, true)).FirstOrDefault(c => c?.Length >= 5 + BaitSuffix.Length)) != null;
                if (!bait && name == null) name = colored.Select(c => Known(c, KnownFish)).FirstOrDefault(c => c != null)
                    ?? colored.Where(c => ItemName().IsMatch(c)).GroupBy(c => c).OrderByDescending(g => g.Count()).FirstOrDefault(g => g.Count() > 1)?.Key;
            }
            // A bait that is not in the list, unless it is text from behind.
            if (!bait && (name ?? agreed) is { } fish && Known(fish, KnownFish) is { } known) name = known;

            if (name == null || !ItemName().IsMatch(name)) name = agreed != null && ItemName().IsMatch(agreed) ? agreed : null;
            if (!bait && name != null && NearFish(name) is { } near) (name, corrected) = (near, true);
            // Bait always has an amount, also when its name is not readable.
            if (bait || name != null && IsBait(name))
                foreach (var (prepare, scale) in CloseViews)
                {
                    if (Agreed(counts) != null) break;
                    var match = CountText().Match(ReadRow(region, middle, prepare, scale, unit, read));
                    if (match.Success && Number(match.Groups[1].Value) is { } close) counts.Add((close, prepare.Method.Name));
                }
            else if (name == Peppermints)
                foreach (var (prepare, scale) in CloseViews)
                {
                    if (Agreed(counts) != null) break;
                    // Without its sign the first digit of an amount can be the sign itself.
                    if (Row.Parse(ReadRow(region, middle, prepare, scale, unit, read), default) is { Name: Peppermints, Count: { } close, Bare: false }) counts.Add((close, prepare.Method.Name));
                }
            if (name == null) return new Item(bait ? "Unread bait" : "Unread item", Agreed(counts) ?? 1, false);
            // Part of a heading or of a row that is still moving in can look like a name.
            bool familiar = !corrected && (Known(name, KnownBaits) != null || Known(name, KnownFish) != null || names.All(n => n == name));
            // A single fish is listed without an amount. Bait always has one.
            if (!HasAmount(name))
            {
                var named = seen.Where(r => r.Name is { } n && (n == name || Known(n, KnownFish) == name)).ToArray();
                var rows = named.Length > 0 ? named : seen.ToArray();
                var amounts = rows.Where(r => r.Count != null).Select(r => (Count: r.Count!.Value, r.View)).ToArray();
                // An amount is lost far more often than one is made up, so a row without it proves nothing.
                if (amounts.Length > 0) return new Item(name, MostCommon(amounts.Select(a => a.Count)), familiar && Agreed(amounts) != null);
                return new Item(name, 1, familiar && rows.Length > 0 && !MissesAmount(region, rows[0], unit));
            }
            // An amount that nothing contradicts is a better estimate than one, but text from behind can add digits to a single reading.
            int estimate = counts.Count > 0 && (counts[0].Count < 10 || counts.Count > 1) && counts.All(c => c.Count == counts[0].Count) ? counts[0].Count : 1;
            return new Item(name, Agreed(counts) ?? estimate, familiar && Agreed(counts) != null && !contested);
        }
    }

    // Text from behind easily turns into one more digit, so one reading is not enough here,
    // and neither are several readings of images that were prepared in the same way.
    private static int? Agreed(IReadOnlyCollection<(int Count, string View)> counts)
    {
        var agreed = counts.GroupBy(c => c.Count).FirstOrDefault(g => g.DistinctBy(c => c.View).Count() > 1 && g.Count() * 2 > counts.Count);
        // A digit can be lost as well: 5 and 5 do not settle an amount that was also read as 15.
        return agreed == null || counts.Any(c => c.Count > agreed.Key && $"{c.Count}".EndsWith($"{agreed.Key}", StringComparison.Ordinal)) ? null : agreed.Key;
    }

    // Whether something is written in front of a name that was read without an amount.
    private static bool MissesAmount(Mat region, Row row, double unit)
    {
        if (row.Name == null || row.Count != null) return false;
        int spare = (int)Math.Ceiling(12 * unit), left = (int)(row.Bounds.Left - 65 * unit), height = (int)(14 * unit);
        var around = new Rect(left, (int)(row.Middle - 7 * unit) - spare, row.Bounds.Left - left, height + 2 * spare);
        if ((around & new Rect(0, 0, region.Width, region.Height)) != around) return false;
        using var close = new Mat(region, around);
        using var view = Outlined(close, unit);
        using var ink = new Mat();
        Cv2.InRange(view.RowRange(spare, spare + height), new Scalar(0, 0, 0), new Scalar(100, 100, 100), ink);
        int Written(double from, double to) => Cv2.CountNonZero(ink.ColRange(around.Width - (int)(from * unit), around.Width - (int)(to * unit)));
        // An amount is short. Text that goes on to the left is behind the notification.
        return Written(34, 3) > 20 * unit * unit && Written(64, 40) < 8 * unit * unit;
    }

    private static readonly double[] CloseScales = [3, 4, 2];

    // Reads one row on its own, enlarged and with a clear margin.
    private static string ReadRow(Mat region, double middle, Func<Mat, double, Mat> prepare, double scale, double unit, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        // Prepare a taller strip, because the edge of an image is prepared differently from the rest.
        int spare = (int)Math.Ceiling(10 * unit);
        var strip = Rect.FromLTRB((int)(region.Width - 270 * unit), (int)(middle - 10 * unit), (int)(region.Width - 18 * unit), (int)Math.Ceiling(middle + 11 * unit));
        var around = new Rect(strip.X, strip.Y - spare, strip.Width, strip.Height + 2 * spare) & new Rect(0, 0, region.Width, region.Height);
        strip &= around;
        using var close = new Mat(region, around);
        using var prepared = prepare(close, unit);
        using var view = new Mat(prepared, new Rect(0, strip.Y - around.Y, strip.Width, strip.Height));
        using var padded = new Mat();
        int border = (int)Math.Ceiling(12 * unit);
        Cv2.CopyMakeBorder(view, padded, border, border, border, border, BorderTypes.Constant | BorderTypes.Isolated, Scalar.White);
        return Clean(string.Join(' ', read(padded, scale / unit).SelectMany(l => l).OrderBy(w => w.Bounds.X).Select(w => w.Text)));
    }

    private static readonly (Func<Mat, double, Mat> Prepare, double Scale)[] PromptViews =
        [(Soft, 3), (Soft, 2), (Soft, 4), (Dark, 3), (Raw, 2), (Raw, 3)];

    private static readonly (Func<Mat, double, Mat> Prepare, double Scale)[] CellViews =
        [(White, 4), (White, 3), (Soft, 4), (Soft, 3)];

    private static readonly (Func<Mat, double, Mat> Prepare, double Scale)[] CloseViews =
        [(Outlined, 4), (Raw, 4), (Tinted, 3), (Outlined, 3), (Dark, 3), (Thin, 3), (Separated, 3), (Separated, 4), (Separated, 2), (White, 3), (White, 4)];

    private static readonly (Func<Mat, double, Mat> Prepare, double Scale)[] Views =
        [(Outlined, 4), (Raw, 4), (Tinted, 3), (Outlined, 2), (Raw, 3), (Soft, 2), (Dark, 2)];

    private static Mat Raw(Mat image, double unit) => image.Clone();

    private static Mat Brightest(Mat image)
    {
        var channels = Cv2.Split(image);
        var brightest = channels[0].Clone();
        foreach (var channel in channels) { Cv2.Max(brightest, channel, brightest); channel.Dispose(); }
        return brightest;
    }

    // Lettering of any color as black on white, for the usual dark surroundings.
    private static Mat Dark(Mat image, double unit)
    {
        using var brightest = Brightest(image);
        return Page(brightest, 110);
    }

    // Only strokes brighter than their surroundings, for bright scenery behind the text.
    private static Mat Thin(Mat image, double unit)
    {
        using var brightest = Brightest(image);
        return Page(Strokes(brightest, unit), 45);
    }

    // Every letter has a dark outline. Measured against that outline instead of the scenery behind it,
    // the lettering stands out equally over sand, sky and night.
    private static Mat Outlined(Mat image, double unit)
    {
        using var strokes = Brightest(image);
        int size = 2 * Math.Max(1, (int)Math.Round(2 * unit)) + 1; // Wider than a stroke, narrower than a stroke with its outline.
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(size, size));
        Cv2.MorphologyEx(strokes, strokes, MorphTypes.TopHat, kernel);
        // Scenery between two letters is as narrow as a stroke, but it has the color of the scenery around the row.
        using var scenery = new Mat();
        Cv2.MedianBlur(image, scenery, 2 * (int)Math.Round(12 * unit) + 1);
        Cv2.Absdiff(image, scenery, scenery);
        using var different = Brightest(scenery);
        different.ConvertTo(different, MatType.CV_8U, 5);
        Cv2.Min(strokes, different, strokes);
        // Dim names and white amounts share a row, so every part is compared to the strongest stroke near it.
        using var near = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(2 * (int)Math.Ceiling(6 * unit) + 1, 2 * (int)Math.Ceiling(4 * unit) + 1));
        using var strongest = new Mat();
        Cv2.Dilate(strokes, strongest, near);
        Cv2.Max(strongest, new Scalar(40), strongest); // Anything weaker is texture.
        Cv2.Divide(strokes, strongest, strokes, 255);
        return Stretch(strokes, 50, 170);
    }

    // Names that are as bright as the scenery behind them, but have a stronger color, together with the white parts.
    private static Mat Tinted(Mat image, double unit)
    {
        using var strokes = Brightest(image);
        using var white = strokes.Clone();
        white.ConvertTo(white, MatType.CV_8U, 255 / 45.0, -170 * 255 / 45.0);
        // How far each channel is below the strongest one is the color without its brightness.
        using var color = new Mat();
        Cv2.CvtColor(strokes, color, ColorConversionCodes.GRAY2BGR);
        Cv2.Subtract(color, image, color);
        using var scenery = new Mat();
        Cv2.MedianBlur(color, scenery, 2 * (int)Math.Round(12 * unit) + 1);
        Cv2.Absdiff(color, scenery, scenery);
        using var tint = Brightest(scenery);
        tint.ConvertTo(tint, MatType.CV_8U, 7, -140);
        Cv2.Max(tint, white, tint);
        int size = 2 * Math.Max(1, (int)Math.Round(2 * unit)) + 1;
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(size, size));
        Cv2.MorphologyEx(strokes, strokes, MorphTypes.TopHat, kernel);
        Cv2.Min(strokes, tint, strokes);
        using var near = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(2 * (int)Math.Ceiling(6 * unit) + 1, 2 * (int)Math.Ceiling(4 * unit) + 1));
        using var strongest = new Mat();
        Cv2.Dilate(strokes, strongest, near);
        Cv2.Max(strongest, new Scalar(30), strongest);
        Cv2.Divide(strokes, strongest, strokes, 255);
        return Stretch(strokes, 50, 170);
    }

    // Like Dark, but keeps the soft edges that thin lettering needs.
    private static Mat Soft(Mat image, double unit)
    {
        using var brightest = Brightest(image);
        return Stretch(brightest, 70, 180);
    }

    // Only the white parts: the heading, the amounts and "(Bait)".
    private static Mat White(Mat image, double unit)
    {
        using var brightest = Brightest(image);
        return Stretch(brightest, 170, 225);
    }

    // Only the lettering that is colored, whatever white or gray text is behind it.
    private static Mat Colored(Mat image, double unit)
    {
        using var brightest = Brightest(image);
        var channels = Cv2.Split(image);
        using var color = channels[0].Clone();
        foreach (var channel in channels) { Cv2.Min(color, channel, color); channel.Dispose(); }
        Cv2.Subtract(brightest, color, color);
        // Color shows where the letters are and brightness has their sharp shape.
        Strokes(color, unit);
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(3, 3));
        Cv2.Dilate(color, color, kernel);
        Cv2.GaussianBlur(color, color, new Size(), .8 * unit);
        using var row = color.RowRange(color.Rows / 3, color.Rows * 2 / 3); // The neighboring rows can be brighter.
        Cv2.MinMaxLoc(row, out _, out double strongest);
        if (strongest < 20) return Stretch(color, 254, 255); // Nothing here has a color.
        color.ConvertTo(color, MatType.CV_8U, 255 / (.35 * strongest), -255 * .25 / .35);
        Cv2.Min(Strokes(brightest, unit), color, brightest);
        using var strokes = brightest.RowRange(color.Rows / 3, color.Rows * 2 / 3);
        Cv2.MinMaxLoc(strokes, out _, out double brightestStroke);
        return Stretch(brightest, .2 * brightestStroke, .75 * brightestStroke);
    }

    // The colored name with only the white amount in front of it.
    private static Mat Separated(Mat image, double unit)
    {
        var view = Colored(image, unit);
        using var ink = new Mat();
        using (var row = view.RowRange(view.Rows / 3, view.Rows * 2 / 3)) Cv2.Reduce(row, ink, ReduceDimension.Row, ReduceTypes.Min, -1);
        using var line = new Mat();
        Cv2.CvtColor(ink, line, ColorConversionCodes.BGR2GRAY);
        Cv2.Threshold(line, line, 128, 255, ThresholdTypes.BinaryInv);
        // Join the letters and words of the name, which is wider than any other colored spot.
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(2 * (int)Math.Ceiling(5 * unit) + 1, 1));
        Cv2.MorphologyEx(line, line, MorphTypes.Close, kernel);
        Cv2.FindContours(line, out Point[][] spots, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
        if (spots.Length == 0) return view;
        int name = spots.Select(s => Cv2.BoundingRect(s)).MaxBy(r => r.Width).X;
        int end = Math.Max(1, name - (int)(2 * unit)), start = Math.Clamp(name - (int)(36 * unit), 0, end - 1);
        view.ColRange(0, end).SetTo(Scalar.White);
        using var brightest = Brightest(image);
        using var amount = Stretch(brightest, 150, 215);
        // Digits are 12 pixels high. Whatever is above or below them belongs to other text.
        int middle = view.Rows / 2;
        var digits = Rect.FromLTRB(start, middle - (int)Math.Ceiling(7 * unit), end, middle + (int)Math.Ceiling(6 * unit)) & new Rect(0, 0, view.Width, view.Height);
        using var from = new Mat(amount, digits);
        using var to = new Mat(view, digits);
        from.CopyTo(to);
        return view;
    }

    private static Mat Strokes(Mat brightness, double unit)
    {
        int size = 2 * Math.Max(2, (int)Math.Round(4 * unit)) + 1;
        using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(size, size));
        Cv2.MorphologyEx(brightness, brightness, MorphTypes.TopHat, kernel);
        return brightness;
    }

    // Black on white, with everything up to one brightness white and everything from the other on black.
    private static Mat Stretch(Mat brightness, double white, double black)
    {
        var page = new Mat();
        brightness.ConvertTo(brightness, MatType.CV_8U, -255 / (black - white), 255 * black / (black - white));
        Cv2.CvtColor(brightness, page, ColorConversionCodes.GRAY2BGR);
        return page;
    }

    private static Mat Page(Mat brightness, double threshold)
    {
        var page = new Mat();
        Cv2.Threshold(brightness, brightness, threshold - 1, 255, ThresholdTypes.BinaryInv);
        Cv2.CvtColor(brightness, page, ColorConversionCodes.GRAY2BGR);
        return page;
    }

    /// <summary>One recognized row. A row that is neither the heading nor an item has no name.</summary>
    /// <param name="Bare">The amount was read without the sign in front of it.</param>
    private sealed record Row(string? Name, int? Count, bool Heading, Rect Bounds, string View = "", bool Bare = false)
    {
        public int Middle => Bounds.Y + Bounds.Height / 2;

        public static Row Parse(string text, Rect bounds)
        {
            text = Clean(text);
            var money = MoneyText().Match(text);
            if (money.Success && Number(money.Groups[1].Value) is { } amount) return new(Money, amount, false, bounds, Bare: !text.Contains('+'));
            var shady = ShadyMoneyText().Match(text);
            if (shady.Success && Number(shady.Groups[1].Value) is { } shadyAmount) return new(ShadyMoney, shadyAmount, false, bounds, Bare: !text.Contains('+'));
            var some = SomeMoneyText().Match(text);
            if (some.Success && Number(some.Groups[1].Value) is { } someAmount) return new(SomeMoney, someAmount, false, bounds, Bare: !text.Contains('+'));
            var plus = PlusText().Match(text);
            if (plus.Success && Number(plus.Groups[2].Value) is { } gained)
            {
                string kind = Tidy(plus.Groups[3].Value);
                bool peppermints = Core.AppraisalWorkflow.Distance(NotLetters().Replace(kind, "").ToLowerInvariant(), "peppermints") <= 3;
                // Without the sign this can be any text that starts with a number.
                if (peppermints || plus.Groups[1].Length > 0) return new(peppermints ? Peppermints : kind, gained, false, bounds, Bare: plus.Groups[1].Length == 0);
            }
            var counted = CountText().Match(text);
            if (counted.Success && Number(counted.Groups[1].Value) is { } count) return new(Named(counted.Groups[2].Value), count, false, bounds);
            if (HeadingText().IsMatch(NotLetters().Replace(text, ""))) return new(null, null, true, bounds);
            string name = Named(text);
            // The sign in front of an amount can be lost.
            var bare = BareCountText().Match(name);
            if (bare.Success && Number(bare.Groups[1].Value) is { } amountOnly) return new(bare.Groups[2].Value, amountOnly, false, bounds, Bare: true);
            return new(name.Length > 2 ? name : null, null, false, bounds);
        }

        // "(Bait)" can be lost, but few baits share their name with a fish.
        private static string Named(string text) => Tidy(text) is var name && !AlsoFish.Contains(name) && KnownBaits.Contains(name + BaitSuffix) ? name + BaitSuffix : Tidy(text);
    }

    /// <summary>The rows that end at the right margin, from the lowest one upwards.</summary>
    private static List<Row> Rows(AppraisalTextReader.Word[][] lines, Size region, double unit, string view, string? opened)
    {
        // Recognition can split one row where the gap is wide. Join those parts again.
        var rows = new List<(string Text, Rect Bounds)>();
        foreach (var line in lines.Select(l => l.Where(w => w.Bounds.Height < 30 * unit).ToArray()).Where(l => l.Length > 0) // Larger text is a button.
            .Select(l => (Text: string.Join(' ', l.Select(w => w.Text)), Bounds: l.Select(w => w.Bounds).Aggregate((a, b) => a | b)))
            .OrderBy(l => l.Bounds.X))
        {
            int same = rows.FindIndex(r => Math.Abs(Middle(r.Bounds) - Middle(line.Bounds)) < 8 * unit && line.Bounds.X - r.Bounds.Right < 40 * unit);
            if (same < 0) rows.Add(line);
            else rows[same] = (rows[same].Text + " " + line.Text, rows[same].Bounds | line.Bounds);
        }
        return rows.Where(r => region.Width - r.Bounds.Right < 50 * unit || r.Text.StartsWith("Opened", StringComparison.Ordinal))
            .Select(r => Row.Parse(r.Text, r.Bounds) with { View = view })
            .Select(r => opened != null && r is { Name: { } name, Count: null } && Ends(name, opened) ? r with { Name = null, Heading = true } : r)
            // Money that was just received also floats by below the list, in large digits.
            .Where(r => r.Name is not (Money or ShadyMoney or SomeMoney or Peppermints) || r.Middle < region.Height - (LowestRow - 14) * unit)
            .OrderByDescending(r => r.Middle).ToList();
    }

    // Whether text ends with a name, which modifiers can come before.
    private static bool Ends(string text, string name)
    {
        string letters = NotLetters().Replace(text, "").ToLowerInvariant(), end = NotLetters().Replace(name, "").ToLowerInvariant();
        return end.Length > 3 && letters.Length >= end.Length - 1 &&
            Core.AppraisalWorkflow.Distance(letters[^Math.Min(letters.Length, end.Length)..], end) <= end.Length / 5;
    }

    private static int Middle(Rect r) => r.Y + r.Height / 2;

    private static T MostCommon<T>(IEnumerable<T> values) where T : notnull =>
        values.GroupBy(v => v).OrderByDescending(g => g.Count()).First().Key; // Stable: ties go to the first view.

    // SomeMoney is an amount in either currency, when the letter in front of the "$" is not readable.
    private const string Money = "C$", ShadyMoney = "S$", SomeMoney = "$", Peppermints = "Peppermints", BaitSuffix = " (Bait)";

    // Everything else is listed without an amount when there is only one of it.
    private static bool HasAmount(string name) => name == Peppermints || IsBait(name);

    private static bool IsBait(string name) => name.EndsWith("(Bait)", StringComparison.Ordinal);

    // Names that a slightly misread one is corrected to. Any other name is kept as it was read.
    private static readonly string[] KnownCrates = ["Common Crate", "Carbon Crate", "Bait Crate", "Quality Bait Crate",
        "Tropical Bait Crate", "Festive Bait Crate", "Admin Bait Crate", "Beach Crate", "Bloop Cosmetic Crate",
        "Thankful Bait Crate", "Shady Crate", "Holiday Bait Crate"];

    private static readonly string[] KnownBaits = new[] { "Ant", "Astrolure", "Aurora Bait", "Bagel", "Barnacle Cluster", "Beach Ball", "Beached Pearl",
        "Beetle Grub", "Candy Cane Cluster", "Centipede", "Chocolate Fish", "Coal", "Colossal Ink Bait", "Coral", "Crawlurion", "Cricket", "Crystal Bananas",
        "Deep Coral", "Dragonfly", "Earthworm", "Ember Berries", "Fish Head", "Flakes", "Gale Grub", "Garbage", "Gingerbread Grub", "Glass Beetle", "Glowworm", "Golden Coin",
        "Golden Shrimp Bait", "Golden Tentacle", "Golden Worm", "Hangman's Hook", "Holly Berry", "Hourglass Bait", "Insect", "Instant Catcher",
        "Kraken Tentacle", "Lagoon Leech", "Luminous Larva", "Lushroom", "Maggot", "Magnet", "Meteor", "Mini Pinecones", "Minnow", "Mist Worm", "Mistletoe Cluster", "Moonhaze",
        "Neuro Slug", "Night Shrimp", "Nightmare Larva", "Nullbit", "Peppermint Worm", "Phantom Leech", "Pumpkin Pie Bits", "Rapid Catcher", "Sapphire Krill",
        "Seaweed", "Shark Head", "Shrimp", "Singularity", "Snail", "Snare", "Squid", "Stag Beetle", "Stud Bait", "Stuffing Pieces", "Super Flakes", "Taco", "Toxic Jelly Core",
        "Truffle Worm", "Tryhard Worm", "UFO", "Umbrella", "Weird Algae", "Whale Bait", "Worm" }.Select(n => n + BaitSuffix).ToArray();

    // Fish and other items that crates and presents were seen to give.
    private static readonly string[] KnownFish = ["Abyssacuda", "Amberjack", "Arapaima", "Barracuda", "Carp", "Chub", "Cod", "Gudgeon", "Haddock",
        "Halibut", "Mackerel", "Mahi Mahi", "Minnow", "Nurse Shark", "Pike", "Pumpkinseed", "Sea Bass", "Sockeye Salmon", "Sturgeon", "Trout", "White Bass",
        "Snowball Pufferfish", "Christmas Lights", "Ribboned Relic", "Candy Cane Cocoa", "Peppermint Mocha", "Molasses Cookie", "Sugar Cookie", Peppermints];

    // Baits that are also fish.
    private static readonly string[] AlsoFish = ["Minnow", "Squid", "Shrimp", "Coral", "Snail"];

    // The one known name that differs in at most a quarter of its letters, or two fifths if no other name is close.
    private static string? Known(string name, string[] known, bool loose = false)
    {
        static string Letters(string text) => NotLetters().Replace(text.EndsWith(BaitSuffix, StringComparison.Ordinal) ? text[..^BaitSuffix.Length] : text, "").ToLowerInvariant();
        string letters = Letters(name);
        var nearest = known.Select(k => (Name: k, Letters: Letters(k))).Select(k => (k.Name, k.Letters.Length, Distance: Core.AppraisalWorkflow.Distance(letters, k.Letters)))
            .OrderBy(k => k.Distance).Take(2).ToArray();
        return nearest[0].Distance <= nearest[0].Length * (loose ? .4 : .25) && nearest[0].Distance + (loose ? 1 : 0) < nearest[1].Distance ? nearest[0].Name : null;
    }

    // A fish that this name is probably a misreading of. It could also be a fish that is not in the list, so it is never certain.
    private static string? NearFish(string name) => IsBait(name) || Known(name, KnownFish) != null ? null : Known(name, KnownFish, true);

    // Recognition adds accents and dots where scenery touches a letter.
    private static string Clean(string text) => Spaces().Replace(string.Concat(text.Replace('×', 'x').Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => c != '•' && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)), " ").Trim();

    private static string Tidy(string text)
    {
        text = BaitText().Replace(text, BaitSuffix);
        return Spaces().Replace(text.Replace('-', ' '), " ").Trim(' ', '.', ',', '\'', ':', ';', '|');
    }

    // Digits that the italic game font makes look like letters.
    private static int? Number(string text) => int.TryParse(string.Concat(text.Where(c => c is not (',' or '.')).Select(c => c switch
    { 'G' or 'b' => '6', 'O' or 'o' => '0', 'l' or 'I' or 'i' or 'd' => '1', 'S' or 's' => '5', 'B' => '8', 'Z' or 'z' => '2', _ => c })),
        System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value) && value > 0 ? value : null;

    // The opening bracket is required, because it is easily read as one more digit: "x1 [Common" as "x11Common".
    [GeneratedRegex(@"x\s*([\ddGbOolIiSsBZz.,]+)\W*[\[\(\{fI1l|]\s*(\w.*?Crate)", RegexOptions.IgnoreCase)] private static partial Regex PromptText();
    // Any other name has to be followed by what is left of "]?".
    [GeneratedRegex(@"\b[O0]pen\s*x\s*([\ddGbOolIiSsBZz.,]+)\W*[\[\(\{fI1l|]\s*([A-Za-z][\w' -]*\w)\s*[\]\)\}|]\W*$", RegexOptions.IgnoreCase)] private static partial Regex OtherPromptText();
    [GeneratedRegex(@"\b[O0]pen\s*x\s*[\ddGbOolIiSsBZz]", RegexOptions.IgnoreCase)] private static partial Regex OpenText();
    [GeneratedRegex(@"\b[xX]\s*(\d[\d.,]*|[GbOolISsBZz]+(?=\s))\s*([^\d\s].*)$")] private static partial Regex CountText();
    [GeneratedRegex(@"^(?:\W*([\d.,]+)\s*[Cc]\s*[$Ss5]|\W*\+\s*(?<1>[\d.,]+)\s*(?:[Cc]|\s0))\W*$")] private static partial Regex MoneyText();
    [GeneratedRegex(@"^\W*([\d.,]+)\s*[Ss]\s*[$Ss5]\W*$")] private static partial Regex ShadyMoneyText();
    [GeneratedRegex(@"^\W*\+\s*([\d.,]+)\s*(?:(?:\s[^Cc\s])?\s*\$|\sS)\W*$")] private static partial Regex SomeMoneyText();
    // The holiday currency is listed like money, but with its name.
    [GeneratedRegex(@"^\W*?(\+)?\s*(\d[\d.,]*)[\s'.,]*([A-Za-z][A-Za-z' ]{3,})\W*$")] private static partial Regex PlusText();
    [GeneratedRegex(@"(Crate|Crae|Crat)$|^Opened|^ate$", RegexOptions.IgnoreCase)] private static partial Regex HeadingText();
    [GeneratedRegex(@"^(\d{1,3})\s*([A-Z].* \(Bait\))$")] private static partial Regex BareCountText();
    [GeneratedRegex(@"[^A-Za-z]")] private static partial Regex NotLetters();
    [GeneratedRegex(@"\s*(?:[\(\[{]?\s*B\s*a\s*[il1I]\s*t\s*[\)\]}]?|[\(\[{]?\s*[BR]?\s*a\s*\w?\s*t?\s*[\)\]}]|[\(\[{]\s*Ba[^)\]}\s]{0,3}[\)\]}]?)$")] private static partial Regex BaitText();
    [GeneratedRegex(@"^(?=.{3,34}$)[A-Z][A-Za-z'.]+(?: [A-Za-z'.]{2,})*( \(Bait\))?$")] private static partial Regex ItemName();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
