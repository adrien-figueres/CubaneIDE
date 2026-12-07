using System.Text.Json;
using System.Text.Json.Serialization;
using Cubane.Core.Appearance;
using Cubane.Core.Files;

namespace Cubane.Core.Agents;

/// <summary>Section d'un projet : un groupe nommé de conversations, choisi par l'utilisateur, éventuellement dans une autre section.</summary>
public sealed class ConversationSection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    /// <summary>Section parente (sous-section), ou null pour une section du premier niveau.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentId { get; set; }
    /// <summary>Icône choisie (<see cref="ItemIcons"/>) ; null : icône par défaut.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; set; }
    /// <summary>Section repliée dans la liste des conversations.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Collapsed { get; set; }
}

/// <summary>Sections d'un projet (dans l'ordre d'affichage) et rangement de ses conversations principales.</summary>
public sealed class ProjectSections
{
    public List<ConversationSection> Sections { get; set; } = [];
    /// <summary>Identifiant de conversation → identifiant de section.</summary>
    public Dictionary<string, string> Assignments { get; set; } = [];
}

/// <summary>
/// Conversations d'une section dans l'ordre d'affichage ; <see cref="Section"/> null pour celles sans section.
/// <see cref="Depth"/> : 0 pour une section du premier niveau, 1 pour une sous-section…
/// </summary>
public sealed record SectionGroup(ConversationSection? Section, IReadOnlyList<SessionHierarchyEntry> Entries, int Depth = 0);

/// <summary>Section placée dans l'arbre : niveau et parent effectif (un parent disparu la remet au premier niveau).</summary>
public sealed record SectionNode(ConversationSection Section, int Depth, string? ParentId);

/// <summary>
/// Sections des projets, enregistrées à part de l'historique (<c>agents/sections.json</c>) : ranger une conversation
/// ne réécrit pas son fichier d'historique, même pendant un tour. Seules les conversations principales sont rangées ;
/// leurs enfants les suivent. Une section inconnue ou supprimée laisse la conversation « sans section ».
/// Les sections s'imbriquent (sous-sections) sur <see cref="MaxDepth"/> niveaux au plus ; l'ordre de la liste fait
/// l'ordre d'affichage entre sections sœurs.
/// </summary>
public sealed class ConversationSectionStore
{
    public const int MaxNameLength = 60;
    public const int MaxSectionsPerProject = 50;
    /// <summary>Niveaux de sections : une section, ses sous-sections et leurs sous-sections.</summary>
    public const int MaxDepth = 3;
    public const int CurrentSchemaVersion = 1;

