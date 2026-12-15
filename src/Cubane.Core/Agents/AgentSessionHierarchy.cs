namespace Cubane.Core.Agents;

/// <summary>Une conversation dans l'ordre d'affichage de son arbre.</summary>
public sealed record SessionHierarchyEntry(AgentSessionRecord Session, string? ParentId, int Depth);

/// <summary>Parenté d'organisation uniquement : aucun échange ni identifiant CLI n'est hérité.</summary>
public static class AgentSessionHierarchy
{
    /// <summary>Ordre stable de navigation : création croissante parmi les frères, indépendamment de l'activité.</summary>
    public static IReadOnlyList<SessionHierarchyEntry> ForNavigation(IEnumerable<AgentSessionRecord> sessions) =>
        Flatten(sessions.OrderBy(s => s.Created).ThenBy(s => s.Id, StringComparer.Ordinal));

    public static AgentSessionRecord CreateChild(AgentSessionRecord parent)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentException.ThrowIfNullOrWhiteSpace(parent.Id);
        return new AgentSessionRecord
        {
            ParentSessionId = parent.Id,
            WorkingDirectory = parent.WorkingDirectory,
            // Mêmes dossiers que le parent (copie : les modifier ensuite ne touche pas le parent).
            IsStandalone = parent.IsStandalone,
            AdditionalDirectories = parent.AdditionalDirectories is { Count: > 0 } extra ? [.. extra] : null,
            ProviderId = parent.ProviderId,
            Title = "Nouvelle conversation enfant",
        };
    }

    /// <summary>
    /// Descendants d'une conversation, dans l'ordre d'affichage, selon les mêmes règles que <see cref="Flatten"/>
    /// (parenté d'un autre projet ignorée, cycles coupés). Vide si la conversation est absente.
    /// </summary>
    public static IReadOnlyList<AgentSessionRecord> Descendants(IEnumerable<AgentSessionRecord> sessions, string id)
    {
        var rows = Flatten(sessions);
        var start = -1;
        for (var i = 0; i < rows.Count && start < 0; i++)
            if (rows[i].Session.Id == id)
                start = i;
        if (start < 0)
            return [];
        // Ordre en profondeur : les descendants suivent immédiatement, avec une profondeur supérieure.
        var result = new List<AgentSessionRecord>();
        for (var i = start + 1; i < rows.Count && rows[i].Depth > rows[start].Depth; i++)
            result.Add(rows[i].Session);
        return result;
    }

    /// <summary>
    /// Conserve l'ordre des frères fourni par l'appelant (activité récente en premier).
    /// Un parent absent ou d'un autre projet rend la conversation principale ; les cycles sont coupés,
    /// sans modifier les enregistrements ni perdre de conversation. Parcours itératif pour les arbres profonds.
    /// </summary>
    public static IReadOnlyList<SessionHierarchyEntry> Flatten(IEnumerable<AgentSessionRecord> sessions)
    {
        var records = sessions.DistinctBy(s => s.Id).ToList();
        var byId = records.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var parents = new Dictionary<string, string?>(StringComparer.Ordinal);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var record in records)
            parents[record.Id] = record.ParentSessionId is { } id && id != record.Id && byId.TryGetValue(id, out var parent)
                && string.Equals(Path.TrimEndingDirectorySeparator(parent.WorkingDirectory),
                    Path.TrimEndingDirectorySeparator(record.WorkingDirectory), comparison) ? id : null;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            var path = new HashSet<string>(StringComparer.Ordinal);
            string? current = record.Id;
            while (current is not null && !visited.Contains(current))
            {
                path.Add(current);
                var parent = parents[current];
                if (parent is not null && path.Contains(parent))
                {
                    parents[current] = null;
                    break;
                }
                current = parent;
            }
            visited.UnionWith(path);
        }

        var children = records.Where(r => parents[r.Id] is not null).GroupBy(r => parents[r.Id]!)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var pending = new Stack<(AgentSessionRecord Record, int Depth)>(records.Where(r => parents[r.Id] is null)
            .Reverse().Select(r => (r, 0)));
        var result = new List<SessionHierarchyEntry>(records.Count);
        while (pending.TryPop(out var next))
        {
            result.Add(new(next.Record, parents[next.Record.Id], next.Depth));
            if (children.TryGetValue(next.Record.Id, out var nested))
                for (var i = nested.Count - 1; i >= 0; i--)
                    pending.Push((nested[i], next.Depth + 1));
        }
        return result;
    }
}
