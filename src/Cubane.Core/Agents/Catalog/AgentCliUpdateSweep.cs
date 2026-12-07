namespace Cubane.Core.Agents.Catalog;

/// <summary>
/// Passage de la recherche périodique : détection locale de chaque fiche du catalogue, puis recherche de mise à jour pour
/// l'installation utilisée de chaque outil installé. Rien n'est installé ; les résultats sont enregistrés dans le magasin.
/// </summary>
public static class AgentCliUpdateSweep
{
    public static async Task<IReadOnlyList<CliUpdateCheck>> RunAsync(
        AgentCliCatalog catalog,
        AgentCliDetector detector,
        AgentCliUpdateChecker checker,
        CliUpdateCheckStore store,
        Func<string, string?> forcedPath,
        CancellationToken ct = default)
    {
        var results = new List<CliUpdateCheck>();
        foreach (var entry in catalog.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var detection = await detector.DetectAsync(entry, forcedPath(entry.Id), ct).ConfigureAwait(false);
            if (detection.Selected is not { Missing: false, Error: null } selected)
                continue;
            var check = await checker.CheckAsync(entry, selected, ct).ConfigureAwait(false);
            results.Add(await store.RecordAsync(check, ct).ConfigureAwait(false));
        }
        return results;
    }

    /// <summary>Message de la barre d'état, ou null s'il n'y a rien à signaler.</summary>
    public static string? Summary(IReadOnlyList<CliUpdateCheck> results, AgentCliCatalog catalog)
    {
        var names = results.Where(r => r.State == CliVersionState.UpdateAvailable)
            .Select(r => catalog.Find(r.EntryId)?.Name ?? r.EntryId).ToList();
        return names.Count == 0 ? null
            : $"Mise à jour disponible pour {string.Join(", ", names)} (Paramètres des agents > Catalogue). Rien n'a été installé.";
    }
}
