using OpenCvSharp;

namespace FischMacroCS.Core;

internal enum AppraisalReading { Missing, Unreadable, Other, Target }
internal readonly record struct AppraisalResult(AppraisalReading Reading, string Name = "");

internal readonly record struct AppraisalQuote(Point Button, long Cost);

internal sealed record AppraisalBalance(int Width, byte[] Pixels, int InkCount)
{
    internal double Difference(AppraisalBalance other)
    {
        if (Pixels.Length != other.Pixels.Length || Width != other.Width) return 1;
        using var first = Mat.FromPixelData(Pixels.Length / Width, Width, MatType.CV_8UC1, Pixels);
        using var second = Mat.FromPixelData(Pixels.Length / Width, Width, MatType.CV_8UC1, other.Pixels);
        return Cv2.Norm(first, second, NormTypes.L1) / (255 * (double)Math.Max(InkCount, other.InkCount));
    }
}

internal static class AppraisalWorkflow
{
    // Only positively identified modifiers are evidence that another paid roll is appropriate.
    internal static readonly string[] Modifiers = ("Big Giant Shiny Sparkling Mourned Shrouded Crimson Fallen Mythical Abyssal Spirit " +
        "Greedy Boreal Vined Fossilized Scorched Hexed Midas Lunar Electric Glossy Silver Coral Mosaic Frozen Darkened Translucent " +
        "Negative Amber Albino Poisoned Decayed Bioluminescent Entrenched Gusty Honey Petrified " +
        // Seen from the Appraiser in game, though the wiki's table leaves it out.
        "Alpha " +
        // Seasonal: Holiday, Countdown and Merrylit were seen at the Drowned Appraiser, the others are listed as appraisable during events.
        "Holiday Countdown Merrylit Festive Jolly Merry Gingerbread Peppermint Minty Gravy Popsicle Birthday Summer Eerie Frightful Spooky " +
        "Awesome Ghastly Sinister Beachy Beached Tanned Super-Tanned Liberty Sweet Tropical Paradise")
        .Split(' ').Append("Jingle Bell").Append("New Years").Append("Lucky Gold").ToArray();

    /// <summary>The player can want several mutations, separated by commas; any of them ends the run.</summary>
    internal static string[] Wanted(string mutations) => mutations.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
        .Select(m => string.Join(" ", m.Split(' ', StringSplitOptions.RemoveEmptyEntries))).Where(m => m.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    /// <summary>The known mutation that a wanted name that isn't one may be a slip for.</summary>
    internal static string? Suggest(string wanted) => Modifiers.Select(m => (Name: m, Distance: Distance(Letters(wanted), Letters(m))))
        .Where(m => m.Distance <= Math.Max(1, wanted.Length / 3)).OrderBy(m => m.Distance).Select(m => m.Name).FirstOrDefault();

    internal static AppraisalResult Identify(string modifiers, string item, string mutation)
    {
        string[] words = modifiers.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string padded = " " + string.Join(" ", words) + " ";
        string[] wanted = Wanted(mutation);
        if (wanted.Any(w => padded.Contains(" " + w + " ", StringComparison.OrdinalIgnoreCase)))
            return new(AppraisalReading.Target, string.Join(" ", words.Append(item)));
        // The only question is whether the wanted mutation is on the line. A word anywhere
        // near it (a dropped or swapped letter, or its first letters with the rest hidden)
        // concludes nothing, so no roll is paid for. Any other word, known or not, means "not
        // the one we want"; known modifiers, also read loosely ("Spar•kbn.g"), name the result.
        var named = new List<string>();
        foreach (string word in words)
        {
            string letters = Letters(word);
            if (letters.Length == 0) continue;
            string? exact = Modifiers.FirstOrDefault(m => m.Equals(letters, StringComparison.OrdinalIgnoreCase));
            if (exact != null && letters == Letters(word.Trim('.', ',', '"', '\'', '[', ']'))) { named.Add(exact); continue; }
            if (NearMutation(word, mutation)) return new(AppraisalReading.Unreadable);
            // The NPC's dialogue can hide a long modifier's tail ("Sparldi:jy"). Its clean first
            // four letters and about its length then name it, if they name only one modifier
            // and do not begin the wanted mutation.
            if (wanted.Select(Letters).Any(start => start.Length > 0 && letters.StartsWith(start[..Math.Min(4, start.Length)], StringComparison.Ordinal)))
                return new(AppraisalReading.Unreadable);
            var prefixed = letters.Length < 6 ? [] : Modifiers.Where(m => m.Length >= 6 &&
                letters.StartsWith(m[..4], StringComparison.OrdinalIgnoreCase) && Math.Abs(letters.Length - m.Length) <= 2).ToArray();
            if (prefixed.Length == 1) { named.Add(prefixed[0]); continue; }
            var close = Modifiers.Select(m => (m, d: Distance(letters, m.ToLowerInvariant())))
                .Where(c => c.d <= c.m.Length / 4).OrderBy(c => c.d).ToArray();
            if (close.Length == 1 || (close.Length > 1 && close[1].d > close[0].d)) named.Add(close[0].m);
        }
        return new(AppraisalReading.Other, string.Join(" ", named.Append(item)).Trim());
    }

    internal static bool NearMutation(string word, string mutation)
    {
        string letters = Letters(word);
        return letters.Length > 0 && Wanted(mutation).Select(Letters).Any(want => want.Length > 0 && Distance(letters, want) <= want.Length / 3 + 1);
    }

    private static string Letters(string text) => new(text.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());

    internal static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int above = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[b.Length];
    }

