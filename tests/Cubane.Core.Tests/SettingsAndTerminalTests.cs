using System.Collections.Concurrent;
using Cubane.Core.Settings;
using Cubane.Core.Terminal;

namespace Cubane.Core.Tests;

public class SettingsStoreTests
{
    [Fact]
    public async Task SaveThenLoad_RoundTripsSession()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);
        var settings = new AppSettings
        {
            Theme = "Light",
            EditorFontSize = 17,
            LastFolder = dir.Path,
            OpenFiles = [dir.File("a.txt"), dir.File("b.txt")],
            ActiveFile = dir.File("b.txt"),
            Window = new WindowPlacement { Width = 1000, Height = 700, Maximized = true },
        };
        settings.AddRecentFolder(dir.Path);

        await store.SaveAsync(settings);
        var loaded = new SettingsStore(dir.Path).Load();

        Assert.Equal("Light", loaded.Theme);
        Assert.Equal(17, loaded.EditorFontSize);
        Assert.Equal(settings.OpenFiles, loaded.OpenFiles);
        Assert.Equal(settings.ActiveFile, loaded.ActiveFile);
        Assert.Equal([dir.Path], loaded.RecentFolders);
        Assert.True(loaded.Window!.Maximized);
        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);

        var settings = store.Load();

        Assert.Null(store.LastLoadError);
        Assert.Equal("Dark", settings.Theme);
    }

    [Fact]
    public async Task Load_CorruptFile_ReturnsDefaultsAndKeepsBackup()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);
        await File.WriteAllTextAsync(store.FilePath, "{ ceci n'est pas du json");

        var settings = store.Load();

        Assert.NotNull(store.LastLoadError);
        Assert.Equal("Dark", settings.Theme);
        Assert.True(File.Exists(store.FilePath + ".bak"));
    }

    [Fact]
    public void AddRecentFolder_DeduplicatesAndCaps()
    {
        var settings = new AppSettings();
        for (var i = 0; i < 15; i++)
            settings.AddRecentFolder($"/projets/{i}");
        settings.AddRecentFolder("/projets/5");

        Assert.Equal(AppSettings.MaxRecentFolders, settings.RecentFolders.Count);
        Assert.Equal("/projets/5", settings.RecentFolders[0]);
        Assert.Single(settings.RecentFolders, f => f == "/projets/5");
    }

    [Fact]
    public void AddRecentFolder_WithoutMoveToFront_KeepsExistingPlace()
    {
        var settings = new AppSettings();
        settings.AddRecentFolder("/projets/b");
        settings.AddRecentFolder("/projets/a");

        settings.AddRecentFolder("/projets/b", moveToFront: false);
        Assert.Equal(["/projets/a", "/projets/b"], settings.RecentFolders);

        settings.AddRecentFolder("/projets/c", moveToFront: false);
        Assert.Equal(["/projets/c", "/projets/a", "/projets/b"], settings.RecentFolders);
    }
}

public class TerminalTests
{
    [Fact]
    public void StripAnsi_RemovesColorAndTitleSequences()
    {
        var text = "\u001b[31mrouge\u001b[0m \u001b]0;titre\u0007ok";
        Assert.Equal("rouge ok", TerminalSession.StripAnsi(text));
    }

    [Fact]
    public void Resolve_DefaultShellExists()
    {
        var shell = ShellResolver.Resolve(null, null);
        Assert.True(File.Exists(shell.Executable) || ShellResolver.FindOnPath(shell.Executable) is not null,
            $"Shell introuvable : {shell.Executable}");
    }

    [Theory]
    [InlineData("echo cubane-ok", "cubane-ok")]
    [InlineData("echo 'héllo-cubane'", "héllo-cubane")]
    public async Task Session_RunsCommandAndReportsOutput(string command, string expected)
    {
        using var dir = new TempDirectory();
        var shell = ShellResolver.Resolve(null, null);
        await using var session = new TerminalSession(shell, dir.Path);
        var output = new ConcurrentQueue<string>();
        session.OutputReceived += output.Enqueue;

        session.Start();
        session.SendLine(command);

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline && !string.Concat(output).Contains(expected))
            await Task.Delay(100);

        Assert.True(string.Concat(output).Contains(expected), "Sortie reçue : " + string.Concat(output));
    }
}
