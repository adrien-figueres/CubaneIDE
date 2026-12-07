using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Files;

namespace Cubane.Core.Workspace;

public sealed record RestoreBlock(int Index, int AfterOffset, string Before, string After, int AfterLine)
{
    public override string ToString() => $"Bloc {Index + 1} · ligne {AfterLine} après le tour";
}

public sealed record RestorePoint(string Id, string SessionId, string Root, string Path,
    byte[]? Before, byte[]? After, DateTimeOffset Created, string? OriginId = null, bool Completed = true,
    DateTimeOffset? KeptAt = null);

/// <summary>Plan préparé avant confirmation ; son état attendu est revérifié lors de l'application.</summary>
public sealed class RestorePlan
{
    internal RestorePlan(RestorePoint point, byte[]? current, byte[]? target, string description)
    { Point = point; Current = current; Target = target; Description = description; }
    internal RestorePoint Point { get; }
    internal byte[]? Current { get; }
    internal byte[]? Target { get; }
    public string Path => Point.Path;
    public string Description { get; }
    public string CurrentText => View(Current);
    public string TargetText => View(Target);
    public bool DeletesFile => Target is null;
    public bool CreatesFile => Current is null;
    private static string View(byte[]? bytes) => bytes is null ? "[Fichier absent]" :
        SecretRedactor.RedactCode(TextFileService.Decode(bytes)?.Text ?? "[Contenu non textuel]");
}

/// <summary>Copies exactes séparées de l'historique masqué ; aucune écriture du projet avant ApplyAsync.</summary>
public sealed class ChangeRestoreStore(string? directory)
{
    public const long MaxStorageBytes = 256L * 1024 * 1024;
    private readonly Dictionary<string, RestorePoint> _memory = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    public bool IsPersistent => directory is not null;

    public async Task MarkKeptAsync(string id) => await SaveAsync(Load(id) with { KeptAt = DateTimeOffset.Now });

    public async Task<string> CaptureAsync(string sessionId, string root, string path, byte[]? before, byte[]? after)
    {
        ValidatePath(root, path);
        ValidateBytes(before); ValidateBytes(after);
        var id = Prefix(sessionId) + "_" + Guid.NewGuid().ToString("N");
        await SaveAsync(new(id, sessionId, System.IO.Path.GetFullPath(root), System.IO.Path.GetFullPath(path),
            before?.ToArray(), after?.ToArray(), DateTimeOffset.Now));
        return id;
    }

    public RestorePoint Load(string id)
    {
        ValidateId(id);
        RestorePoint? point;
        if (directory is null) point = _memory.GetValueOrDefault(id);
        else
        {
            // Autoriser le remplacement atomique pendant la consultation, notamment sous Windows.
            using var stream = new FileStream(PointPath(id), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 2 * 1024 * 1024) throw new IOException("Point de restauration invalide ou trop volumineux.");
            point = JsonSerializer.Deserialize<RestorePoint>(stream);
        }
        if (point is null || point.Id != id || !id.StartsWith(Prefix(point.SessionId) + "_", StringComparison.Ordinal))
            throw new IOException("Point de restauration introuvable ou invalide.");
        ValidateBytes(point.Before); ValidateBytes(point.After);
        ValidatePath(point.Root, point.Path);
        return point with { Before = point.Before?.ToArray(), After = point.After?.ToArray() };
    }

