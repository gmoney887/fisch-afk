using System.IO;

namespace FischMacroCS.Core;

/// <summary>Deletes the oldest exported reports and appraisal pictures, so that they never crowd out new recordings.</summary>
internal static class StorageCleanup
{
    public const long ReportBytes = 256L * 1024 * 1024;
    public const int AppraisalProblems = 20;
    // A report can still be on its way to GitHub, and an unclear upload is repeated with the same file.
    private static readonly TimeSpan ReportGrace = TimeSpan.FromDays(1);

    public static void TrimReports(string recordings, long limit = ReportBytes)
    {
        var skipLinks = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
        var reports = new[] { Path.Combine(recordings, "exports"), Path.Combine(recordings, "incident-archive", "exports") }
            .Where(Directory.Exists).SelectMany(d => new DirectoryInfo(d).EnumerateFiles("*_diagnostic.zip", skipLinks))
            .OrderBy(f => f.LastWriteTimeUtc).ToArray();
        long bytes = reports.Sum(f => f.Length);
        foreach (var report in reports)
        {
            if (bytes <= limit || DateTime.UtcNow - report.LastWriteTimeUtc < ReportGrace) return;
            long length = report.Length;
            try
            {
                report.Delete();
                foreach (string note in Directory.GetFiles(report.DirectoryName!, report.Name + ".*")) File.Delete(note);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; } // Open somewhere. Next time.
            bytes -= length;
        }
    }

    /// <summary>Every folder holds what one appraisal run saw when it stopped. They are named by date.</summary>
    public static void TrimAppraisalProblems(string directory, int keep = AppraisalProblems)
    {
        if (!Directory.Exists(directory)) return;
        foreach (string old in Directory.GetDirectories(directory).Where(d => DateTime.TryParseExact(Path.GetFileName(d), "yyyyMMdd-HHmmss",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)).OrderDescending(StringComparer.Ordinal).Skip(keep))
        {
            try { Directory.Delete(old, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
