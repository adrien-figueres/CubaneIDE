using System.Security.Cryptography;
using System.Buffers;
using Cubane.Core.Agents;
using Cubane.Core.Files;

namespace Cubane.Core.Workspace;

/// <summary>Signaux disque regroupés puis vérifiés, sans attribution à un processus. Le bilan final fait foi.</summary>
public sealed class LiveFileMonitor : IDisposable
{
    public const int MaxEvents = 256;
    private readonly object _lock = new();
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Dictionary<string, ProjectSnapshot?> _roots;
    private readonly HashSet<string> _pending = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly Dictionary<string, (long Length, DateTime Write, string? Hash)?> _last = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private string? _warning;
    private bool _warned, _stopped;
    private int _emitted;
    public bool HasObservations => _emitted > 0;

    public LiveFileMonitor(IReadOnlyList<string> folders, IReadOnlyList<ProjectSnapshot?> before)
    {
        _roots = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        for (var i = 0; i < folders.Count; i++)
        {
            var root = Path.GetFullPath(folders[i]);
            _roots[root] = before[i];
            try
            {
                var watcher = new FileSystemWatcher(root) { IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.DirectoryName };
                watcher.Created += (_, e) => Queue(e.FullPath);
                watcher.Changed += (_, e) => Queue(e.FullPath);
                watcher.Deleted += (_, e) => Queue(e.FullPath);
                watcher.Renamed += (_, e) => { Queue(e.OldFullPath); Queue(e.FullPath); };
                watcher.Error += (_, _) => Warn("Surveillance disque partielle : des événements ont pu être perdus. Consultez le bilan final du tour.");
                _watchers.Add(watcher); watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { Warn("Surveillance disque indisponible pour un dossier. Le bilan final reste disponible."); }
        }
    }

    private void Warn(string warning) { lock (_lock) _warning = warning; }
    private void Queue(string path)
    {
        lock (_lock)
        {
            if (_stopped) return;
            if (_pending.Count >= 1024) { _warning = "Surveillance disque partielle : trop de fichiers changent simultanément. Consultez le bilan final."; return; }
            _pending.Add(path);
        }
    }

    public Task<IReadOnlyList<WorkspaceObservedEvent>> DrainAsync(WorkspaceActivity? activity, string? sessionId = null) => Task.Run<IReadOnlyList<WorkspaceObservedEvent>>(() =>
    {
        string[] paths; string? warning;
        lock (_lock) { paths = _pending.ToArray(); _pending.Clear(); warning = _warning; _warning = null; }
        var result = new List<WorkspaceObservedEvent>();
        foreach (var path in paths)
        {
            if (_last.Count >= 2000 && !_last.ContainsKey(path)) { warning = "Surveillance disque partielle : limite de chemins suivis atteinte. Consultez le bilan final."; break; }
            if (_emitted >= MaxEvents) { warning = "Limite de 256 constats en direct atteinte ; consultez le bilan final pour les autres changements."; break; }
            var pair = _roots.Where(p => IsInside(path, p.Key)).OrderByDescending(p => p.Key.Length).FirstOrDefault();
            if (pair.Key is null) continue;
            var relative = Path.GetRelativePath(pair.Key, path);
            if (relative.Split(Path.DirectorySeparatorChar).SkipLast(1).Any(FileSearch.DefaultExcludedDirectories.Contains)) continue;
            try
            {
                if (Directory.Exists(path) || HasLink(path, pair.Key)) continue;
                var old = _last.TryGetValue(path, out var last) ? last : pair.Value?.Fingerprint(relative);
                var current = Read(path);
                _last[path] = current;
                if (Equal(old, current)) continue;
                var known = pair.Value is { Truncated: false } || old is not null;
                FileChangeKind? kind = !known ? null : current is null ? FileChangeKind.Deleted : old is null ? FileChangeKind.Created : FileChangeKind.Modified;
                result.Add(new(path, kind, activity?.Overlapping(path, sessionId).Select(t => t.SessionTitle).ToList() ?? []));
                _emitted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { warning = "Surveillance disque partielle : certains fichiers sont illisibles. Consultez le bilan final."; }
        }
        if (warning is not null && !_warned) { result.Add(new(null, null, [], warning)); _warned = true; }
        return result;
    });

    private static bool Equal((long Length, DateTime Write, string? Hash)? a, (long Length, DateTime Write, string? Hash)? b) =>
        a is null ? b is null : b is not null && (a.Value.Hash is not null && b.Value.Hash is not null ? a.Value.Hash == b.Value.Hash : a == b);
    private static (long, DateTime, string?)? Read(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) return null;
        string? hash = null;
        if (file.Length <= ProjectSnapshot.MaxContentBytes)
        {
            using var stream = file.OpenRead();
            var bytes = ArrayPool<byte>.Shared.Rent(ProjectSnapshot.MaxContentBytes + 1);
            try
            {
                var length = stream.ReadAtLeast(bytes.AsSpan(0, ProjectSnapshot.MaxContentBytes + 1), ProjectSnapshot.MaxContentBytes + 1, false);
                if (length <= ProjectSnapshot.MaxContentBytes) hash = Convert.ToHexString(SHA256.HashData(bytes.AsSpan(0, length)));
            }
            finally { ArrayPool<byte>.Shared.Return(bytes, clearArray: true); }
        }
        return (file.Length, file.LastWriteTimeUtc, hash);
    }
    private static bool IsInside(string path, string root) => path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    private static bool HasLink(string path, string root)
    {
        for (var p = path; p is not null && IsInside(p, root); p = Path.GetDirectoryName(p))
            if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) return true;
        return false;
    }
    public void Stop()
    {
        foreach (var watcher in _watchers) watcher.EnableRaisingEvents = false;
        lock (_lock) _stopped = true;
    }
    public void Dispose() { Stop(); foreach (var watcher in _watchers) watcher.Dispose(); }
}
