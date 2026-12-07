using Cubane.Core.Agents;
using System.Runtime.Versioning;

namespace Cubane.Core.Tests;

public class DetectedOnlyProviderTests
{
    /// <summary>Script exécutable qui imite une CLI dont « --version » échoue (dépendance absente).</summary>
    [UnsupportedOSPlatform("windows")]
    private static string FailingCli(string dir)
    {
        var path = Path.Combine(dir, "codex");
        File.WriteAllText(path, "#!/bin/sh\necho 'node: error while loading shared libraries: libatomic.so.1' >&2\nexit 127\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    [Fact]
    public async Task FailingVersionCommandIsReportedNotTakenForAVersion()
    {
        if (OperatingSystem.IsWindows())
            return; // script shell : vérifié sous Linux (WSL)
        var dir = Directory.CreateTempSubdirectory("cubane-detected-").FullName;
        try
        {
            var exe = FailingCli(dir);
            var d = await DetectedOnlyProvider.Codex(() => exe).DetectAsync();
            Assert.True(d.Installed);
            Assert.True(d.VersionFailed);
            Assert.Null(d.Version);
            Assert.Contains("a échoué (code 127) : node: error while loading shared libraries", d.Error);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