    public IReadOnlyList<RestorePoint> Recoveries(string originId)
    {
        ValidateId(originId);
        var ids = directory is null ? _memory.Keys.ToArray() : !Directory.Exists(directory) ? [] :
            Directory.EnumerateFiles(directory, originId[..64] + "_*.json").Select(System.IO.Path.GetFileNameWithoutExtension).OfType<string>().ToArray();
        var points = new List<RestorePoint>();
        foreach (var id in ids)
        {
            // Une copie préparée reste consultable après un arrêt brutal, même si sa validation n'a pas été écrite.
            try { var point = Load(id); if (point.OriginId == originId) points.Add(point); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        }
        return points.OrderByDescending(p => p.Created).ToList();
    }

    public static IReadOnlyList<RestoreBlock> Blocks(RestorePoint point)
    {
        if (point.Before is null || point.After is null) return [];
        var before = TextFileService.Decode(point.Before)!.Value;
        var after = TextFileService.Decode(point.After)!.Value;
        if (before.Encoding != after.Encoding) return [];
        return Blocks(before.Text, after.Text);
    }

    private static IReadOnlyList<RestoreBlock> Blocks(string before, string after)
    {
        var result = new List<RestoreBlock>();
        var old = new StringBuilder(); var added = new StringBuilder();
        int offset = 0, start = 0, line = 1, startLine = 1;
        foreach (var row in LineComparison.Compare(before, after))
        {
            if (row.Kind == ComparisonLineKind.Unchanged) Flush();
            else
            {
                if (old.Length == 0 && added.Length == 0) { start = offset; startLine = line; }
                if (row.Kind == ComparisonLineKind.Removed) old.Append(row.Text);
                else added.Append(row.Text);
            }
            if (row.Kind != ComparisonLineKind.Removed) { offset += row.Text.Length; line++; }
        }
        Flush();
        return result;
        void Flush()
        {
            if (old.Length == 0 && added.Length == 0) return;
            result.Add(new(result.Count, start, old.ToString(), added.ToString(), startLine));
            old.Clear(); added.Clear();
        }
    }

    public async Task<RestorePlan> PrepareAsync(string id, int? blockIndex = null)
    {
        var point = Load(id);
        var current = await ReadCurrentAsync(point);
        if (blockIndex is null)
        {
            if (Same(current, point.Before)) throw new IOException("Le fichier est déjà dans l’état avant cette intervention.");
            if (!Same(current, point.After)) throw new IOException("Conflit : le fichier a changé depuis cette intervention. Le retour arrière complet est refusé pour préserver ces changements. Essayez un bloc distinct.");
            return new(point, current, point.Before, point.Before is null ? "Supprimer le fichier créé pendant le tour" :
                current is null ? "Recréer le fichier supprimé pendant le tour" : "Restaurer le fichier avant cette intervention");
        }
        if (current is null || point.After is null || point.Before is null)
            throw new IOException("La restauration par bloc nécessite un fichier existant et deux états texte.");
        var blocks = Blocks(point);
        if (blockIndex < 0 || blockIndex >= blocks.Count) throw new IOException("Bloc de restauration indisponible.");
        var block = blocks[blockIndex.Value];
        var original = TextFileService.Decode(point.After)!.Value;
        var actual = TextFileService.Decode(current)!.Value;
        if (original.Encoding != actual.Encoding) throw new IOException("L’encodage a changé depuis le tour : restauration par bloc refusée.");
        var start = block.AfterOffset;
        var end = start + block.After.Length;
        // Replacer le bloc dans l'état actuel, en conservant uniquement les changements ultérieurs disjoints.
        var laterEdits = Blocks(actual.Text, original.Text); // AfterOffset se rapporte bien à l'état d'origine du tour.
        var shift = 0;
        foreach (var edit in laterEdits)
        {
            var s = edit.AfterOffset; var e = s + edit.After.Length;
            var overlaps = start == end || s == e ? s <= end && e >= start : s < end && e > start;
            if (overlaps) throw new IOException("Conflit : ce bloc ou sa position a été modifié depuis le tour (ou déjà restauré). Aucun fichier n’a été écrit.");
            if (e <= start) shift += edit.Before.Length - edit.After.Length;
        }
        start += shift;
        if (start < 0 || start + block.After.Length > actual.Text.Length ||
            !actual.Text.AsSpan(start, block.After.Length).SequenceEqual(block.After))
            throw new IOException("Le bloc ne correspond plus au contenu actuel. Restauration refusée.");
        var target = actual.Text[..start] + block.Before + actual.Text[(start + block.After.Length)..];
        var encoding = new TextFileFormat(actual.Encoding, LineEnding.Lf).CreateEncoding();
        byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes(target)];
        ValidateBytes(bytes);
        return new(point, current, bytes, $"Restaurer le bloc {block.Index + 1} en conservant les changements ultérieurs distincts");
    }

