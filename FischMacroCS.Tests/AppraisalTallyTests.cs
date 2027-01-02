using System.IO;
using FischMacroCS.Core;

namespace FischMacroCS.Tests;

public class AppraisalTallyTests
{
    [Fact]
    public void KeepsEveryRollAcrossRuns()
    {
        string path = Path.Combine(Path.GetTempPath(), $"tally-{Guid.NewGuid():N}.csv");
        try
        {
            var time = new DateTime(2027, 1, 1, 20, 44, 2);
            var first = new AppraisalTally(path);
            first.Add("Driftwood", new(AppraisalReading.Other, "Driftwood"), 5, time);
            first.Add("Driftwood", new(AppraisalReading.Other, "Shiny Sparkling Negative Driftwood"), 14, time);
            first.Add("Driftwood", new(AppraisalReading.Unreadable), 5, time);
            var second = new AppraisalTally(path);
            second.Add("Driftwood", new(AppraisalReading.Target, "New Years Driftwood"), 6, time);
            second.Add("Driftwood", new(AppraisalReading.Other, "Negative Driftwood"), 6, time);
            second.Add("Driftwood", new(AppraisalReading.Other, "Shiny Driftwood"), 1000, time);

            var rolls = AppraisalTally.Load(path);
            Assert.Equal(7, File.ReadAllLines(path).Length);
            Assert.Equal("Shiny Sparkling Negative", rolls[1].Result);
            Assert.Equal(time, rolls[1].Time);
            string n = Environment.NewLine;
            Assert.Equal($"6 rolls, 1,036 C$, 3 with a mutation (1 in 2).{n}Negative 2, Shiny 2, New Years 1, Sparkling 1", AppraisalTally.Summary(rolls, ", "));
            Assert.StartsWith("3 rolls, 1,012 C$, 2 with a mutation", second.RunSummary());

            // Open in another program: the run goes on.
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                second.Add("Driftwood", new(AppraisalReading.Other, "Driftwood"), 5, time);
            Assert.StartsWith("4 rolls", second.RunSummary());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void StartsEmpty() => Assert.Equal("No rolls yet.", AppraisalTally.Summary(AppraisalTally.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv")), ", "));
}
