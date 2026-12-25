using System.Text.Json;
using Cubane.Core.Projects;
using Cubane.Core.Settings;

namespace Cubane.Core.Agents;

public sealed record ConversationNode(
    string Key, string? Parent, string Kind, string Title,
    string? ConversationId = null, string? Agent = null, DateTimeOffset? Updated = null);

public sealed record ConversationMessage(string Role, string Text, DateTimeOffset Time);
public sealed record ConversationPage(string Title, string Agent, int Count, IReadOnlyList<ConversationMessage> Messages)
{
    /// <summary>Les messages précédant le rang <paramref name="before"/> (0 : les derniers), à partir d'une page complète.</summary>
    public ConversationPage Slice(int before, int limit)
    {
        var end = before == 0 ? Messages.Count : Math.Min(before, Messages.Count);
        var start = Math.Max(0, end - limit);
        return this with { Messages = Messages.Skip(start).Take(end - start).ToList() };
    }
}

/// <summary>Projection en lecture seule d'un profil Cubane, sans chemins ni données de reprise dans le résultat.</summary>
public sealed class ConversationReader(string profile)
{
    private readonly AgentHistoryStore _history = new(AgentHistoryStore.DefaultDirectory(profile));
    private static readonly JsonDocumentOptions SettingsOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true
    };

    public bool IsAvailable()
    {
        try
        {
            using var entries = System.IO.Directory.EnumerateFileSystemEntries(profile).GetEnumerator();
            entries.MoveNext();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public IReadOnlyList<ConversationNode> ReadTree()
    {
        var sections = new ConversationSectionStore(ConversationSectionStore.DefaultPath(profile));
        var settings = ReadProjectSettings();
        var sessions = _history.List();
        var projects = sessions.GroupBy(r => ConversationSectionStore.KeyFor(r.WorkingDirectory, r.IsStandalone),
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(),
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var path in settings.RecentFolders.Where(path => !string.IsNullOrWhiteSpace(path)))
            projects.TryAdd(ConversationSectionStore.KeyFor(path, false), []);

        var tree = new List<ConversationNode>();
        var ordered = projects.OrderBy(project => project.Key == ConversationSectionStore.StandaloneKey)
            .ThenBy(project => ProjectTitle(settings, project.Key), StringComparer.CurrentCultureIgnoreCase);
        var index = 0;
        foreach (var (key, records) in ordered)
        {
            var project = $"p:{++index}";
            tree.Add(new(project, null, "project", ProjectTitle(settings, key)));
            var branches = sections.Tree(key);
            foreach (var branch in branches)
                tree.Add(new(project + ":s:" + branch.Section.Id,
                    branch.ParentId is { } parent ? project + ":s:" + parent : project, "section", branch.Section.Name));

            var hierarchy = AgentSessionHierarchy.ForNavigation(records);
            foreach (var group in sections.Group(key, hierarchy))
            {
                var location = group.Section is { } section ? project + ":s:" + section.Id : project;
                foreach (var row in group.Entries)
                {
                    var item = row.Session;
                    tree.Add(new(project + ":c:" + item.Id, row.ParentId is { } parent ? project + ":c:" + parent : location,
                        "conversation", item.Title, item.Id, AgentName(item.ProviderId), item.Updated));
                }
            }
        }
        return tree;
    }

    public ConversationPage? ReadConversation(string id, int before, int limit) =>
        before < 0 || limit is < 1 or > 100 ? null : ReadConversation(id)?.Slice(before, limit);

    /// <summary>Conversation entière.</summary>
    public ConversationPage? ReadConversation(string id)
    {
        if (FindFile(id) is null)
            return null;
        var session = _history.Load(id);
        if (session is null || !string.Equals(session.Id, id, StringComparison.Ordinal))
            return null;
        var messages = session.Events.Select<AgentEvent, ConversationMessage?>(evt => evt switch
        {
            UserPromptEvent prompt => new("user", prompt.Text, prompt.Time),
            AssistantTextEvent answer => new("assistant", answer.Text, answer.Time),
            _ => null
        }).OfType<ConversationMessage>().ToList();
        return new(session.Title, AgentName(session.ProviderId), messages.Count, messages);
    }

    /// <summary>Change à chaque enregistrement de la conversation ; null si elle est introuvable.</summary>
    public string? Revision(string id) => FindFile(id) is { } file ? $"{file.LastWriteTimeUtc.Ticks:x}-{file.Length:x}" : null;

    private FileInfo? FindFile(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) return null;
        var file = new FileInfo(Path.Combine(_history.Directory, id + ".json"));
        return file.Exists && file.Length <= 64L * 1024 * 1024 && (file.Attributes & FileAttributes.ReparsePoint) == 0 ? file : null;
    }

    private AppSettings ReadProjectSettings()
    {
        // SettingsStore.Load peut créer une sauvegarde si le fichier est illisible.
        try
        {
            using var stream = File.OpenRead(Path.Combine(profile, "settings.json"));
            using var settings = JsonDocument.Parse(stream, SettingsOptions);
            var result = new AppSettings();
            if (settings.RootElement.TryGetProperty(nameof(AppSettings.ProjectNames), out var names))
                result.ProjectNames = names.Deserialize<Dictionary<string, string>>() ?? [];
            if (settings.RootElement.TryGetProperty(nameof(AppSettings.RecentFolders), out var recent))
                result.RecentFolders = recent.Deserialize<List<string>>() ?? [];
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { return new AppSettings(); }
    }

    private static string ProjectTitle(AppSettings settings, string key)
    {
        if (key == ConversationSectionStore.StandaloneKey) return "Hors projet";
        var named = ProjectEntries.DisplayName(settings, key);
        if (!string.IsNullOrWhiteSpace(named) && named != key) return named;
        return key.TrimEnd('/', '\\').Split('/', '\\').LastOrDefault() is { Length: > 0 } name ? name : key;
    }

    private static string AgentName(string id) => id.ToLowerInvariant() switch
    {
        "codex" => "Codex", "claude" or "claude-code" => "Claude Code", "gemini" or "gemini-cli" => "Gemini",
        "" => "Agent", _ => id
    };
}
