using System.Text.RegularExpressions;
using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>
/// Reads "[System] Name's catch streak of 288 has ended while catching a Shiny Garland Glowfish." from the
/// game's chat. It is the only place where the game names a fish that got away.
/// </summary>
internal static partial class MissedFishReader
{
    /// <param name="Sure">Several looks read every word of the name the same way.</param>
    /// <param name="Bounds">Where the message stands in the chat picture.</param>
    public sealed record Loss(string Player, int? Streak, string Fish, bool Sure, Rect Bounds);

    // The chat hangs in the top left corner. Roblox draws it at a fixed size that follows the
    // display scaling, not the size of the window.
    public static Rect Region(int width, int height, double displayScale) => new(0, 0,
        Math.Min(width, (int)(560 * displayScale)), Math.Min(height, (int)(480 * displayScale)));

    // Every part of the message has its own color, and every view shows some colors better than others.
    private static readonly (Func<Mat, Mat> Prepare, double Scale)[] Search = [(Orange, 2), (Red, 3), (Brightest, 3)];
    private static readonly (Func<Mat, Mat> Prepare, double Scale)[] Close =
        [(Brightest, 2), (Brightest, 4), (Brightest, 5), (Blue, 3), (Blue, 4), (Red, 3), (Red, 4), (Warm, 2),
         (Warm, 3), (Warm, 5), (Orange, 3), (Orange, 5), (Violet, 2), (Violet, 3), (Violet, 4),
         // Over bright snow and ice: letters against their own surroundings, dark names, and pale scenery.
         (Local, 2), (Local, 3), (Local, 5), (Colorful, 2), (Colorful, 3), (Colorful, 4), (Green, 3), (Green, 4), (Plain, 3), (Plain, 4)];

    private const double RowPitch = 14, TextWidth = 425;

    /// <summary>Every ended streak in the chat, from the oldest to the newest message.</summary>
    public static List<Loss> Read(Mat chat, double displayScale, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        // The whole chat only shows where the messages stand. Read closely, letters this small become clear.
        var places = new List<(int Middle, List<Loss> Readings)>();
        foreach (var (prepare, scale) in Search)
        {
            using var view = prepare(chat);
            var rows = Rows(read(view, scale / displayScale), displayScale);
            var losses = Parse(rows);
            foreach (var row in rows.Where(r => LossHint().Matches(r.Text).Select(m => char.ToLowerInvariant(m.Value[0])).Distinct().Count() > 1))
            {
                int place = places.FindIndex(p => Math.Abs(p.Middle - Middle(row.Bounds)) < 9 * displayScale);
                if (place < 0) { place = places.Count; places.Add((Middle(row.Bounds), [])); }
                places[place].Readings.AddRange(losses.Where(l => l.Bounds.Y == row.Bounds.Y));
            }
        }
        return places.OrderBy(p => p.Middle).Select(p => ReadClosely(chat, p.Middle, p.Readings, displayScale, read)).OfType<Loss>().ToList();
    }

