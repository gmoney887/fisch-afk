using System.IO;
using FischMacroCS.Core;

namespace FischMacroCS.Tests;

public sealed class StorageCleanupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fisch-cleanup-" + Guid.NewGuid().ToString("N"));
    public StorageCleanupTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);

    private string Report(string folder, string name, double daysOld, int bytes = 100)
    {
        string path = Path.Combine(_root, folder, name + "_diagnostic.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        File.WriteAllText(path + ".prepared.json", "{}");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysOld));
        return path;
    }

    [Fact]
    public void TheOldestReportsGoFirstWithTheirNotes()
    {
        string oldest = Report("exports", "a", 30), older = Report("incident-archive/exports", "b", 20), kept = Report("exports", "c", 10);
        string other = Path.Combine(_root, "exports", "my-notes.txt");
        File.WriteAllText(other, "mine");
        StorageCleanup.TrimReports(_root, 150);
        Assert.False(File.Exists(oldest)); Assert.False(File.Exists(oldest + ".prepared.json"));
        Assert.False(File.Exists(older));
        Assert.True(File.Exists(kept)); Assert.True(File.Exists(kept + ".prepared.json"));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void ReportsBelowTheLimitOrFromTodayStay()
    {
        string old = Report("exports", "a", 300);
        StorageCleanup.TrimReports(_root, 100);
        Assert.True(File.Exists(old));
        string today = Report("exports", "b", .1, 500);
        StorageCleanup.TrimReports(_root, 100);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(today));
    }

    [Fact]
    public void OnlyTheNewestAppraisalPicturesStay()
    {
        foreach (string name in new[] { "20261201-101010", "20261202-101010", "20261203-101010", "keep-me" })
            Directory.CreateDirectory(Path.Combine(_root, name));
        StorageCleanup.TrimAppraisalProblems(_root, 2);
        Assert.Equal(["20261202-101010", "20261203-101010", "keep-me"], Directory.GetDirectories(_root).Select(Path.GetFileName).Order());
    }
}
