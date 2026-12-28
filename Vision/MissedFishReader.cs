using System.Text.RegularExpressions;
using OpenCvSharp;

namespace FischMacroCS.Vision;

/// <summary>
/// Reads "[System] Name's catch streak of 288 has ended while catching a Shiny Garland Glowfish." from the
/// game's chat. It is the only place where the game names a fish that got away.
/// </summary>
internal static partial class MissedFishReader
{
    /// <param name="Sure">At least two looks read the same name.</param>
    /// <param name="Bounds">Where the message stands in the chat picture.</param>
    public sealed record Loss(string Player, int? Streak, string Fish, bool Sure, Rect Bounds);

    // The chat hangs in the top left corner. Roblox draws it at a fixed size that follows the
    // display scaling, not the size of the window.
    public static Rect Region(int width, int height, double displayScale) => new(0, 0,
        Math.Min(width, (int)(560 * displayScale)), Math.Min(height, (int)(480 * displayScale)));

    // Chat letters are about three quarters of the size that these views were made for.
    private const double LetterUnit = .75;

    private static readonly (Func<Mat, double, Mat> Prepare, double Scale)[] Views =
        [(CrateRewardReader.Raw, 3), (CrateRewardReader.Outlined, 4), (CrateRewardReader.Soft, 3), (CrateRewardReader.Raw, 4),
         (CrateRewardReader.Outlined, 3), (CrateRewardReader.Thin, 4)];

    /// <summary>Every ended streak in the chat, from the oldest to the newest message.</summary>
    public static List<Loss> Read(Mat chat, double displayScale, Func<Mat, double, AppraisalTextReader.Word[][]> read)
    {
        var found = new List<Loss>();
        foreach (var (prepare, scale) in Views)
        {
            using var view = prepare(chat, LetterUnit * displayScale);
            found.AddRange(Parse(Rows(read(view, scale / displayScale), displayScale)));
        }
        // The same message stands at the same height in every view.
        var messages = new List<List<Loss>>();
        foreach (var loss in found)
        {
            var same = messages.Find(m => Math.Abs(m[0].Bounds.Y - loss.Bounds.Y) < 9 * displayScale);
            if (same == null) messages.Add([loss]); else same.Add(loss);
        }
        return messages.Select(Agree).OrderBy(l => l.Bounds.Y).ToList();
    }

    private static Loss Agree(List<Loss> readings)
    {
        var names = readings.Where(r => r.Fish.Length > 0).GroupBy(r => r.Fish).OrderByDescending(g => g.Count()).ToArray();
        // Ties go to a name that is known to exist.
        var best = names.Where(g => g.Count() == names[0].Count()).OrderByDescending(g => KnownEnding(g.Key) != null).FirstOrDefault();
        var streaks = readings.Where(r => r.Streak != null).GroupBy(r => r.Streak).OrderByDescending(g => g.Count()).ToArray();
        return new(readings.GroupBy(r => r.Player).OrderByDescending(g => g.Count()).First().Key,
            streaks.FirstOrDefault()?.Key, best?.Key ?? "", best?.Count() > 1, readings.Select(r => r.Bounds).Aggregate((a, b) => a | b));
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
        foreach (var (prepare, scale) in new (Func<Mat, double, Mat>, double)[]
            { (CrateRewardReader.Raw, 2), (CrateRewardReader.Outlined, 2), (CrateRewardReader.Thin, 2), (CrateRewardReader.Raw, 3) })
        {
            using var view = prepare(banner, unit);
            foreach (var row in Rows(read(view, scale / unit), 2 * unit))
                if (StreakText().Match(row.Text) is { Success: true } match && Number(match.Groups[1].Value) is { } streak) readings.Add(streak);
        }
        return readings.Count == 0 ? null : readings.GroupBy(r => r).OrderByDescending(g => g.Count()).First().Key;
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
    [GeneratedRegex(@"^(?:\W*\w{4,8}\W*[\]\)\}Jl1I|]\W*\s)?\s*(\S.*?)\W?s?\s+c\w?tch\s+str\w+\s+[o0]f\s+([\dOoIilSsBZz|][\dOoIilSsBZz|,. ]*?)\s*h\ws\s+end", RegexOptions.IgnoreCase)]
    private static partial Regex LossText();
    [GeneratedRegex(@"str\w+\s+[o0]f\s+([\dOoIilSsBZz|][\dOoIilSsBZz|,. ]*?)\s*h\ws\s+end", RegexOptions.IgnoreCase)] private static partial Regex StreakText();
    [GeneratedRegex(@"\bc\w?t?ch[il1]ng\s+an?\s+(\S.*)$", RegexOptions.IgnoreCase)] private static partial Regex FishText();
    [GeneratedRegex(@"^\W*(?:System|Global|\w+ Hunt)\W", RegexOptions.IgnoreCase)] private static partial Regex MessageStart();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