    private static Loss? ReadClosely(Mat chat, int middle, List<Loss> readings, double displayScale, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        double pitch = RowPitch * displayScale;
        var place = new Rect(0, middle - (int)(.65 * pitch), (int)(450 * displayScale), (int)(2.3 * pitch)) & new Rect(0, 0, chat.Width, chat.Height);
        using var small = new Mat(chat, place);
        // One size for every display scaling, large enough to tell the places of the words apart.
        double enlarge = 2 / displayScale;
        using var message = new Mat();
        Cv2.Resize(small, message, default, enlarge, enlarge, InterpolationFlags.Cubic);
        var looks = new List<(string Text, Rect Bounds)[][]>();
        foreach (var (prepare, scale) in Close)
        {
            using var view = prepare(message);
            var words = read(view, scale / 2).SelectMany(l => l).ToArray();
            // Both rows as they stand, each from left to right.
            looks.Add(Enumerable.Range(0, 2).Select(row => words
                .Where(w => (int)Math.Round((Middle(w.Bounds) / enlarge + place.Y - middle) / pitch) == row)
                .OrderBy(w => w.Bounds.X).Select(w => (w.Text, w.Bounds)).ToArray()).ToArray());
        }
        var starts = looks.Select(l => LossText().Match(string.Join(' ', l[0].Select(w => w.Text)))).Where(m => m.Success)
            .Select(m => (Player: m.Groups[1].Value.Trim(), Streak: Number(m.Groups[2].Value)))
            .Concat(readings.Select(r => (r.Player, r.Streak))).ToArray();
        if (starts.Length == 0) return null;
        var (fish, sure, last) = Fish(looks, 2);
        var streak = starts.Where(s => s.Streak != null).GroupBy(s => s.Streak).MaxBy(g => g.Count())?.Key;
        var bounds = new Rect(place.X, middle - (int)(pitch / 2), place.Width, (int)((last + 1) * pitch)) & new Rect(0, 0, chat.Width, chat.Height);
        return new(starts.GroupBy(s => s.Player).MaxBy(g => g.Count())!.Key, streak, fish, sure, bounds);
    }

    /// <param name="Whole">How many looks read the word in one piece. The other votes saw only its two ends.</param>
    /// <param name="Exact">At least one look read the word just like this. Else it is only the nearest known word.</param>
    private sealed record Piece(string Text, int From, int To, int Votes, int Whole, bool Known, bool Exact, int Stops);

    /// <summary>Puts the name together word by word, each as most views read it at its place.</summary>
    private static (string Fish, bool Sure, int LastRow) Fish(List<(string Text, Rect Bounds)[][]> looks, double displayScale)
    {
        // The name begins behind "catching a", in the same row or in the next one.
        var begins = new List<(int Row, int X)>();
        foreach (var look in looks)
            for (int row = 0; row < 2; row++)
                for (int i = 0; i + 1 < look[row].Length; i++)
                    if (Catching().IsMatch(look[row][i].Text) && look[row][i + 1].Text.ToLowerInvariant() is "a" or "an") begins.Add((row, look[row][i + 1].Bounds.Right));
        if (begins.Count == 0) return ("", false, 1);
        int first = begins.GroupBy(b => b.Row).MaxBy(g => g.Count())!.Key;
        var edges = begins.Where(b => b.Row == first).Select(b => b.X).Order().ToArray();
        int from = edges[edges.Length / 2];

        var words = new List<string>();
        bool sure = true;
        int end = from;
        for (int row = first; row < 2; row++, from = 0)
        {
            var pieces = Pieces(looks.Select(l => l[row]), from, displayScale);
            var best = Chain(pieces, displayScale);
            // Single looks see words in scenery too.
            if (best.Any(p => p.Votes > 1)) best.RemoveAll(p => p.Votes == 1 && !p.Known);
            else if (row == 0) best.Clear();
            // Behind the full stop there is only scenery.
            int stop = best.FindLastIndex(p => p.Stops > 1);
            if (stop < 0) stop = best.FindLastIndex(p => p.Stops > 0);
            if (stop >= 0) best = best[..(stop + 1)];
            // The first word stands here only because the row above had no room for it. Else a word there was not seen.
            if (row > first && best.Count > 0) sure &= end + 4 * displayScale + best[0].To - best[0].From > TextWidth * displayScale;
            int at = row == first ? from : (int)(16 * displayScale);
            foreach (var piece in best)
            {
                int rivals = pieces.Where(p => p != piece && p.From < piece.To && piece.From < p.To).Select(p => p.Whole).DefaultIfEmpty().Max();
                sure &= piece.Exact && piece.Whole >= (piece.Known ? 2 : 3) && piece.Whole > rivals && piece.From - at < 9 * displayScale;
                at = piece.To;
            }
            end = at;
            words.AddRange(best.Select(p => p.Text));
            if (stop >= 0) return sure && words.Count > 0 ? (string.Join(' ', words), true, row) : (Name(string.Join(' ', words)), false, row);
            if (row == 1) return (Name(string.Join(' ', words)), false, row);
        }
        return ("", false, 1);
    }

