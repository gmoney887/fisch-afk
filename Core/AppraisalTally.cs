using System.Globalization;
using System.IO;
using System.Text;

namespace FischMacroCS.Core;

/// <summary>Keeps the result of every paid appraisal in a file that is never trimmed, one line per roll.</summary>
internal sealed class AppraisalTally(string path)
{
    internal const string FileName = "appraisal-tally.csv", Unread = "(not read)";
    private const string Header = "Time,Item,Result,Fee";
    private static readonly string[] Attributes = ["Big", "Giant", "Shiny", "Sparkling"];

    internal readonly record struct Roll(DateTime Time, string Item, string Result, long Fee)
    {
        /// <summary>The mutation without "Shiny" and the like, or nothing.</summary>
        internal string Mutation => Result == Unread ? "" :
            string.Join(" ", Result.Split(' ', StringSplitOptions.RemoveEmptyEntries).Except(Attributes, StringComparer.OrdinalIgnoreCase));
    }

    private readonly List<Roll> _run = new();

    internal void Add(string item, AppraisalResult result, long fee, DateTime time)
    {
        // The result's name is the modifiers and then the item.
        string read = result.Reading is AppraisalReading.Other or AppraisalReading.Target
            ? result.Name.EndsWith(item, StringComparison.OrdinalIgnoreCase) ? result.Name[..^item.Length].Trim() : result.Name.Trim()
            : Unread;
        var roll = new Roll(time, item.Replace(',', ' '), read.Replace(',', ' '), fee);
        _run.Add(roll);
        try
        {
            string line = string.Create(CultureInfo.InvariantCulture, $"{roll.Time:yyyy-MM-dd HH:mm:ss},{roll.Item},{roll.Result},{roll.Fee}{Environment.NewLine}");
            File.AppendAllText(path, File.Exists(path) ? line : Header + Environment.NewLine + line, Encoding.UTF8);
        }
        // For example while the file is open in Excel. The run goes on.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    internal string RunSummary() => Summary(_run, ", ");

    internal static List<Roll> Load(string path)
    {
        var rolls = new List<Roll>();
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            while (reader.ReadLine() is string line)
                if (line.Split(',') is [var time, var item, var result, var fee] &&
                    DateTime.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when) &&
                    long.TryParse(fee, NumberStyles.Integer, CultureInfo.InvariantCulture, out long paid))
                    rolls.Add(new(when, item, result, paid));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return rolls;
    }

    /// <summary>How many rolls had a mutation, and how often each came up.</summary>
    internal static string Summary(IReadOnlyCollection<Roll> rolls, string separator)
    {
        if (rolls.Count == 0) return "No rolls yet.";
        int hits = rolls.Count(r => r.Mutation.Length > 0);
        var names = rolls.Select(r => r.Mutation)
            .Concat(rolls.SelectMany(r => r.Result.Split(' ').Intersect(Attributes, StringComparer.OrdinalIgnoreCase)))
            .Where(n => n.Length > 0).GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => $"{g.Key} {g.Count():N0}").ToArray();
        string share = hits == 0 ? "" : $" (1 in {(double)rolls.Count / hits:0.#})";
        return $"{rolls.Count:N0} roll{(rolls.Count == 1 ? "" : "s")}, {rolls.Sum(r => r.Fee):N0} C$, {hits:N0} with a mutation{share}." +
            (names.Length == 0 ? "" : Environment.NewLine + string.Join(separator, names));
    }
}
