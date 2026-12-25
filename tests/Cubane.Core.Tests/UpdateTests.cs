using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Cubane.Core.Updates;
using Cubane.Core.Versioning;

namespace Cubane.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("cubane-update-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("1.000.01", "1.000.01")]
    [InlineData("v1.000.02", "1.000.02")]
    [InlineData("01.000.01", "1.000.01")]
    [InlineData("v01.000.01", "1.000.01")]
    [InlineData("9.999.99", "9.999.99")]
    public void Les_deux_formats_de_version_sont_lus(string text, string expected)
    {
        Assert.True(ReleaseVersion.TryParse(text, out var version));
        Assert.Equal(expected, version.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.0.1")]
    [InlineData("11.000.01")]
    [InlineData("1.000.1")]
    [InlineData("1.000.01-beta")]
    [InlineData("1.000.01\n")]
    public void Un_autre_format_est_refuse(string? text) => Assert.False(ReleaseVersion.TryParse(text, out _));

    [Theory]
    [InlineData("01.000.01", "1.000.02")]
    [InlineData("1.000.09", "1.000.10")]
    [InlineData("1.000.99", "1.001.01")]
    [InlineData("1.999.99", "2.000.01")]
    public void Les_versions_se_comparent_comme_des_nombres(string older, string newer)
    {
        Assert.True(ReleaseVersion.TryParse(older, out var a) && ReleaseVersion.TryParse(newer, out var b) && a < b && !(b < a));
    }

    [Fact]
    public void La_version_du_programme_suit_le_format() => Assert.NotNull(ReleaseVersion.Current);

    [Fact]
    public async Task Seule_une_version_plus_recente_est_proposee()
    {
        var feed = Feed("v1.000.02", new());
        Assert.Equal("1.000.02", (await feed.FindUpdateAsync(new(1, 0, 1)))?.Version.ToString());
        Assert.Null(await feed.FindUpdateAsync(new(1, 0, 2)));
        Assert.Null(await feed.FindUpdateAsync(new(1, 1, 1)));
        Assert.Null(await feed.FindUpdateAsync(null));
    }

    [Fact]
    public async Task Un_depot_sans_version_publique_ne_propose_rien() =>
        Assert.Null(await new ReleaseFeed(Client(_ => new(HttpStatusCode.NotFound))).GetLatestAsync());

    [Fact]
    public async Task Une_panne_n_est_pas_prise_pour_une_absence_de_mise_a_jour()
    {
        await Assert.ThrowsAsync<UpdateException>(() => new ReleaseFeed(Client(_ => throw new HttpRequestException())).GetLatestAsync());
        await Assert.ThrowsAsync<UpdateException>(() => new ReleaseFeed(Client(_ => new(HttpStatusCode.Forbidden))).GetLatestAsync());
        await Assert.ThrowsAsync<UpdateException>(() => new ReleaseFeed(Client(_ => new(HttpStatusCode.OK) { Content = new StringContent("{") })).GetLatestAsync());
    }

    [Theory]
    [InlineData("../pirate.exe")]
    [InlineData("https://exemple.fr/pirate.exe")]
    [InlineData(".cache")]
    [InlineData("")]
    public void Un_nom_de_fichier_etranger_est_ignore(string name) =>
        Assert.Equal("bon.exe", Assert.Single(ReleaseFeed.Parse(Json("v1.000.02", new() { [name] = [1], ["bon.exe"] = [2] }))!.Assets).Name);

    [Fact]
    public async Task Le_fichier_telecharge_est_controle()
    {
        var content = RandomNumberGenerator.GetBytes(300_000);
        var feed = Feed("v1.000.02", new() { ["a.exe"] = content });
        var release = (await feed.GetLatestAsync())!;
        var file = await feed.DownloadAsync(release, "a.exe", _root);
        Assert.Equal(content, File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(_root));
        await Assert.ThrowsAsync<UpdateException>(() => feed.DownloadAsync(release, "absent.exe", _root));
    }

    [Fact]
    public async Task Un_fichier_altere_n_est_jamais_garde()
    {
        var feed = Feed("v1.000.02", new() { ["a.exe"] = [1, 2, 3] }, altered: true);
        var release = (await feed.GetLatestAsync())!;
        await Assert.ThrowsAsync<UpdateException>(() => feed.DownloadAsync(release, "a.exe", _root));
        Assert.Empty(Directory.GetFiles(_root));
    }

    [Fact]
    public void Les_fichiers_sont_remplaces_sans_toucher_a_ceux_de_l_utilisateur()
    {
        var app = Installed();
        DesktopUpdate.ReplaceFiles(Archive("Cubane", "lib/moteur.so", "lib/neuf.so"), app);
        Assert.Equal("nouveau", File.ReadAllText(Path.Combine(app, "Cubane")));
        Assert.Equal("nouveau", File.ReadAllText(Path.Combine(app, "lib", "neuf.so")));
        Assert.Equal("à moi", File.ReadAllText(Path.Combine(app, "notes.txt")));
        Assert.False(Directory.Exists(Path.Combine(app, ".cubane-mise-a-jour")));
    }

    [Fact]
    public void Un_remplacement_rate_remet_la_version_precedente()
    {
        var app = Installed();
        // Un dossier occupe la place d'un fichier livré : le remplacement échoue en cours de route.
        Directory.CreateDirectory(Path.Combine(app, "zzz", "plein"));
        Assert.Throws<UpdateException>(() => DesktopUpdate.ReplaceFiles(Archive("Cubane", "lib/moteur.so", "zzz"), app));
        Assert.Equal("ancien", File.ReadAllText(Path.Combine(app, "Cubane")));
        Assert.Equal("ancien", File.ReadAllText(Path.Combine(app, "lib", "moteur.so")));
        Assert.Throws<UpdateException>(() => DesktopUpdate.ReplaceFiles(Archive("autre"), app));
        Assert.Equal("ancien", File.ReadAllText(Path.Combine(app, "Cubane")));
    }

    [Fact]
    public void Une_copie_compilee_sur_place_ne_se_remplace_pas_seule() =>
        Assert.Equal(DesktopInstallKind.Manual, new DesktopUpdate(_root).Kind);

    private string Installed()
    {
        var app = Path.Combine(_root, "app");
        Directory.CreateDirectory(Path.Combine(app, "lib"));
        File.WriteAllText(Path.Combine(app, "Cubane"), "ancien");
        File.WriteAllText(Path.Combine(app, "lib", "moteur.so"), "ancien");
        File.WriteAllText(Path.Combine(app, "notes.txt"), "à moi");
        return app;
    }

    private string Archive(params string[] files)
    {
        var source = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        foreach (var file in files)
        {
            var path = Path.Combine(source, "cubane-1.000.02-linux-x64", file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "nouveau");
        }
        var archive = source + ".tar.gz";
        using var stream = new GZipStream(File.Create(archive), CompressionLevel.Fastest);
        TarFile.CreateFromDirectory(source, stream, includeBaseDirectory: false);
        return archive;
    }

    private static string Json(string tag, Dictionary<string, byte[]> files, bool altered = false) => JsonSerializer.Serialize(new
    {
        tag, notes = "- Nouveauté",
        files = files.Select(f => new { name = f.Key, size = f.Value.Length, sha256 = altered ? new string('0', 64) : Convert.ToHexStringLower(SHA256.HashData(f.Value)) })
    });

    internal static ReleaseFeed Feed(string tag, Dictionary<string, byte[]> files, bool altered = false) => new(Client(request =>
    {
        var path = request.RequestUri!.AbsoluteUri;
        const string site = $"https://github.com/{ReleaseFeed.Repository}/releases/";
        if (path == site + "latest/download/version.json") return new(HttpStatusCode.OK) { Content = new StringContent(Json(tag, files, altered)) };
        Assert.StartsWith($"{site}download/{tag}/", path);
        return new(HttpStatusCode.OK) { Content = new ByteArrayContent(files[request.RequestUri.Segments[^1]]) };
    }));

    private static HttpClient Client(Func<HttpRequestMessage, HttpResponseMessage> answer) => new(new Handler(answer));

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }
}