    private static List<Piece> Pieces(IEnumerable<(string Text, Rect Bounds)[]> looks, int from, double displayScale)
    {
        var each = looks.Select(l => l.SelectMany(Apart).Where(w => w.Bounds.X > from - 3 * displayScale).ToArray()).ToArray();
        var read = each.SelectMany(l => l).ToArray();
        var stops = read.Where(w => w.Text.EndsWith('.')).Select(w => w.Bounds.Right).ToArray();
        var seen = read.Select(w => (Text: WithoutAccents(w.Text.Trim(Marks)), w.Bounds)).Where(w => w.Text.Count(char.IsLetter) >= 2).ToArray();
        int Votes(string text, Rect at) => seen.Count(w => string.Equals(w.Text, text, StringComparison.OrdinalIgnoreCase) && Math.Abs(w.Bounds.X - at.X) < 6 * displayScale);
        var groups = new List<(string Text, bool Known, List<Rect> Seen)>();
        foreach (var word in seen)
        {
            string? known = KnownWords.Where(k => Distance(k, word.Text) <= k.Length / 5).MinBy(k => Distance(k, word.Text));
            // Many looks agree on "Coal" and none on "Coral": then it is another word, not a misread one.
            if (known != null && !Alike(known, word.Text) && Votes(word.Text, word.Bounds) is >= 3 and var votes && votes > Votes(known, word.Bounds)) known = null;
            string text = known ?? word.Text;
            int same = groups.FindIndex(g => string.Equals(g.Text, text, StringComparison.OrdinalIgnoreCase) && Math.Abs(g.Seen[0].X - word.Bounds.X) < 6 * displayScale);
            if (same < 0) groups.Add((text, known != null, [word.Bounds]));
            else
            {
                groups[same].Seen.Add(word.Bounds);
                // Every word of a name begins with a capital, so "cod" is a misread "Cod".
                if (char.IsUpper(text[0]) && char.IsLower(groups[same].Text[0])) groups[same] = groups[same] with { Text = text };
            }
        }
        // Letters in the middle can fade into the scenery, and "Pufferfish" is read as "Pu erfish".
        // Such a look also supports the whole word, if another one saw that.
        int Ends(string text, int left, int right)
        {
            if (text.Length < 5) return 0;
            bool First((string Text, Rect Bounds) w) => Math.Abs(w.Bounds.X - left) < 4 * displayScale && text.StartsWith(w.Text.Trim(Marks), StringComparison.OrdinalIgnoreCase);
            bool Last((string Text, Rect Bounds) w) => Math.Abs(w.Bounds.Right - right) < 5 * displayScale && text.EndsWith(w.Text.Trim(Marks), StringComparison.OrdinalIgnoreCase);
            return each.Count(look => Enumerable.Range(0, Math.Max(0, look.Length - 1)).Any(i => First(look[i]) && Last(look[i + 1]) &&
                look[i + 1].Bounds.X - look[i].Bounds.Right > 7 * displayScale && // Wider than a space.
                look[i].Text.Trim(Marks).Length is > 0 and var a && look[i + 1].Text.Trim(Marks).Length is > 0 and var b && a + b < text.Length));
        }
        var pieces = groups.Select(g =>
        {
            int right = g.Seen.Select(b => b.Right).Order().ElementAt(g.Seen.Count / 2), left = g.Seen.Select(b => b.X).Order().ElementAt(g.Seen.Count / 2);
            return new Piece(g.Text, left, right, g.Seen.Count + Ends(g.Text, left, right), g.Seen.Count, g.Known,
                !g.Known || seen.Any(w => Alike(w.Text, g.Text) && Math.Abs(w.Bounds.X - g.Seen[0].X) < 6 * displayScale),
                stops.Count(s => Math.Abs(s - right) < 5 * displayScale));
        }).ToList();
        // A letter that fades into the scenery is often missed, and one that is not there is rarely read.
        return pieces.Where(p => p.Known || !pieces.Any(q => q.Text.Length > p.Text.Length && q.Text.Contains(p.Text) &&
            q.From < p.To && p.From < q.To && q.Votes > 1 && (q.Votes * 2 >= p.Votes || q.Votes > 3))).ToList();
    }

