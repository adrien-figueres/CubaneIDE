namespace Cubane.Core.Workspace;

/// <summary>Tour d'agent en cours dans un ou plusieurs dossiers (dossier principal en premier).</summary>
public sealed record ActiveTurn(string SessionId, string SessionTitle, IReadOnlyList<string> Folders)
{
    public string Folder => Folders[0];

    /// <summary>Premier dossier de ce tour qui touche l'un des dossiers indiqués (null si aucun).</summary>
    public string? SharedFolder(IReadOnlyList<string> folders) =>
        Folders.FirstOrDefault(f => folders.Any(o => WorkspaceActivity.SameTree(f, o)));
}

/// <summary>
/// Registre des tours d'agents en cours, partagé par toutes les sessions, pour signaler les travaux concurrents
/// dans un même dossier (ou un dossier parent/enfant). Ne bloque rien : il informe. Sûr entre threads.
/// </summary>
public sealed class WorkspaceActivity
{
    private readonly object _lock = new();
    private readonly List<Entry> _active = [];

    internal sealed class Entry(ActiveTurn turn)
    {
        public ActiveTurn Turn { get; } = turn;
        /// <summary>Titres des autres sessions qui ont travaillé dans le même arbre pendant ce tour.</summary>
        public HashSet<string> Overlaps { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, bool> Targets { get; } = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        public Dictionary<string, HashSet<string>> FileConflicts { get; } = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    /// <summary>Tours en cours qui touchent le même arbre que <paramref name="folder"/>, hors session indiquée.</summary>
    public IReadOnlyList<ActiveTurn> Overlapping(string folder, string? exceptSessionId = null) => Overlapping([folder], exceptSessionId);

    /// <summary>Tours en cours qui touchent le même arbre que l'un des dossiers, hors session indiquée.</summary>
    public IReadOnlyList<ActiveTurn> Overlapping(IReadOnlyList<string> folders, string? exceptSessionId = null)
    {
        lock (_lock)
            return _active.Where(e => e.Turn.SessionId != exceptSessionId && e.Turn.SharedFolder(folders) is not null).Select(e => e.Turn).ToList();
    }

    public int ActiveCount
    {
        get { lock (_lock) return _active.Count; }
    }

    public void TargetFile(string sessionId, string path, bool writes)
    {
        path = Path.GetFullPath(path);
        lock (_lock)
        {
            var entry = _active.FirstOrDefault(e => e.Turn.SessionId == sessionId);
            if (entry is null || entry.Targets.Count >= 1000) return;
            entry.Targets[path] = writes || entry.Targets.GetValueOrDefault(path);
            foreach (var other in _active.Where(e => e.Turn.SessionId != sessionId && e.Targets.TryGetValue(path, out var otherWrites) && (otherWrites || entry.Targets[path])))
            {
                AddConflict(entry, path, other.Turn.SessionTitle);
                AddConflict(other, path, entry.Turn.SessionTitle);
            }
        }
    }

    public IReadOnlyList<Cubane.Core.Agents.ConcurrentFileEvent> FileConflicts(string sessionId)
    {
        lock (_lock)
            return _active.FirstOrDefault(e => e.Turn.SessionId == sessionId)?.FileConflicts.Select(p =>
                new Cubane.Core.Agents.ConcurrentFileEvent(p.Key, p.Value.Order(StringComparer.CurrentCulture).ToList())).ToList() ?? [];
    }

    private static void AddConflict(Entry entry, string path, string title)
    {
        if (!entry.FileConflicts.TryGetValue(path, out var sessions)) entry.FileConflicts[path] = sessions = [];
        sessions.Add(title);
    }

    /// <summary>Déclare le début d'un tour ; disposer le jeton le termine.</summary>
    public TurnToken Begin(string sessionId, string sessionTitle, string folder) => Begin(sessionId, sessionTitle, [folder]);

    /// <summary>Déclare le début d'un tour qui travaille dans plusieurs dossiers (dossier principal en premier).</summary>
    public TurnToken Begin(string sessionId, string sessionTitle, IReadOnlyList<string> folders)
    {
        if (folders.Count == 0)
            throw new ArgumentException("Au moins un dossier est requis.", nameof(folders));
        var entry = new Entry(new ActiveTurn(sessionId, sessionTitle, folders.ToList()));
        lock (_lock)
        {
            foreach (var other in _active.Where(e => e.Turn.SessionId != sessionId && e.Turn.SharedFolder(folders) is not null))
            {
                other.Overlaps.Add(sessionTitle);
                entry.Overlaps.Add(other.Turn.SessionTitle);
            }
            _active.Add(entry);
        }
        return new TurnToken(this, entry);
    }

    private IReadOnlyList<string> End(Entry entry)
    {
        lock (_lock)
        {
            _active.Remove(entry);
            return entry.Overlaps.Order(StringComparer.CurrentCulture).ToList();
        }
    }

    /// <summary>Vrai si les deux dossiers sont identiques ou si l'un contient l'autre.</summary>
    public static bool SameTree(string a, string b)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(a));
        b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(b));
        if (string.Equals(a, b, comparison))
            return true;
        return b.StartsWith(a + Path.DirectorySeparatorChar, comparison) || a.StartsWith(b + Path.DirectorySeparatorChar, comparison);
    }

    public sealed class TurnToken : IDisposable
    {
        private readonly WorkspaceActivity _owner;
        private readonly Entry _entry;
        private IReadOnlyList<string>? _overlaps;

        internal TurnToken(WorkspaceActivity owner, Entry entry)
        {
            _owner = owner;
            _entry = entry;
        }

        /// <summary>Termine le tour et renvoie les sessions qui ont travaillé dans le même arbre pendant sa durée.</summary>
        public IReadOnlyList<string> Complete() => _overlaps ??= _owner.End(_entry);

        public void Dispose() => Complete();
    }
}