    public async Task<string> ApplyAsync(RestorePlan plan, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var point = plan.Point;
            ValidatePath(point.Root, point.Path);
            if (!Same(await ReadCurrentAsync(point), plan.Current))
                throw new IOException("Le fichier a changé pendant la confirmation. Préparez une nouvelle restauration.");
            // Copie de secours persistée avant toute mutation ; son point permet d'annuler la restauration.
            var recovery = new RestorePoint(Prefix(point.SessionId) + "_" + Guid.NewGuid().ToString("N"), point.SessionId,
                point.Root, point.Path, plan.Current, plan.Target, DateTimeOffset.Now, point.OriginId ?? point.Id, false);
            await SaveAsync(recovery, ct);
            if (!Same(await ReadCurrentAsync(point), plan.Current))
                throw new IOException("Le fichier a changé pendant la sauvegarde de secours. Aucun retour arrière effectué.");
            ct.ThrowIfCancellationRequested();
            UnixFileMode? mode = !OperatingSystem.IsWindows() && File.Exists(point.Path) ? File.GetUnixFileMode(point.Path) : null;
            try
            {
                if (plan.Target is null) File.Delete(point.Path);
                else
                {
                    await AtomicFile.WriteAllBytesAsync(point.Path, plan.Target, ct);
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(point.Path, mode ?? (UnixFileMode.UserRead | UnixFileMode.UserWrite));
                }
                await SaveAsync(recovery with { Completed = true }, CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { throw new IOException("L’opération peut avoir été appliquée partiellement. La copie de secours est conservée dans « Annuler une restauration… ». " + ex.Message, ex); }
            return recovery.Id;
        }
        finally { _gate.Release(); }
    }

    private async Task<byte[]?> ReadCurrentAsync(RestorePoint point)
    {
        ValidatePath(point.Root, point.Path);
        if (Directory.Exists(point.Path)) throw new IOException("Un dossier occupe le chemin du fichier.");
        if (!File.Exists(point.Path)) return null;
        await using var stream = File.OpenRead(point.Path);
        var buffer = new byte[ProjectSnapshot.MaxContentBytes + 1];
        var count = await stream.ReadAtLeastAsync(buffer, buffer.Length, false);
        if (count > ProjectSnapshot.MaxContentBytes) throw new IOException("Le fichier actuel dépasse la limite de restauration (512 Kio).");
        var bytes = buffer[..count]; ValidateBytes(bytes); return bytes;
    }

    private async Task SaveAsync(RestorePoint point, CancellationToken ct = default)
    {
        if (directory is null)
        {
            if (!_memory.ContainsKey(point.Id) && _memory.Values.Sum(p => (long)(p.Before?.Length ?? 0) + (p.After?.Length ?? 0)) +
                (point.Before?.Length ?? 0) + (point.After?.Length ?? 0) > MaxStorageBytes)
                throw new IOException("Limite de stockage des points de restauration atteinte (256 Mio).");
            _memory[point.Id] = point; return;
        }
        Directory.CreateDirectory(directory);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var json = JsonSerializer.SerializeToUtf8Bytes(point);
        if (!File.Exists(PointPath(point.Id)) && Directory.EnumerateFiles(directory, "*.json").Sum(p => new FileInfo(p).Length) + json.Length > MaxStorageBytes)
            throw new IOException("Limite de stockage des points de restauration atteinte (256 Mio). Supprimez les anciennes conversations pour libérer leur historique.");
        await AtomicFile.WriteAllBytesAsync(PointPath(point.Id), json, ct);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(PointPath(point.Id), UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    public void DeleteSession(string sessionId)
    {
        if (directory is null)
        { foreach (var id in _memory.Where(p => p.Value.SessionId == sessionId).Select(p => p.Key).ToList()) _memory.Remove(id); return; }
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, Prefix(sessionId) + "_*.json")) File.Delete(file);
    }

    private string PointPath(string id) { ValidateId(id); return System.IO.Path.Combine(directory!, id + ".json"); }
    private static string Prefix(string sessionId) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sessionId)));
    private static void ValidateId(string id)
    {
        if (id.Length != 97 || id[64] != '_' || id.Where((_, i) => i != 64).Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("Identifiant du point de restauration invalide.");
    }
    private static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
    private static void ValidateBytes(byte[]? bytes)
    {
        if (bytes is null) return;
        if (bytes.Length > ProjectSnapshot.MaxContentBytes) throw new IOException("Point de restauration trop volumineux.");
        var decoded = TextFileService.Decode(bytes);
        if (decoded is null || SecretRedactor.RedactCode(decoded.Value.Text) != decoded.Value.Text)
            throw new IOException("Restauration indisponible : contenu non textuel ou secrets reconnus. Le contenu masqué ne peut pas être réécrit.");
    }
    private static void ValidatePath(string root, string path)
    {
        root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root));
        path = System.IO.Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = System.IO.Path.EndsInDirectorySeparator(root) ? root : root + System.IO.Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, comparison))
            throw new IOException("Le fichier n’appartient pas au dossier capturé.");
        // Refuser aussi les liens de parents : une substitution de dossier ne doit pas rediriger l'écriture.
        for (string? cursor = path; cursor is not null; cursor = System.IO.Path.GetDirectoryName(cursor))
        {
            if ((File.Exists(cursor) || Directory.Exists(cursor)) && (File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Un lien symbolique ou une jonction empêche la restauration de ce chemin.");
        }
    }
}
