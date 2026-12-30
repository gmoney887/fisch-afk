using System.IO;
using System.Text;
using System.Text.Json;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Core;

/// <summary>
/// The fish that got away, kept on this PC until the player clears them. The pictures show the game's
/// chat, so they stay out of recordings that are submitted.
/// </summary>
internal sealed class MissedFishLog(string? directory = null, Func<Mat, double, AppraisalTextReader.Word[][]>? read = null)
{
    /// <param name="Confirmed">The game itself said that the fish was lost. Otherwise the app saw no result.</param>
    public sealed record Entry(DateTime Time, bool Confirmed, string? Fish, bool Sure, int? Streak, string? Player, string? Picture,
        Fight? Fight = null);

    /// <summary>What the clip of the fight is found by, and how the fight went.</summary>
    /// <param name="Session">The recording that the clip names as its source, or null when recording was off.</param>
    /// <param name="Timestamp">The recording's clock at the end of the fight.</param>
    /// <param name="Seconds">Time spent reeling, over all reels of one long fight.</param>
    public sealed record Fight(string? Session, long Timestamp, string Reel, double Seconds, int Reels, string Build);

    private const int PicturesToKeep = 200;
    private readonly string _directory = directory ?? Path.Combine(AppDataPaths.Storage, "missed-fish");
    private readonly object _gate = new();
    private readonly Lazy<Func<Mat, double, AppraisalTextReader.Word[][]>> _read = new(() => read ?? Recognition());
    private Task _work = Task.CompletedTask;

    private static Func<Mat, double, AppraisalTextReader.Word[][]> Recognition()
    {
        var reader = new AppraisalTextReader();
        return (image, scale) => reader.Read(image, scale, CancellationToken.None);
    }

    private string FilePath => Path.Combine(_directory, "missed-fish.jsonl");

    /// <summary>Takes over both pictures. Reading takes a while, so it happens beside the fishing.</summary>
    public Task Add(DateTime time, bool confirmed, Mat? banner, int viewportHeight, Mat? chat, double displayScale, Fight? fight = null)
    {
        lock (_gate)
            return _work = _work.ContinueWith(_ =>
            {
                using (banner) using (chat)
                {
                    try { Record(time, confirmed, banner, viewportHeight, chat, displayScale, fight); }
                    catch (Exception ex) { SessionLogger.Instance.Log("MISSED", "Could not record a missed fish: " + ex.Message); }
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void Record(DateTime time, bool confirmed, Mat? banner, int viewportHeight, Mat? chat, double displayScale, Fight? fight)
    {
        var earlier = Load();
        MissedFishReader.Loss? own = null;
        string? problem = null;
        if (chat != null)
        {
            try
            {
                string? name = earlier.LastOrDefault(e => e.Player != null)?.Player;
                int? streak = banner == null ? null : MissedFishReader.BannerStreak(banner, viewportHeight, _read.Value);
                var losses = MissedFishReader.Read(chat, displayScale, _read.Value);
                own = MissedFishReader.Own(losses, streak, name, confirmed);
                // The first loss of all, and its banner could not be read: nothing says whose message this is.
                // The only one in the chat is most likely it, but neither it nor its player is certain.
                if (own == null && confirmed && streak == null && name == null && losses.Count == 1) own = losses[0] with { Sure = false, Player = "" };
            }
            catch (Exception ex) { problem = ex.Message; } // Without text recognition the picture still shows the name.
        }
        // An earlier message can still be in the chat. It belongs to the fish that it was recorded for.
        if (own != null && earlier.Any(e => time - e.Time < TimeSpan.FromMinutes(5) && e.Streak == own.Streak && e.Fish == own.Fish)) own = null;
        string? picture = null;
        if (chat != null)
        {
            Directory.CreateDirectory(_directory);
            picture = $"missed_{time:yyyyMMdd_HHmmss_fff}.png";
            int margin = (int)(6 * displayScale);
            var part = own == null ? new Rect(0, 0, chat.Width, chat.Height)
                : new Rect(0, own.Bounds.Y - margin, chat.Width, own.Bounds.Height + 2 * margin) & new Rect(0, 0, chat.Width, chat.Height);
            using var shown = new Mat(chat, part);
            Cv2.ImEncode(".png", shown, out byte[] bytes);
            File.WriteAllBytes(Path.Combine(_directory, picture), bytes);
            foreach (string old in Directory.GetFiles(_directory, "missed_*.png").OrderDescending().Skip(PicturesToKeep)) File.Delete(old);
        }
        var entry = new Entry(time, confirmed || own != null, own?.Fish is { Length: > 0 } fish ? fish : null, own?.Sure == true, own?.Streak, own?.Player is { Length: > 0 } player ? player : null, picture, fight);
        Directory.CreateDirectory(_directory);
        lock (_gate) File.AppendAllText(FilePath, JsonSerializer.Serialize(entry) + "\n");
        SessionLogger.Instance.Log("MISSED", $"{Describe(entry)}{(problem == null ? "" : " (" + problem + ")")}");
    }

    public List<Entry> Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath)) return [];
            var entries = new List<Entry>();
            foreach (string line in File.ReadAllLines(FilePath))
            {
                try { if (JsonSerializer.Deserialize<Entry>(line) is { } entry) entries.Add(entry); }
                catch (JsonException) { } // A crash can cut off the last line.
            }
            return entries;
        }
    }

    public string Folder { get { Directory.CreateDirectory(_directory); return _directory; } }

    private static string Describe(Entry entry) => entry.Fish == null
        ? entry.Confirmed ? "Lost, name not read" : "No result seen, may have been caught"
        : entry.Fish + (entry.Sure ? "" : " (hard to read)") + (entry.Streak is { } streak ? $", streak of {streak}" : "");

    /// <summary>How often each fish got away, and then every miss from the newest on.</summary>
    public static string Summary(IReadOnlyList<Entry> entries)
    {
        if (entries.Count == 0) return "No fish has got away since this log was added.";
        var text = new StringBuilder();
        var named = entries.Where(e => e.Fish != null).GroupBy(e => MissedFishReader.KnownEnding(e.Fish!)?.Fish ?? e.Fish!)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToArray();
        foreach (var fish in named) text.AppendLine($"{fish.Count()} × {fish.Key}");
        if (named.Length > 0) text.AppendLine();
        foreach (var day in entries.OrderByDescending(e => e.Time).GroupBy(e => e.Time.Date))
        {
            text.AppendLine(day.Key.ToString("D"));
            foreach (var entry in day) text.AppendLine($"  {entry.Time:t}  {Describe(entry)}");
        }
        return text.ToString().TrimEnd();
    }
}