    /// <summary>Two words that were read as one, such as "Garland•Glowfish" or "BlueiDragon", with the place of each.</summary>
    private static IEnumerable<(string Text, Rect Bounds)> Apart((string Text, Rect Bounds) word)
    {
        double letter = word.Bounds.Width / (double)word.Text.Length;
        int from = 0;
        foreach (var (to, next) in WordEnd().Matches(word.Text).Select(m => (m.Index, m.Index + m.Length)).Append((word.Text.Length, word.Text.Length)))
        {
            if (to > from) yield return (word.Text[from..to], new Rect(word.Bounds.X + (int)(from * letter), word.Bounds.Y, (int)Math.Ceiling((to - from) * letter), word.Bounds.Height));
            from = next;
        }
    }

    /// <summary>The words that stand side by side and were read most often. Long ones count for their length.</summary>
    private static List<Piece> Chain(List<Piece> pieces, double displayScale)
    {
        var ordered = pieces.OrderBy(p => p.To).ToArray();
        var best = new (double Score, int Previous)[ordered.Length];
        for (int i = 0; i < ordered.Length; i++)
        {
            best[i] = (0, -1);
            for (int j = 0; j < i; j++)
                if (ordered[j].To <= ordered[i].From + 2 * displayScale && best[j].Score > best[i].Score) best[i] = (best[j].Score, j);
            best[i].Score += (ordered[i].Votes - .5) * (ordered[i].To - ordered[i].From) * (ordered[i].Known ? 1.5 : 1);
        }
        var chain = new List<Piece>();
        for (int i = best.Length == 0 ? -1 : Array.IndexOf(best, best.MaxBy(b => b.Score)); i >= 0; i = best[i].Previous) chain.Insert(0, ordered[i]);
        return chain;
    }

