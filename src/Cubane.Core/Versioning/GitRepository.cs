using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Cubane.Core.Agents;
using Cubane.Core.Files;

namespace Cubane.Core.Versioning;

public sealed record GitFile(string Path, string Status, string? OriginalPath = null)
{
    public bool Staged => Status[0] is not (' ' or '?' or '!');
    public bool Conflict => Status.Contains('U') || Status is "AA" or "DD";
    public override string ToString() => $"{(Conflict ? "Conflit" : Staged ? "Index" : "Travail")} [{Status}] {Path}" + (OriginalPath is null ? "" : $" ← {OriginalPath}");
}
public sealed record GitState(string Root, string Branch, IReadOnlyList<GitFile> Files, IReadOnlyList<string> Branches, string IndexDigest);

public sealed class GitRepository
{
    private const int MaxOutput = 1_500_000;
    private static async Task<string> RunAsync(string root, IEnumerable<string> args, string? input = null, CancellationToken ct = default)
    {
        // Une simple consultation du dépôt ne doit pas exécuter son programme fsmonitor.
        var psi = CliProcess.CreateStartInfo("git", ["--no-optional-locks", "-c", "core.quotepath=false", "-c", "core.fsmonitor=false", .. args], root);
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var process = new Process { StartInfo = psi };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { throw new IOException("Git est introuvable. Installez Git et rendez-le accessible dans le PATH.", ex); }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(60));
        async Task<string> ReadAsync(StreamReader reader)
        {
            var result = new StringBuilder(); var buffer = new char[4096]; int read;
            while ((read = await reader.ReadAsync(buffer, timeout.Token)) > 0)
            {
                if (result.Length + read > MaxOutput) { try { process.Kill(true); } catch (InvalidOperationException) { } throw new IOException("Sortie Git trop volumineuse (1,5 million de caractères)."); }
                result.Append(buffer, 0, read);
            }
            return result.ToString();
        }
        var output = ReadAsync(process.StandardOutput); var error = ReadAsync(process.StandardError);
        try
        {
            if (input is not null) await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
            process.StandardInput.Close(); await process.WaitForExitAsync(timeout.Token);
            var text = await output; var err = await error;
            if (process.ExitCode != 0) throw new IOException(string.IsNullOrWhiteSpace(err) ? "La commande Git a échoué." : err.Trim());
            return text;
        }
        catch
        {
            try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { }
            try { await Task.WhenAll(output, error); } catch { }
            throw;
        }
    }

    public async Task<GitState> StatusAsync(string folder, CancellationToken ct = default)
    {
        string root;
        try { root = (await RunAsync(folder, ["rev-parse", "--show-toplevel"], ct: ct)).TrimEnd('\r', '\n'); }
        catch (IOException ex) when (!ex.Message.Contains("introuvable", StringComparison.Ordinal)) { throw new IOException("Ce dossier n’est pas un dépôt Git utilisable. " + ex.Message, ex); }
        var status = await RunAsync(root, ["status", "--porcelain=v1", "-z", "--untracked-files=all"], ct: ct);
        var branch = (await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], ct: ct).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result.Trim() : "HEAD détachée", ct)).Trim();
        var branches = (await RunAsync(root, ["branch", "--format=%(refname:short)"], ct: ct)).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        return new(root, branch, ParseStatus(status), branches, await IndexDigestAsync(root, ct));
    }
    public static IReadOnlyList<GitFile> ParseStatus(string text)
    {
        var fields = text.Split('\0'); var files = new List<GitFile>();
        for (var i = 0; i < fields.Length && files.Count < 20_000; i++)
        {
            var field = fields[i]; if (field.Length < 4) continue;
            var status = field[..2]; var path = field[3..]; string? original = null;
            if ((status.Contains('R') || status.Contains('C')) && i + 1 < fields.Length) original = fields[++i];
            files.Add(new(path, status, original));
            if (files.Count == 20_000) throw new IOException("Le dépôt présente au moins 20 000 changements. Affichage Git limité : réduisez ce périmètre avant de continuer.");
        }
        return files;
    }
    private static void CheckPath(string root, string path)
    {
        if (Path.IsPathRooted(path) || !FileSystemOperations.IsSameOrChild(Path.GetFullPath(path, root), root)) throw new IOException("Chemin hors du dépôt.");
    }
    public async Task<string> DiffAsync(GitState state, GitFile file, bool staged, CancellationToken ct = default)
    {
        CheckPath(state.Root, file.Path);
        if (file.Status == "??")
        {
            var loaded = await TextFileService.LoadAsync(Path.GetFullPath(file.Path, state.Root), 512 * 1024, ct);
            return loaded is FileLoadResult.Text text ? "Fichier non suivi :\n" + text.Content : "Fichier non textuel ou supérieur à 512 Kio.";
        }
        return await RunAsync(state.Root, ["diff", "--no-ext-diff", "--no-textconv", .. (staged ? new[] { "--cached" } : Array.Empty<string>()), "--unified=3", "--", file.Path], ct: ct);
    }
    public async Task StageAsync(GitState state, GitFile file, bool stage, CancellationToken ct = default)
    {
        CheckPath(state.Root, file.Path);
        if (stage) { await RunAsync(state.Root, ["add", "--", file.Path], ct: ct); return; }
        try { await RunAsync(state.Root, ["restore", "--staged", "--", file.Path], ct: ct); }
        catch (IOException)
        {
            try { await RunAsync(state.Root, ["rev-parse", "--verify", "HEAD"], ct: ct); }
            catch (IOException) { await RunAsync(state.Root, ["rm", "--cached", "--", file.Path], ct: ct); return; }
            throw;
        }
    }
    private static async Task<string> IndexDigestAsync(string root, CancellationToken ct) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        await RunAsync(root, ["diff", "--cached", "--raw", "--no-abbrev", "-z"], ct: ct))));
    public async Task CommitAsync(GitState state, string message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message)) throw new IOException("Saisissez un message de commit.");
        if (!state.Files.Any(f => f.Staged) || state.Files.Any(f => f.Conflict)) throw new IOException("Préparez des fichiers dans l’index et résolvez les conflits avant de créer le commit.");
        if (await IndexDigestAsync(state.Root, ct) != state.IndexDigest) throw new IOException("L’index a changé depuis sa consultation. Actualisez avant de créer le commit.");
        await RunAsync(state.Root, ["commit", "-F", "-"], message, ct);
    }
    public async Task SwitchAsync(GitState state, string branch, bool create, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(branch) || branch.StartsWith('-')) throw new IOException("Nom de branche invalide.");
        await RunAsync(state.Root, ["check-ref-format", "--branch", branch], ct: ct);
        await RunAsync(state.Root, create ? ["switch", "-c", branch] : ["switch", "--", branch], ct: ct);
    }
}
