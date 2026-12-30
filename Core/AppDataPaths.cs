using System.IO;
using System.Text.Json;
namespace FischMacroCS.Core;

public static class AppDataPaths
{
    public static IEnumerable<string> RecordingRoots(string current)
    {
        return new[] { current, Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "recordings") }
            .SelectMany(root => new[] { root, Path.Combine(root, "incident-archive") })
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }
    // Hosts such as the regression runner can isolate storage before loading application types.
    // Ordinary desktop startup leaves this process-local override unset.
    public static string Root { get; } = Path.GetFullPath(
        AppContext.GetData("FischAFKPro.DataRoot") as string ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FischAFKPro"));

    // Settings always stay in Root, because they say where everything else goes. The choice is read once,
    // so that a running session never splits its files over two folders.
    private static readonly Lazy<(string Folder, string? Problem)> Chosen = new(() => ResolveStorage(Root));
    /// <summary>Recordings, clips, missed fish, appraisal pictures and logs.</summary>
    public static string Storage => Chosen.Value.Folder;
    /// <summary>Why the chosen folder is not in use, for example because its drive is gone.</summary>
    public static string? StorageProblem => Chosen.Value.Problem;

    internal static (string Folder, string? Problem) ResolveStorage(string root)
    {
        string? chosen = null;
        try
        {
            string config = Path.Combine(root, "config.json");
            if (!File.Exists(config)) return (root, null);
            using var document = JsonDocument.Parse(File.ReadAllText(config));
            if (document.RootElement.TryGetProperty(nameof(Settings.StorageFolder), out var value)) chosen = value.GetString();
            if (string.IsNullOrWhiteSpace(chosen)) return (root, null);
            CheckWritable(chosen);
            return (Path.GetFullPath(chosen), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        { return (root, chosen == null ? null : $"{chosen} can't be used: {ex.Message}"); }
    }

    /// <summary>Throws when files can't be written there.</summary>
    internal static void CheckWritable(string folder)
    {
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("Choose a full path.");
        Directory.CreateDirectory(folder);
        string probe = Path.Combine(folder, $".write-check-{Guid.NewGuid():N}");
        File.WriteAllText(probe, "");
        File.Delete(probe);
    }

    /// <summary>The app keeps to a folder of its own inside whatever the player picks.</summary>
    internal static string StorageFolderIn(string picked) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(picked)).Equals("FischAFKPro", StringComparison.OrdinalIgnoreCase)
            ? Path.TrimEndingDirectorySeparator(picked) : Path.Combine(picked, "FischAFKPro");

    public static string StoragePath(string name)
    {
        Directory.CreateDirectory(Storage);
        return Path.Combine(Storage, name);
    }

    public static string FilePath(string name)
    {
        Directory.CreateDirectory(Root);
        return Path.Combine(Root, name);
    }
}