    /// <summary>No name in the game has accents. Recognition adds them where scenery touches a letter.</summary>
    private static string WithoutAccents(string text) => string.Concat(text.Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark));

    /// <summary>The same word, apart from letters that look the same this small.</summary>
    private static bool Alike(string a, string b)
    {
        static string Plain(string text) => text.ToLowerInvariant().Replace("rn", "m").Replace('1', 'l').Replace('i', 'l').Replace('|', 'l').Replace('0', 'o');
        return Plain(a) == Plain(b);
    }

    private static int Distance(string a, string b) => Core.AppraisalWorkflow.Distance(a.ToLowerInvariant(), b.ToLowerInvariant());

    private static Mat Page(Mat light)
    {
        using (light) { Cv2.BitwiseNot(light, light); var page = new Mat(); Cv2.CvtColor(light, page, ColorConversionCodes.GRAY2BGR); return page; }
    }

    private static Mat Channel(Mat image, int index) { var channel = new Mat(); Cv2.ExtractChannel(image, channel, index); return channel; }
    private static Mat Blue(Mat image) => Page(Channel(image, 0));
    private static Mat Red(Mat image) => Page(Channel(image, 2));

    private static Mat Green(Mat image) => Page(Channel(image, 1));
    private static Mat Plain(Mat image) => image.Clone();

    // Dark names over pale scenery: the letters have more color than what is behind them.
    private static Mat Colorful(Mat image)
    {
        using var hsv = new Mat();
        Cv2.CvtColor(image, hsv, ColorConversionCodes.BGR2HSV);
        return Page(Channel(hsv, 1));
    }

    private static Mat Local(Mat image)
    {
        using var brightest = Brightness(image);
        using var contrast = Cv2.CreateCLAHE(4, new Size(16, 2));
        var local = new Mat();
        contrast.Apply(brightest, local);
        return Page(local);
    }

    private static Mat Brightest(Mat image) => Page(Brightness(image));

    private static Mat Brightness(Mat image)
    {
        var brightest = Channel(image, 0);
        for (int i = 1; i < 3; i++) { using var channel = Channel(image, i); Cv2.Max(brightest, channel, brightest); }
        return brightest;
    }

    // How much more red than blue: the message is orange, and the sea, the sky and snow are not.
    private static Mat Orange(Mat image) => Over(image, 2, 0, 2.2, -40);
    private static Mat Warm(Mat image) => Over(image, 2, 0, .8, 128); // Also shows names in white and in blue.
    private static Mat Violet(Mat image) => Over(image, 0, 1, 1.6, 0); // Blue names, even over the lighter blue of the sky.

    /// <summary>How much stronger one channel is than another.</summary>
    private static Mat Over(Mat image, int more, int less, double gain, double middle)
    {
        using var strong = Channel(image, more);
        using var weak = Channel(image, less);
        var difference = new Mat();
        Cv2.AddWeighted(strong, gain, weak, -gain, middle, difference);
        return Page(difference);
    }

    /// <summary>The message about the player's own fish, or null when that is not certain.</summary>
    /// <param name="bannerStreak">The streak in the player's own "Your catch streak of 288 has ended." banner.</param>
    /// <param name="ownName">The player's name from an earlier message that matched their banner.</param>
    public static Loss? Own(IReadOnlyList<Loss> losses, int? bannerStreak, string? ownName, bool confirmed)
    {
        bool Mine(Loss loss) => ownName != null && Similar(loss.Player, ownName);
        if (bannerStreak != null)
        {
            // Two players can lose the same streak. Then only the name tells them apart.
            var same = losses.Where(l => l.Streak == bannerStreak).ToArray();
            if (same.Length > 0) return same.LastOrDefault(Mine) ?? (same.Length == 1 ? same[0] : null);
        }
        return confirmed || ownName != null ? losses.LastOrDefault(Mine) : null;
    }

    public static int? BannerStreak(Mat banner, int viewportHeight, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        double unit = viewportHeight / 1369.0;
        var readings = new List<int>();
        using var view = Banner(banner);
        foreach (double scale in new[] { 1, 1.5, 2 })
            foreach (var row in Rows(read(view, scale / unit), 2 * unit))
                if (StreakText().Match(row.Text) is { Success: true } match && Number(match.Groups[1].Value) is { } streak) readings.Add(streak);
        return readings.Count == 0 ? null : readings.GroupBy(r => r).OrderByDescending(g => g.Count()).First().Key;
    }

    // The banner is still fading in over a darkened scene, and the bar can hide the feet of its letters.
    private static Mat Banner(Mat whole)
    {
        using var image = new Mat(whole, new Rect(whole.Width / 5, 0, whole.Width - 2 * (whole.Width / 5), whole.Height)); // It is centered.
        using var red = Channel(image, 2);
        using var blue = Channel(image, 0);
        using var warm = new Mat();
        Cv2.Subtract(red, blue, warm);
        using var strong = new Mat();
        Cv2.Threshold(warm, strong, 20, 255, ThresholdTypes.Binary);
        using var wide = Cv2.GetStructuringElement(MorphShapes.Rect, new Size(Math.Max(3, image.Width / 12), 1));
        Cv2.MorphologyEx(strong, strong, MorphTypes.Open, wide); // No letter is as wide as the bar.
        using var filled = new Mat();
        Cv2.Reduce(strong, filled, ReduceDimension.Column, ReduceTypes.Avg, MatType.CV_32F);
        using var bar = new Mat();
        Cv2.Threshold(filled, bar, .05 * 255, 1, ThresholdTypes.Binary);
        Cv2.MinMaxLoc(bar, out _, out double barSeen, out _, out Point top);
        using var letters = barSeen > 0 && top.Y > 0 ? new Mat(warm, new Rect(0, 0, warm.Width, top.Y)) : warm.Clone();
        Cv2.MinMaxLoc(letters, out _, out double brightest);
        var page = new Mat();
        letters.ConvertTo(page, MatType.CV_8U, 255 / (.45 * Math.Max(30, brightest)), -255 * .35 / .45);
        Cv2.CopyMakeBorder(page, page, 0, Math.Max(1, image.Height / 6), 0, 0, BorderTypes.Constant, Scalar.Black);
        return Page(page);
    }

    /// <summary>Recognition can split one row where the gap is wide. Join those parts again.</summary>
    private static List<(string Text, Rect Bounds)> Rows(AppraisalTextReader.Word[][] lines, double scale)
    {
        var rows = new List<(string Text, Rect Bounds)>();
        foreach (var line in lines.Where(l => l.Length > 0)
            .Select(l => (Text: string.Join(' ', l.Select(w => w.Text)), Bounds: l.Select(w => w.Bounds).Aggregate((a, b) => a | b)))
            .OrderBy(l => l.Bounds.X))
        {
            int same = rows.FindIndex(r => Math.Abs(Middle(r.Bounds) - Middle(line.Bounds)) < 6 * scale && line.Bounds.X >= r.Bounds.Right - 4 * scale);
            if (same < 0) rows.Add(line);
            else rows[same] = (rows[same].Text + " " + line.Text, rows[same].Bounds | line.Bounds);
        }
        return rows.OrderBy(r => Middle(r.Bounds)).ToList();
    }

    private static int Middle(Rect r) => r.Y + r.Height / 2;

    internal static List<Loss> Parse(IReadOnlyList<(string Text, Rect Bounds)> rows)
    {
        var losses = new List<Loss>();
        for (int i = 0; i < rows.Count; i++)
        {
            var start = LossText().Match(rows[i].Text);
            if (!start.Success) continue;
            // The message wraps wherever its row is full, and ends where the next message begins.
            string text = rows[i].Text;
            var bounds = rows[i].Bounds;
            for (int next = i + 1; next < rows.Count && next <= i + 2 && !Finished(text) && !MessageStart().IsMatch(rows[next].Text); next++)
            {
                text += " " + rows[next].Text;
                bounds |= rows[next].Bounds;
            }
            var fish = FishText().Match(text);
            losses.Add(new(start.Groups[1].Value.Trim(), Number(start.Groups[2].Value), fish.Success ? Name(fish.Groups[1].Value) : "", false, bounds));
        }
        return losses;
    }

    private static bool Finished(string text) => FishText().Match(text) is { Success: true } fish && fish.Groups[1].Value.TrimEnd().EndsWith('.');

    // Names that a slightly misread one is corrected to. Any other name is kept as it was read.
    private static readonly string[] KnownFish = ["Merry Minnow", "Lantern Loach", "Bulb Bass", "Fairy Light Flounder", "Twinkle Tetra",
        "Ornamentfin Sculpin", "Garland Glowfish", "Merrylight Whale", "Twinkling Shark", "Christmas Tree Trout", "Snowglobe Sculpin",
        "Garland Grouper", "Sleigh Bell", "Jingle-Bass", "Christmas-Starfish", "Northstar Shark"];

    // Words of names, of which a slightly misread one is corrected as well.
    private static readonly string[] KnownWords = KnownFish.SelectMany(f => f.Split(' ')).Concat(Core.AppraisalWorkflow.Modifiers)
        .Concat(("Merry Colossal Solarblaze Holiday Snowman Frosty Wonderstruck Idol Purgatorial Harmonized Studded Suppression Despotism " +
            "Lovestruck Aurora Bathyal Prismatic Merrylit").Split(' ')).Distinct().ToArray();

    private static readonly char[] Marks = [' ', '.', ',', ':', ';', '|', '\'', '!', '•', '-', '"', '´', '`', '*', '·', '_', '(', ')', '[', ']', '{', '}'];

    private static string Name(string text)
    {
        text = Spaces().Replace(text, " ").Trim(' ', '.', ',', ':', ';', '|', '\'', '!');
        return KnownEnding(text) is { } known ? (known.Mutations + " " + known.Fish).Trim() : text;
    }

    /// <summary>Splits "Shiny Solarblaze Garland Glowfish" when it ends in a known fish.</summary>
    public static (string Mutations, string Fish)? KnownEnding(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        (string Mutations, string Fish)? best = null;
        double nearest = .2;
        foreach (string fish in KnownFish)
            for (int from = Math.Max(0, words.Length - 4); from < words.Length; from++)
            {
                string ending = string.Join(' ', words[from..]);
                double distance = Core.AppraisalWorkflow.Distance(ending.ToLowerInvariant(), fish.ToLowerInvariant()) / (double)fish.Length;
                if (distance >= nearest) continue;
                (nearest, best) = (distance, (string.Join(' ', words[..from]), fish));
            }
        return best;
    }

    private static bool Similar(string a, string b) => a.Length > 0 && b.Length > 0 &&
        Core.AppraisalWorkflow.Distance(a.ToLowerInvariant(), b.ToLowerInvariant()) <= Math.Max(a.Length, b.Length) / 4;

    private static int? Number(string text) => int.TryParse(string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c is not (',' or '.')).Select(c => c switch
    { 'O' or 'o' => '0', 'l' or 'I' or 'i' or '|' => '1', 'S' or 's' => '5', 'B' => '8', 'Z' or 'z' => '2', _ => c })),
        System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int value) && value > 0 ? value : null;

    // "[System] " is often read with other brackets, and the apostrophe is often lost.
    // Over bright scenery, parts of the words around the number are lost too.
    private const string Ended = @"str\w*?\W?(?:\s*[o0Q]f\W{0,2}|[o0]?\s)\s*([\dOoIilSsBZz|][\dOoIilSsBZz|,. ]*)[^\d]{0,8}?(?:end|en\W?\s?\w*[il1]le)";
    [GeneratedRegex(@"^(?:\W*\w{4,8}\W*[\]\)\}Jl1I|]\W*\s)?\s*(\S.*?)\W?s?\s+c\w?tch\s+" + Ended, RegexOptions.IgnoreCase)]
    private static partial Regex LossText();
    [GeneratedRegex(Ended, RegexOptions.IgnoreCase)] private static partial Regex StreakText();
    [GeneratedRegex(@"\bc\w?t?ch[il1]ng\s+an?\s+(\S.*)$", RegexOptions.IgnoreCase)] private static partial Regex FishText();
    [GeneratedRegex(@"^\W*(?:System|Global|\w+ Hunt)\W", RegexOptions.IgnoreCase)] private static partial Regex MessageStart();
    [GeneratedRegex(@"ca\w?t?ch\b|stre\w?k|\w\wreak|\bended|\bend\wd", RegexOptions.IgnoreCase)] private static partial Regex LossHint();
    [GeneratedRegex(@"^\W*[ce]\w{3,5}[il1]?ng\W*$", RegexOptions.IgnoreCase)] private static partial Regex Catching();
    [GeneratedRegex(@"(?<=\p{Ll})(?=\p{Lu}\p{Ll}{2})|[^\p{L}\p{N}'.-]+|'(?=\p{Lu})|\.(?=.*\p{L})")] private static partial Regex WordEnd();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
