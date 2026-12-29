using System.Text;
using FischMacroCS.Vision;
using OpenCvSharp;

namespace FischMacroCS.Core;

/// <summary>What the crate workflow shows an observer that keeps count of a run.</summary>
public interface ICrateObserver
{
    /// <summary>The verified dialog, just before Yes is clicked. Can repeat for one stack.</summary>
    void Confirming(Mat frame);
    /// <summary>That dialog closed.</summary>
    void Opened();
    /// <summary>A frame that should show the reward of the last opened stack. Can repeat for one stack.</summary>
    void Reward(Mat frame);
    /// <summary>The inventory showed that the last stack was not opened after all.</summary>
    void NotOpened();
    /// <summary>The inventory cells that were left because they could not be opened, at the end of the run.</summary>
    void Skipped(IReadOnlyList<Mat> cells);
}

/// <summary>
/// Counts the crates and items of one run. The workflow only waits for small crops to be copied:
/// reading them takes longer than a click should, so it happens in the background.
/// </summary>
/// <param name="search">The searched text when the run is not about crates.</param>
internal sealed class CrateTally(Func<Mat, double, AppraisalTextReader.Word[][]> read, string? search = null) : ICrateObserver, IDisposable
{
    private sealed class Stack
    {
        public string? Crate;
        public int Crates = 1;
        public List<CrateRewardReader.Item>? Items;
        public readonly Stack<(Mat Image, int ViewportHeight)> Rewards = new();
    }

    private readonly object _gate = new();
    private readonly List<Stack> _stacks = [];
    private (Mat Image, int ViewportHeight)? _prompt;
    private readonly List<string> _skipped = [];
    private Task _reading = Task.CompletedTask;

    public void Confirming(Mat frame)
    {
        _prompt?.Image.Dispose();
        _prompt = (CrateRewardReader.Prompt(frame), frame.Height);
    }

    public void Opened()
    {
        ReadLastReward();
        var stack = new Stack();
        lock (_gate) _stacks.Add(stack);
        if (_prompt is not { } prompt) return;
        _prompt = null;
        Queue(() =>
        {
            using (prompt.Image)
                if (CrateRewardReader.ReadPrompt(prompt.Image, prompt.ViewportHeight, read) is { } opened) (stack.Crate, stack.Crates) = opened;
        });
    }

    public void Reward(Mat frame)
    {
        lock (_gate) if (_stacks.Count > 0) _stacks[^1].Rewards.Push((CrateRewardReader.Notification(frame), frame.Height));
    }

    // Reads the latest look first. By then the notification has faded in and older ones are gone.
    private void ReadLastReward()
    {
        Stack stack;
        Stack? previous;
        lock (_gate)
        {
            if (_stacks.Count == 0) return;
            stack = _stacks[^1];
            previous = _stacks.Count > 1 ? _stacks[^2] : null;
        }
        var looks = stack.Rewards.ToArray();
        stack.Rewards.Clear();
        if (looks.Length > 0) Queue(() =>
        {
            foreach (var (image, viewportHeight) in looks)
                using (image)
                {
                    if (stack.Items is { Count: > 0 } && stack.Items.All(i => i.Certain)) continue;
                    if (CrateRewardReader.ReadNewest(image, viewportHeight, read, search == null ? null : stack.Crate ?? search) is not { } items) continue;
                    if (image != looks[0].Image && items.Count > 0 && Shows(items, previous?.Items)) continue;
                    stack.Items = stack.Items == null ? items : CrateRewardReader.Merge(stack.Items, items);
                }
        });
    }

    // An early look can still show the reward of the stack before.
    private static bool Shows(List<CrateRewardReader.Item> look, List<CrateRewardReader.Item>? reward)
    {
        static bool Unread(CrateRewardReader.Item item) => item.Name.StartsWith("Unread", StringComparison.Ordinal);
        static bool Same(CrateRewardReader.Item a, CrateRewardReader.Item b) => a.Name == b.Name && (a.Count == b.Count || !(a.Certain && b.Certain));
        if (reward == null) return false;
        if (reward.Count == look.Count && look.Zip(reward).All(p => Same(p.First, p.Second) || Unread(p.First) || Unread(p.Second))) return true;
        // Some rows can be missing in one of them.
        var read = look.Where(i => !Unread(i)).ToArray();
        return read.Length > 0 && read.All(i => reward.Any(r => Same(i, r)));
    }