    /// <summary>Clé du groupe « Hors projet » (aucun chemin réel ne peut valoir cette chaîne).</summary>
    public const string StandaloneKey = "*standalone";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private sealed class FileModel
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public Dictionary<string, ProjectSections> Projects { get; set; } = [];
    }

    private FileModel _model = new();

    public ConversationSectionStore(string path)
    {
        Path = path;
        Reload();
    }

    public string Path { get; }

    public static string DefaultPath(string configDirectory) => System.IO.Path.Combine(configDirectory, "agents", "sections.json");

    /// <summary>Clé d'un projet : son dossier, ou <see cref="StandaloneKey"/> pour les conversations hors projet.</summary>
    public static string KeyFor(string? projectPath, bool standalone) =>
        standalone || string.IsNullOrEmpty(projectPath) ? StandaloneKey : System.IO.Path.TrimEndingDirectorySeparator(projectPath);

    /// <summary>Relit le fichier ; un fichier illisible donne une organisation vide sans être supprimé.</summary>
    public void Reload()
    {
        try
        {
            _model = File.Exists(Path) ? JsonSerializer.Deserialize<FileModel>(File.ReadAllText(Path), JsonOptions) ?? new() : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _model = new();
        }
        _model.Projects ??= [];
    }

    public Task SaveAsync(CancellationToken ct = default) =>
        AtomicFile.WriteAllTextAsync(Path, JsonSerializer.Serialize(_model, JsonOptions), ct);

    private string? FindKey(string key) =>
        key == StandaloneKey ? (_model.Projects.ContainsKey(key) ? key : null)
            : _model.Projects.Keys.FirstOrDefault(k => k != StandaloneKey && ConversationFolders.PathEquals(k, key));

    private ProjectSections? Find(string key) => FindKey(key) is { } k ? _model.Projects[k] : null;

    private ProjectSections GetOrCreate(string key)
    {
        if (Find(key) is { } existing)
            return existing;
        var created = new ProjectSections();
        _model.Projects[key] = created;
        return created;
    }

    private ConversationSection? FindSection(string key, string? sectionId) =>
        sectionId is null ? null : Find(key)?.Sections.FirstOrDefault(s => s.Id == sectionId);

    /// <summary>Toutes les sections du projet, dans l'ordre de la liste (sans tenir compte de l'imbrication).</summary>
    public IReadOnlyList<ConversationSection> SectionsOf(string key) => Find(key)?.Sections ?? [];

    /// <summary>
    /// Arbre des sections en ordre d'affichage (chaque section suivie de ses sous-sections). Une section dont le parent
    /// a disparu, ou prise dans une boucle (fichier modifié à la main), est affichée au premier niveau.
    /// </summary>
    public IReadOnlyList<SectionNode> Tree(string key)
    {
        var sections = SectionsOf(key);
        var ids = sections.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var result = new List<SectionNode>(sections.Count);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        void Visit(ConversationSection section, int depth, string? parentId)
        {
            if (!visited.Add(section.Id))
                return;
            result.Add(new SectionNode(section, depth, parentId));
            foreach (var child in sections.Where(s => s.ParentId == section.Id))
                Visit(child, depth + 1, section.Id);
        }
        foreach (var root in sections.Where(s => s.ParentId is null || !ids.Contains(s.ParentId)))
            Visit(root, 0, null);
        // Sections prises dans une boucle de parents : jamais atteintes depuis le premier niveau.
        foreach (var orphan in sections.Where(s => !visited.Contains(s.Id)).ToList())
            Visit(orphan, 0, null);
        return result;
    }

    private SectionNode? NodeOf(string key, string sectionId) => Tree(key).FirstOrDefault(n => n.Section.Id == sectionId);

    /// <summary>Niveau de la section (0 : premier niveau), ou -1 si elle n'existe pas.</summary>
    public int DepthOf(string key, string sectionId) => NodeOf(key, sectionId)?.Depth ?? -1;

    /// <summary>Section parente effective, ou null (premier niveau ou section inconnue).</summary>
    public string? ParentOf(string key, string sectionId) => NodeOf(key, sectionId)?.ParentId;

    /// <summary>La section et toutes ses sous-sections, à tous les niveaux.</summary>
    public IReadOnlyList<string> SubtreeIds(string key, string sectionId)
    {
        var tree = Tree(key);
        var index = tree.ToList().FindIndex(n => n.Section.Id == sectionId);
        if (index < 0)
            return [];
        var depth = tree[index].Depth;
        var ids = new List<string> { sectionId };
        for (var i = index + 1; i < tree.Count && tree[i].Depth > depth; i++)
            ids.Add(tree[i].Section.Id);
        return ids;
    }

    /// <summary>Chemin de la section depuis le premier niveau (« Front › Bugs »).</summary>
    public string PathOf(string key, string sectionId)
    {
        var names = new List<string>();
        var guard = 0;
        for (var node = NodeOf(key, sectionId); node is not null && guard++ < MaxSectionsPerProject * 2;
             node = node.ParentId is null ? null : NodeOf(key, node.ParentId))
            names.Insert(0, node.Section.Name);
        return string.Join(" › ", names);
    }

    /// <summary>Vrai si la section peut recevoir une sous-section (profondeur maximale non atteinte).</summary>
    public bool CanHaveSubsections(string key, string sectionId) =>
        DepthOf(key, sectionId) is var depth && depth >= 0 && depth < MaxDepth - 1;

    /// <summary>Section d'une conversation principale, ou null (sans section, ou section disparue).</summary>
    public ConversationSection? SectionOf(string key, string sessionId)
    {
        var project = Find(key);
        if (project is null || !project.Assignments.TryGetValue(sessionId, out var sectionId))
            return null;
        return project.Sections.FirstOrDefault(s => s.Id == sectionId);
    }

    public static string NormalizeName(string? name) => AgentSessionOperations.NormalizeTitle(name);

    /// <summary>
    /// Message d'erreur, ou null si le nom convient : non vide, pas trop long, unique parmi les sections sœurs (casse ignorée).
    /// Avec <paramref name="exceptId"/> (renommage), les sœurs sont celles de cette section ; sinon celles des enfants
    /// de <paramref name="parentId"/> (null : premier niveau).
    /// </summary>
    public string? ValidateName(string key, string? name, string? exceptId = null, string? parentId = null)
    {
        var normalized = NormalizeName(name);
        if (normalized.Length == 0)
            return "Le nom de la section ne peut pas être vide.";
        if (normalized.Length > MaxNameLength)
            return $"Le nom ne doit pas dépasser {MaxNameLength} caractères.";
        var tree = Tree(key);
        if (exceptId is not null && tree.FirstOrDefault(n => n.Section.Id == exceptId) is { } self)
            parentId = self.ParentId;
        if (tree.Any(n => n.ParentId == parentId && n.Section.Id != exceptId
                && string.Equals(n.Section.Name, normalized, StringComparison.CurrentCultureIgnoreCase)))
            return parentId is null ? "Une section porte déjà ce nom dans ce projet." : "Une sous-section porte déjà ce nom dans cette section.";
        return null;
    }

    /// <summary>Crée une section, ou une sous-section de <paramref name="parentId"/>.</summary>
    public ConversationSection Create(string key, string name, string? parentId = null)
    {
        if (parentId is not null)
        {
            if (FindSection(key, parentId) is null)
                throw new ArgumentException("Section parente inconnue dans ce projet.", nameof(parentId));
            if (!CanHaveSubsections(key, parentId))
                throw new InvalidOperationException($"Les sections s'imbriquent sur {MaxDepth} niveaux au plus.");
        }
        if (ValidateName(key, name, parentId: parentId) is { } error)
            throw new ArgumentException(error, nameof(name));
        var project = GetOrCreate(key);
        if (project.Sections.Count >= MaxSectionsPerProject)
            throw new InvalidOperationException($"Un projet ne peut pas avoir plus de {MaxSectionsPerProject} sections.");
        var section = new ConversationSection { Name = NormalizeName(name), ParentId = parentId };
        project.Sections.Add(section);
        return section;
    }

    public bool Rename(string key, string sectionId, string name)
    {
        if (ValidateName(key, name, sectionId) is { } error)
            throw new ArgumentException(error, nameof(name));
        if (FindSection(key, sectionId) is not { } section)
            return false;
        section.Name = NormalizeName(name);
        return true;
    }

    /// <summary>Change l'icône de la section (null ou vide : icône par défaut). Faux si rien n'a changé.</summary>
    public bool SetIcon(string key, string sectionId, string? icon)
    {
        if (ItemIcons.Validate(icon) is { } error)
            throw new ArgumentException(error, nameof(icon));
        var normalized = ItemIcons.Normalize(icon);
        if (FindSection(key, sectionId) is not { } section || section.Icon == normalized)
            return false;
        section.Icon = normalized;
        return true;
    }

    /// <summary>
    /// Supprime la section ; rien d'autre n'est supprimé : ses sous-sections et ses conversations remontent dans la
    /// section parente (ou au premier niveau, les conversations sans section). Renvoie le nombre de conversations déplacées.
    /// </summary>
    public int Delete(string key, string sectionId)
    {
        if (Find(key) is not { } project || NodeOf(key, sectionId) is not { } node)
            return 0;
        project.Sections.RemoveAll(s => s.Id == sectionId);
        foreach (var child in project.Sections.Where(s => s.ParentId == sectionId))
            child.ParentId = node.ParentId;
        var moved = project.Assignments.Where(a => a.Value == sectionId).Select(a => a.Key).ToList();
        foreach (var id in moved)
        {
            if (node.ParentId is null)
                project.Assignments.Remove(id);
            else
                project.Assignments[id] = node.ParentId;
        }
        return moved.Count;
    }

    /// <summary>Déplace la section d'un rang parmi ses sœurs, vers le haut (delta négatif) ou le bas. Faux si elle est déjà au bord.</summary>
    public bool Move(string key, string sectionId, int delta)
    {
        if (Find(key) is not { } project || delta == 0 || NodeOf(key, sectionId) is not { } node)
            return false;
        var siblings = Tree(key).Where(n => n.ParentId == node.ParentId).Select(n => n.Section).ToList();
        var position = siblings.FindIndex(s => s.Id == sectionId);
        var target = position + Math.Sign(delta);
        if (target < 0 || target >= siblings.Count)
            return false;
        var a = project.Sections.IndexOf(siblings[position]);
        var b = project.Sections.IndexOf(siblings[target]);
        (project.Sections[a], project.Sections[b]) = (project.Sections[b], project.Sections[a]);
        return true;
    }

    /// <summary>Vrai si la section peut monter (ou descendre) parmi ses sœurs.</summary>
    public bool CanMove(string key, string sectionId, int delta)
    {
        if (NodeOf(key, sectionId) is not { } node || delta == 0)
            return false;
        var siblings = Tree(key).Where(n => n.ParentId == node.ParentId).ToList();
        var target = siblings.FindIndex(n => n.Section.Id == sectionId) + Math.Sign(delta);
        return target >= 0 && target < siblings.Count;
    }

    /// <summary>
    /// Raison pour laquelle la section ne peut pas être placée dans <paramref name="parentId"/> (null : premier niveau),
    /// ou null si elle le peut : pas dans elle-même ni dans une de ses sous-sections, profondeur et nom compatibles.
    /// </summary>
    public string? ValidateParent(string key, string sectionId, string? parentId)
    {
        var tree = Tree(key);
        if (tree.FirstOrDefault(n => n.Section.Id == sectionId) is not { } node)
            return "Section inconnue dans ce projet.";
        if (node.ParentId == parentId)
            return "La section est déjà à cet endroit.";
        var subtree = SubtreeIds(key, sectionId);
        var newDepth = 0;
        if (parentId is not null)
        {
            if (tree.FirstOrDefault(n => n.Section.Id == parentId) is not { } parent)
                return "Section de destination inconnue.";
            if (subtree.Contains(parentId))
                return "Une section ne peut pas être placée dans elle-même ni dans une de ses sous-sections.";
            newDepth = parent.Depth + 1;
        }
        var height = tree.Where(n => subtree.Contains(n.Section.Id)).Max(n => n.Depth) - node.Depth;
        if (newDepth + height > MaxDepth - 1)
            return $"Les sections s'imbriquent sur {MaxDepth} niveaux au plus.";
        if (tree.Any(n => n.ParentId == parentId && string.Equals(n.Section.Name, node.Section.Name, StringComparison.CurrentCultureIgnoreCase)))
            return "Une section porte déjà ce nom à cet endroit.";
        return null;
    }

    /// <summary>Place la section (avec ses sous-sections et ses conversations) dans une autre section, ou au premier niveau.</summary>
    public void SetParent(string key, string sectionId, string? parentId)
    {
        if (ValidateParent(key, sectionId, parentId) is { } error)
            throw new ArgumentException(error, nameof(parentId));
        var project = Find(key)!;
        var section = project.Sections.First(s => s.Id == sectionId);
        section.ParentId = parentId;
        // Dernière de ses nouvelles sœurs.
        project.Sections.Remove(section);
        project.Sections.Add(section);
    }

    public bool SetCollapsed(string key, string sectionId, bool collapsed)
    {
        if (FindSection(key, sectionId) is not { } section || section.Collapsed == collapsed)
            return false;
        section.Collapsed = collapsed;
        return true;
    }

    /// <summary>Range une conversation dans une section, ou la retire de toute section (<paramref name="sectionId"/> null).</summary>
    public void Assign(string key, string sessionId, string? sectionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        if (sectionId is null)
        {
            Find(key)?.Assignments.Remove(sessionId);
            return;
        }
        var project = Find(key);
        if (project is null || project.Sections.All(s => s.Id != sectionId))
            throw new ArgumentException("Section inconnue dans ce projet.", nameof(sectionId));
        project.Assignments[sessionId] = sectionId;
    }

    /// <summary>Oublie les sections d'un projet retiré de Cubane.</summary>
    public bool ForgetProject(string key) => FindKey(key) is { } k && _model.Projects.Remove(k);

    /// <summary>Retire le rangement des conversations qui n'existent plus. Renvoie vrai si quelque chose a changé.</summary>
    public bool Prune(string key, IEnumerable<string> existingSessionIds)
    {
        if (Find(key) is not { } project)
            return false;
        var existing = existingSessionIds.ToHashSet(StringComparer.Ordinal);
        var stale = project.Assignments.Keys.Where(id => !existing.Contains(id)).ToList();
        foreach (var id in stale)
            project.Assignments.Remove(id);
        return stale.Count > 0;
    }

    /// <summary>
    /// Répartit l'arbre d'un projet (<see cref="AgentSessionHierarchy.Flatten"/>) en groupes : d'abord les conversations
    /// sans section, puis chaque section dans l'ordre de l'arbre (<see cref="Tree"/>), même vide. Une conversation
    /// enfant suit sa conversation principale. L'ordre des conversations est conservé dans chaque groupe.
    /// </summary>
    public IReadOnlyList<SectionGroup> Group(string key, IReadOnlyList<SessionHierarchyEntry> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var tree = Tree(key);
        var buckets = tree.ToDictionary(n => n.Section.Id, _ => new List<SessionHierarchyEntry>(), StringComparer.Ordinal);
        var loose = new List<SessionHierarchyEntry>();
        List<SessionHierarchyEntry> current = loose;
        foreach (var row in rows)
        {
            if (row.Depth == 0)
                current = SectionOf(key, row.Session.Id) is { } section && buckets.TryGetValue(section.Id, out var bucket) ? bucket : loose;
            current.Add(row);
        }
        var groups = new List<SectionGroup> { new(null, loose) };
        groups.AddRange(tree.Select(n => new SectionGroup(n.Section, buckets[n.Section.Id], n.Depth)));
        return groups;
    }
}