    // Fisch draws the player's own "[AFK]" status tag over the held item's name, so the
    // name can come back from OCR as "Froz[AFK]Pike" or split around the tag. Accept a
    // reading made of the item's own start and end with only the tag (and its brackets)
    // in between. A bare suffix such as "Pike" for "Frozen Pike" is never accepted.
    internal static bool NameMatches(string reading, string item, bool loose = false)
    {
        static string Letters(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        string want = Letters(item);
        if (want.Length == 0) return false;
        string raw = Letters(reading);
        if (raw == want) return true;
        // Read from a cleaned band right above the Kg line, a styled name can lose a letter or
        // two ("Frozeh Pike", "IFrozen PikÄ"). There, accept about one slip per eight letters.
        if (loose && want.Length >= 6 && Distance(raw, want) <= Math.Max(1, want.Length / 8 + 1) - (want.Length < 8 ? 1 : 0))
            return true;
        int tag = raw.IndexOf("afk", StringComparison.Ordinal);
        if (tag < 0 || want.Contains("afk", StringComparison.Ordinal)) return false;
        string seen = raw.Remove(tag, 3);
        if (seen == want) return true;
        int prefix = 0;
        while (prefix < seen.Length && prefix < want.Length && seen[prefix] == want[prefix]) prefix++;
        int suffix = 0;
        while (suffix < seen.Length - prefix && suffix < want.Length - prefix &&
               seen[^(suffix + 1)] == want[^(suffix + 1)]) suffix++;
        // Up to two stray glyphs are the tag's brackets read as letters ("l", "I", "1").
        return prefix >= 2 && suffix >= 2 && seen.Length - prefix - suffix <= 2 &&
               prefix + suffix >= Math.Max(4, (want.Length + 1) / 2);
    }

    internal static string Run(Func<AppraisalResult> held, Func<AppraisalBalance?> balance, Func<AppraisalQuote?> choice,
        Action<Point> click, Action<int> delay, IClock clock, CancellationToken cancellation, int limit, Action<string> progress,
        Action<AppraisalResult, long>? rolled = null)
    {
        int confirmed = 0;
        long spent = 0, lastFee = 0;
        string Status(string message) => $"{confirmed} paid roll{(confirmed == 1 ? "" : "s")}, {spent:N0} C$ spent. {message}";
        bool Wait(Func<bool> check)
        {
            long start = clock.Timestamp;
            do
            {
                cancellation.ThrowIfCancellationRequested();
                if (check()) return true;
                delay(100);
            } while (clock.ElapsedMilliseconds(start) < 12000);
            return false;
        }

        AppraisalResult current = default;
        // Glowing billboards read cleanly only on some frames. After a roll a reading counts once
        // it has been seen twice in this wait (not necessarily in a row), so a billboard still
        // showing the old result is not taken for the new one. The check just before paying
        // only asks that the item is still there and still not the one we want.
        bool ReadEquipped(bool recheck = false)
        {
            var seen = new HashSet<AppraisalResult>();
            return Wait(() =>
            {
                current = held();
                if (current.Reading == AppraisalReading.Target) return true;
                if (current.Reading != AppraisalReading.Other) return false;
                return recheck || !seen.Add(current);
            });
        }

        while (true)
        {
            bool read = ReadEquipped();
            if (confirmed > 0) rolled?.Invoke(read ? current : new(AppraisalReading.Unreadable), lastFee);
            if (!read)
                return Status("Could not read the equipped item and its mutation. Keep the name and weight visible.");
            if (current.Reading == AppraisalReading.Target) return Status($"Found {current.Name}.");
            if (confirmed > 0)
            {
                progress(Status($"Last result: {current.Name}."));
                if (limit > 0 && confirmed >= limit) return Status($"Roll limit reached. Last result: {current.Name}.");
            }
            AppraisalBalance? before = null;
            if (!Wait(() => (before = balance()) != null)) return Status("Could not read the C$ balance.");
            AppraisalQuote? quote = null;
            if (!Wait(() => (quote = choice()).HasValue))
                return Status("Open the Appraiser's “Can you appraise it again?” choice with the fee visible.");
            if (!ReadEquipped(recheck: true)) return Status("Equipped item changed or became unreadable.");
            if (current.Reading == AppraisalReading.Target) return Status($"Found {current.Name}.");
            // The fee changes from roll to roll; only the choice itself must still be open.
            // One OCR pass can miss the line under the NPC's own text; give it a few looks.
            AppraisalQuote? latest = null;
            if (!Wait(() => (latest = choice()).HasValue))
                return Status("The Appraiser's “Can you appraise it again?” choice closed.");
            long fee = latest.Value.Cost;

            cancellation.ThrowIfCancellationRequested();
            click(latest.Value.Button);
            progress(Status($"Waiting for the {fee:N0} C$ charge for roll {confirmed + 1}."));

            // An appraisal receipt can name the old mutation. Require a visibly different
            // cash counter that settles on two captures before examining the new item.
            bool Charged()
            {
                AppraisalBalance? previous = null;
                return Wait(() =>
                {
                    var after = balance();
                    bool charged = after != null && before!.Difference(after) > .012 &&
                        previous != null && previous.Difference(after) < .006;
                    previous = after;
                    return charged;
                });
            }
            if (!Charged())
            {
                // The game can miss a click, such as one that only brings its window to the front. When the
                // balance still reads the same, the option is still offered and the item is still not the
                // wanted one, nothing was paid: click once more.
                const string unconfirmed = "The cash counter did not confirm the last click. Check your balance and equipped item.";
                if (balance() is not AppraisalBalance now || before!.Difference(now) >= .006) return Status(unconfirmed);
                if (choice() is not AppraisalQuote again) return Status(unconfirmed);
                if (!ReadEquipped()) return Status("Equipped item changed or became unreadable.");
                if (current.Reading == AppraisalReading.Target) return Status($"Found {current.Name}.");
                cancellation.ThrowIfCancellationRequested();
                fee = again.Cost;
                click(again.Button);
                progress(Status($"The last click did nothing. Clicked again, waiting for the {fee:N0} C$ charge for roll {confirmed + 1}."));
                if (!Charged()) return Status(unconfirmed);
            }
            spent += fee;
            lastFee = fee;
            confirmed++;
            progress(Status("Checking the equipped item."));
            if (!Wait(() => choice().HasValue)) return Status("The repeat appraisal choice did not return.");
        }
    }
}