    public void NotOpened()
    {
        lock (_gate)
        {
            if (_stacks.Count == 0) return;
            foreach (var (image, _) in _stacks[^1].Rewards) image.Dispose();
            _stacks.RemoveAt(_stacks.Count - 1);
        }
    }

    public void Skipped(IReadOnlyList<Mat> cells)
    {
        foreach (var image in cells.Select(c => c.Clone()).ToArray())
            Queue(() =>
            {
                string? crate = null;
                try { using (image) crate = search ?? CrateRewardReader.ReadCell(image, read); }
                finally { lock (_gate) _skipped.Add(crate ?? "Unread crate type"); }
            });
    }

    private void Queue(Action work) => _reading = _reading.ContinueWith(_ =>
    {
        try { work(); }
        catch (Exception ex) { SessionLogger.Instance.LogError("Crate reward reading", ex); }
    }, TaskScheduler.Default);

    /// <summary>Waits for outstanding reading and describes the run, or returns null when nothing was opened.</summary>
    public string? Summary(int timeoutMs = 15000)
    {
        ReadLastReward();
        bool complete = _reading.Wait(timeoutMs);
        Stack[] stacks;
        string[] skipped;
        lock (_gate) (stacks, skipped) = (_stacks.ToArray(), _skipped.ToArray());
        if (stacks.Length + skipped.Length == 0) return null;
        static string Plural(int count, string noun) => $"{count:N0} {noun}{(count == 1 ? "" : "s")}";
        static void Section(StringBuilder text, string title, IEnumerable<(string Name, int Count)> entries)
        {
            var totals = entries.GroupBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => (g.First().Name, Count: g.Sum(e => e.Count)))
                .OrderByDescending(e => e.Count).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (totals.Length == 0) return;
            text.AppendLine().AppendLine(title);
            foreach (var (name, count) in totals) text.AppendLine(name is "C$" or "S$" ? $"  {count:N0} {name}" : $"  {count:N0} × {name}");
        }
        string unreadType = search == null ? "Unread crate type" : "Unread item type";
        var summary = new StringBuilder();
        summary.AppendLine($"Opened {Plural(stacks.Sum(s => s.Crates), search == null ? "crate" : "item")} from {Plural(stacks.Length, "stack")}.");
        Section(summary, search == null ? "Crates opened" : "Items opened", stacks.Select(s => (s.Crate ?? unreadType, s.Crates)));
        Section(summary, "Items obtained", stacks.SelectMany(s => s.Items ?? []).Select(i => (i.Name, i.Count)));
        Section(summary, "Stacks that could not be opened", skipped.Select(s => (s, 1)));
        int unread = stacks.Count(s => s.Items == null);
        if (unread > 0) summary.AppendLine().AppendLine($"The items from {Plural(unread, "stack")} could not be read, so the item totals are short.");
        int uncertain = stacks.SelectMany(s => s.Items ?? []).Count(i => !i.Certain);
        if (uncertain > 0) summary.AppendLine().AppendLine($"{Plural(uncertain, "item line")} could not be read for sure, so {(uncertain == 1 ? "its amount is an estimate" : "those amounts are estimates")} (1 if unreadable).");
        int unlisted = stacks.Count(s => s.Items is { Count: 0 });
        if (unlisted > 0) summary.AppendLine().AppendLine($"The game did not list an item for {Plural(unlisted, "stack")}.");
        if (!complete) summary.AppendLine().AppendLine("Reading was still going, so these totals are not final.");
        return summary.ToString().TrimEnd();
    }

    public void Dispose() => _prompt?.Image.Dispose();
}
