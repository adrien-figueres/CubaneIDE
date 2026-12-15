using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cubane.Core.Files;
using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class ProjectScanTests
{
    [Fact]
    public async Task SearchPreservesPositionsAndPreviewsAcrossMixedLineEndings()
    {
        using var root = new TempDirectory();
        var path = root.File("texte.txt");
        var longLine = new string('a', 100) + "ici" + new string('b', 300);
        File.WriteAllText(path, $"\r\n\r😀 iciici\n{longLine}\rici", Encoding.Unicode);
        var result = await ProjectTextSearch.SearchAsync(root.Path, "ICI");
        Assert.False(result.Partial);
        Assert.Equal(new[] { (3, 4), (3, 7), (4, 101), (5, 1) },
            result.Hits.Select(h => (h.Line, h.Column)));
        Assert.Equal(longLine.Substring(40, 240), result.Hits[2].Preview);
        Assert.Equal("ici", result.Hits[3].Preview);
    }

    [Fact]
    public async Task SearchReadsExactlyUpToLimitAndIgnoresUnusedBuffer()
    {
        using var root = new TempDirectory();
        const int limit = 512 * 1024;
        File.WriteAllText(root.File("exact"), new string('x', limit - 3) + "fin");
        File.WriteAllText(root.File("grand"), new string('x', limit) + "fin");
        Directory.CreateDirectory(root.File("sous"));
        File.WriteAllText(root.File("sous/court"), "x");
        var result = await ProjectTextSearch.SearchAsync(root.Path, "fin");
        Assert.True(result.Partial);
        Assert.Equal(3, result.ScannedFiles);
        Assert.Equal(limit - 2, Assert.Single(result.Hits).Column);
    }

    [Fact]
    public async Task SearchesDoNotFollowDirectoryLinkBackToProject()
    {
        using var root = new TempDirectory();
        File.WriteAllText(root.File("unique.txt"), "unique");
        try { Directory.CreateSymbolicLink(root.File("boucle"), root.Path); }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows()) { return; }
        catch (IOException ex) when (OperatingSystem.IsWindows() && (ex.HResult & 0xffff) == 1314) { return; }
        Assert.Single(FileSearch.FindByName(root.Path, "unique", maxResults: 2));
        Assert.Single((await ProjectTextSearch.SearchAsync(root.Path, "unique")).Hits);
    }

    [Fact]
    public void NameSearchHonorsCancellationWithinOneDirectory()
    {
        using var root = new TempDirectory();
        File.WriteAllText(root.File("b.txt"), "");
        File.WriteAllText(root.File("a.txt"), "");
        using var cts = new CancellationTokenSource();
        using var files = FileSearch.FindByName(root.Path, ".txt", ct: cts.Token).GetEnumerator();
        Assert.True(files.MoveNext());
        Assert.Equal(root.File("a.txt"), files.Current);
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => files.MoveNext());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DigestMatchesOriginalJsonBytes(bool capture)
    {
        using var root = new TempDirectory();
        string[] names = ["a & b.txt", "été.txt"];
        foreach (var name in names) File.WriteAllText(root.File(name), name);
        var snapshot = ProjectSnapshot.Capture(root.Path, captureContent: capture);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var name in names)
        {
            var file = new FileInfo(root.File(name));
            var digest = capture ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file.FullName))) : null;
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(new object?[]
                { name, file.Length, file.LastWriteTimeUtc.Ticks, digest }));
        }
        Assert.Equal((Convert.ToHexString(hash.GetHashAndReset()), !capture), snapshot.GetDigest());
    }
}
