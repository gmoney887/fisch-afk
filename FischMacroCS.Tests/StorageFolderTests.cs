using System.IO;
using System.Text.Json;
using FischMacroCS.Core;

namespace FischMacroCS.Tests;

public sealed class StorageFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fisch-storage-" + Guid.NewGuid().ToString("N"));
    public StorageFolderTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);
    private void Config(string folder) => File.WriteAllText(Path.Combine(_root, "config.json"), JsonSerializer.Serialize(new Settings { StorageFolder = folder }));

    [Fact]
    public void WithoutAChoiceEverythingStaysTogether()
    {
        Assert.Equal((_root, null), AppDataPaths.ResolveStorage(_root));
        Config("");
        Assert.Equal((_root, null), AppDataPaths.ResolveStorage(_root));
        File.WriteAllText(Path.Combine(_root, "config.json"), "{ \"RodSlot\": \"1\" }"); // Saved by an older version.
        Assert.Equal((_root, null), AppDataPaths.ResolveStorage(_root));
        File.WriteAllText(Path.Combine(_root, "config.json"), "{ damaged");
        Assert.Equal((_root, null), AppDataPaths.ResolveStorage(_root));
    }

    [Fact]
    public void TheChosenFolderIsCreatedAndLeftClean()
    {
        string chosen = Path.Combine(_root, "other", "FischAFKPro");
        Config(chosen);
        Assert.Equal((chosen, null), AppDataPaths.ResolveStorage(_root));
        Assert.Empty(Directory.GetFileSystemEntries(chosen));
    }

    [Fact]
    public void AFolderThatCannotBeUsedFallsBackAndSaysSo()
    {
        string blocked = Path.Combine(_root, "file");
        File.WriteAllText(blocked, "");
        foreach (string folder in new[] { Path.Combine(blocked, "FischAFKPro"), "relative" })
        {
            Config(folder);
            var (used, problem) = AppDataPaths.ResolveStorage(_root);
            Assert.Equal(_root, used);
            Assert.Contains(folder, problem);
        }
    }

    [Fact]
    public void TheAppKeepsToItsOwnFolder()
    {
        Assert.Equal(Path.Combine(_root, "FischAFKPro"), AppDataPaths.StorageFolderIn(_root));
        Assert.Equal(Path.Combine(_root, "FischAFKPro"), AppDataPaths.StorageFolderIn(Path.Combine(_root, "FischAFKPro")));
    }
}
