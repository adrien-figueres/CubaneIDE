using CommunityToolkit.Mvvm.Input;
using Cubane.Core.Agents;
using Cubane.Core.Appearance;
using Cubane.Core.Files;

namespace Cubane.App.ViewModels;

/// <summary>Sections des projets (rangement des conversations) et export des conversations.</summary>
public partial class MainWindowViewModel
{
    // ───────────── Sections ─────────────

    private async Task SaveSectionsAsync()
    {
        try
        {
            await SectionStore.SaveAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Sections non enregistrées : {ex.Message}";
        }
    }

    private void OnSectionCollapsedChanged(SectionItemViewModel section)
    {
        if (SectionStore.SetCollapsed(section.Project.SectionKey, section.Id, section.IsCollapsed))
            _ = SaveSectionsAsync();
    }

    /// <summary>
    /// Demande un nom et crée une section dans le projet, ou une sous-section de <paramref name="parent"/> ;
    /// renvoie son identifiant, ou null si annulé.
    /// </summary>
    private async Task<string?> PromptNewSectionAsync(ProjectItemViewModel project, SectionItemViewModel? parent = null)
    {
        var key = project.SectionKey;
        var title = parent is null ? "Nouvelle section" : "Nouvelle sous-section";
        if (SectionStore.SectionsOf(key).Count >= ConversationSectionStore.MaxSectionsPerProject)
        {
            await _dialogs.ShowMessageAsync(title, $"Un projet ne peut pas avoir plus de {ConversationSectionStore.MaxSectionsPerProject} sections (sous-sections comprises).");
            return null;
        }
        if (parent is not null && !SectionStore.CanHaveSubsections(key, parent.Id))
        {
            await _dialogs.ShowMessageAsync(title, $"Les sections s'imbriquent sur {ConversationSectionStore.MaxDepth} niveaux au plus.");
            return null;
        }
        var message = parent is null
            ? $"Nom de la section dans « {project.Name} ».\nUne section regroupe des conversations principales ; leurs conversations enfants les suivent."
            : $"Nom de la sous-section dans « {parent.FullName} ».\nElle s'affiche dans sa section et peut à son tour recevoir des conversations.";
        var name = await _dialogs.PromptAsync(title, message, string.Empty, n => SectionStore.ValidateName(key, n, parentId: parent?.Id));
        if (name is null)
            return null;
        ConversationSection section;
        try
        {
            section = SectionStore.Create(key, name, parent?.Id);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            await _dialogs.ShowMessageAsync(title, ex.Message); // section parente supprimée entre-temps
            RefreshProjects();
            return null;
        }
        project.IsExpanded = true;
        if (parent is not null)
        {
            // La section parente (et ses ancêtres) se déplient pour montrer la nouvelle sous-section.
            for (var s = parent; s is not null; s = s.ParentSection)
                SectionStore.SetCollapsed(key, s.Id, false);
        }
        await SaveSectionsAsync();
        return section.Id;
    }

    [RelayCommand]
    private async Task NewSubsection(SectionItemViewModel? parent)
    {
        if (parent is null || await PromptNewSectionAsync(parent.Project, parent) is null)
            return;
        RefreshProjects();
        StatusMessage = $"Sous-section créée dans « {parent.FullName} ».";
    }

    /// <summary>Choix de l'icône d'une section ou d'une sous-section.</summary>
    [RelayCommand]
    private async Task ChangeSectionIcon(SectionItemViewModel? section)
    {
        if (section is null)
            return;
        var icon = await _dialogs.PickIconAsync($"Icône de « {section.Name} »",
            "Choisissez une icône au trait ou un émoji pour cette section.", section.Icon, SectionItemViewModel.DefaultIconData);
        if (icon is null)
            return;
        try
        {
            if (!SectionStore.SetIcon(section.Project.SectionKey, section.Id, icon))
                return;
        }
        catch (ArgumentException ex)
        {
            await _dialogs.ShowMessageAsync("Icône de la section", ex.Message);
            return;
        }
        await SaveSectionsAsync();
        RefreshProjects();
    }

    /// <summary>Place la section (avec ses sous-sections et ses conversations) dans une autre section, ou au premier niveau.</summary>
    [RelayCommand]
    private async Task MoveSectionTo(SectionItemViewModel? section)
    {
        if (section is null)
            return;
        var key = section.Project.SectionKey;
        var targets = new List<(string? Id, string Label)>();
        if (section.IsSubsection)
            targets.Add((null, "Premier niveau du projet"));
        targets.AddRange(SectionStore.Tree(key)
            .Where(n => SectionStore.ValidateParent(key, section.Id, n.Section.Id) is null)
            .Select(n => ((string?)n.Section.Id, SectionStore.PathOf(key, n.Section.Id))));
        if (targets.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Déplacer la section",
                $"Aucune destination possible pour « {section.Name} » : les sections s'imbriquent sur {ConversationSectionStore.MaxDepth} niveaux au plus et les noms doivent rester uniques parmi les sections sœurs.");
            return;
        }
        var index = await _dialogs.PickAsync("Déplacer la section",
            $"Où placer « {section.FullName} » ? Ses sous-sections et ses conversations la suivent.",
            targets.Select(t => t.Label).ToList(), "Déplacer");
        if (index < 0)
            return;
        try
        {
            SectionStore.SetParent(key, section.Id, targets[index].Id);
        }
        catch (ArgumentException ex)
        {
            await _dialogs.ShowMessageAsync("Déplacer la section", ex.Message);
            return;
        }
        if (targets[index].Id is { } parentId)
            SectionStore.SetCollapsed(key, parentId, false);
        await SaveSectionsAsync();
        RefreshProjects();
        StatusMessage = $"« {section.Name} » déplacée dans « {targets[index].Label} ».";
    }

    /// <summary>Choix de l'icône d'un projet (enregistrée dans les préférences).</summary>
    [RelayCommand]
    private async Task ChangeProjectIcon(ProjectItemViewModel? project)
    {
        if (project is null || project.IsStandalone)
            return;
        var icon = await _dialogs.PickIconAsync($"Icône de « {project.Name} »",
            "Choisissez une icône au trait ou un émoji pour ce projet. Le dossier sur le disque n'est pas modifié.",
            project.Icon, ItemIcons.Glyphs[0].PathData);
        if (icon is null || !Cubane.Core.Projects.ProjectEntries.SetIcon(Settings, project.Path, icon))
            return;
        RefreshProjects();
        SaveSettingsSoon();
    }

    [RelayCommand]
    private async Task NewSection(ProjectItemViewModel? project)
    {
        if (project is null || await PromptNewSectionAsync(project) is null)
            return;
        RefreshProjects();
        StatusMessage = "Section créée. Rangez-y une conversation par son menu (clic droit › Ranger dans une section).";
    }

    [RelayCommand]
    private async Task RenameSection(SectionItemViewModel? section)
    {
        if (section is null)
            return;
        var key = section.Project.SectionKey;
        var name = await _dialogs.PromptAsync("Renommer la section", "Nouveau nom de la section :", section.Name,
            n => SectionStore.ValidateName(key, n, section.Id));
        if (name is null || !SectionStore.Rename(key, section.Id, name))
            return;
        await SaveSectionsAsync();
        RefreshProjects();
    }

    [RelayCommand]
    private async Task DeleteSection(SectionItemViewModel? section)
    {
        if (section is null)
            return;
        var destination = section.ParentSection is { } parent ? $"dans « {parent.FullName} »" : "dans le projet, sans section";
        var subsections = section.Project.Sections.Count(s => s.ParentSection == section);
        var message = $"Supprimer la section « {section.FullName} » ?\n\n" + (section.SessionCount == 0
            ? "Elle ne contient directement aucune conversation."
            : $"Ses {section.SessionCount} conversation(s) restent {destination} : aucune conversation n'est supprimée.")
            + (subsections == 0 ? string.Empty
                : $"\nSes {subsections} sous-section(s) remontent {(section.ParentSection is { } p ? $"dans « {p.FullName} »" : "au premier niveau")}, avec leurs conversations.");
        if (!await _dialogs.ConfirmAsync("Supprimer la section", message, "Supprimer la section", destructive: true))
            return;
        SectionStore.Delete(section.Project.SectionKey, section.Id);
        await SaveSectionsAsync();
        RefreshProjects();
        StatusMessage = $"Section « {section.FullName} » supprimée ; ses conversations et sous-sections sont conservées.";
    }

    [RelayCommand]
    private async Task MoveSectionUp(SectionItemViewModel? section) => await MoveSectionAsync(section, -1);

    [RelayCommand]
    private async Task MoveSectionDown(SectionItemViewModel? section) => await MoveSectionAsync(section, +1);

    private async Task MoveSectionAsync(SectionItemViewModel? section, int delta)
    {
        if (section is null || !SectionStore.Move(section.Project.SectionKey, section.Id, delta))
            return;
        await SaveSectionsAsync();
        RefreshProjects();
    }

    /// <summary>Nouvelle conversation principale rangée d'emblée dans la section.</summary>
    [RelayCommand]
    private async Task NewSessionInSection(SectionItemViewModel? section)
    {
        if (section is null)
            return;
        NewSessionInProject(section.Project);
        if (Agents.CurrentSession?.Record.Id is { } id)
        {
            SectionStore.Assign(section.Project.SectionKey, id, section.Id);
            section.IsCollapsed = false;
            await SaveSectionsAsync();
            StatusMessage = $"Nouvelle conversation dans la section « {section.Name} » : elle y apparaîtra après le premier message.";
        }
    }

    /// <summary>Range une conversation principale dans une section (null : sans section).</summary>
    public async Task AssignSessionToSectionAsync(ProjectSessionItemViewModel item, string? sectionId)
    {
        if (!item.IsRoot)
            return;
        var key = item.Project.SectionKey;
        try
        {
            SectionStore.Assign(key, item.Id, sectionId);
        }
        catch (ArgumentException)
        {
            RefreshProjects(); // section supprimée entre-temps
            return;
        }
        await SaveSectionsAsync();
        RefreshProjects();
        var name = sectionId is null ? null : SectionStore.SectionsOf(key).FirstOrDefault(s => s.Id == sectionId)?.Name;
        StatusMessage = name is null ? $"« {item.Title} » n'est plus dans une section." : $"« {item.Title} » rangée dans « {name} ».";
    }

    private List<SectionMenuEntry> BuildSectionMenu(ProjectSessionItemViewModel item, ProjectItemViewModel project)
    {
        var entries = project.Sections.Select(s =>
        {
            var id = s.Id;
            return new SectionMenuEntry(s.FullName, new AsyncRelayCommand(() => AssignSessionToSectionAsync(item, id)), item.Section == s);
        }).ToList();
        entries.Add(new SectionMenuEntry("Sans section", new AsyncRelayCommand(() => AssignSessionToSectionAsync(item, null)), item.Section is null));
        entries.Add(new SectionMenuEntry("-"));
        entries.Add(new SectionMenuEntry("Nouvelle section…", new AsyncRelayCommand(() => NewSectionForSessionAsync(item))));
        return entries;
    }

    /// <summary>Crée une section depuis le menu d'une conversation et l'y range.</summary>
    public async Task NewSectionForSessionAsync(ProjectSessionItemViewModel item)
    {
        if (!item.IsRoot || await PromptNewSectionAsync(item.Project) is not { } sectionId)
            return;
        await AssignSessionToSectionAsync(item, sectionId);
    }

    /// <summary>
    /// Chemin de la section d'une conversation (« Front › Bugs »). Seules les conversations principales sont rangées :
    /// une conversation enfant prend la section de sa conversation principale.
    /// </summary>
    private string? SectionPathOf(AgentSessionRecord record)
    {
        var key = ConversationSectionStore.KeyFor(record.IsStandalone ? null : record.WorkingDirectory, record.IsStandalone);
        var current = record;
        for (var guard = 0; current is not null && guard < 20; guard++)
        {
            if (SectionStore.SectionOf(key, current.Id) is { } section)
                return SectionStore.PathOf(key, section.Id);
            current = current.ParentSessionId is { } parent ? Agents.LoadRecord(parent) : null;
        }
        return null;
    }

    // ───────────── Préfixe des conversations d'un projet ─────────────

    /// <summary>Préfixe propre au projet, ou désactivation, ou retour au réglage général (Paramètres des agents).</summary>
    [RelayCommand]
    private async Task SetProjectConversationPrefix(ProjectItemViewModel? project)
    {
        if (project is null || project.IsStandalone)
            return;
        var own = ConversationTitlePrefix.ProjectTemplate(Settings, project.Path);
        var general = ConversationTitlePrefix.Normalize(Settings.ConversationTitlePrefix);
        var state = own is null
            ? $"Ce projet suit le réglage général : {(general.Length > 0 ? $"« {general} »" : "aucun préfixe")}."
            : own.Length == 0 ? "Aucun préfixe pour ce projet (le réglage général est ignoré)." : $"Préfixe du projet : « {own} ».";
        var choice = await _dialogs.ChooseAsync("Préfixe des conversations",
            $"Projet « {project.Name} ». {state}\n\n" +
            "Le préfixe est ajouté au titre des nouvelles conversations, au premier message. Les conversations existantes ne sont pas renommées. " +
            "Le réglage général se trouve dans Affichage › Paramètres des agents.",
            "Définir un préfixe…", "Aucun préfixe", "Suivre le réglage général", "Annuler");
        string? template;
        switch (choice)
        {
            case 0:
                var example = ConversationTitlePrefix.Expand(own is { Length: > 0 } ? own : "[{projet}]",
                    new ConversationPrefixContext(project.Name, null, Agents.SelectedProvider?.Provider.Id ?? "claude-code", DateTimeOffset.Now));
                template = await _dialogs.PromptAsync("Préfixe des conversations",
                    $"Préfixe des nouvelles conversations du projet « {project.Name} » (vide : aucun préfixe).\n" +
                    $"Exemple : « [{{projet}}] » donne « {example} Corriger le build ».\n\nVariables :\n{ConversationTitlePrefix.VariablesHelp}",
                    own is { Length: > 0 } ? own : general, ConversationTitlePrefix.Validate);
                if (template is null)
                    return;
                break;
            case 1:
                template = string.Empty;
                break;
            case 2:
                template = null;
                break;
            default:
                return;
        }
        ConversationTitlePrefix.SetProjectTemplate(Settings, project.Path, template);
        SaveSettingsSoon();
        var now = ConversationTitlePrefix.TemplateFor(Settings, project.Path, standalone: false);
        StatusMessage = now is null ? $"Aucun préfixe pour les conversations de « {project.Name} »" : $"Préfixe des conversations de « {project.Name} » : {now}";
    }

    // ───────────── Récapitulatif des développements ─────────────

    /// <summary>Demande d'affichage du récapitulatif (fenêtre ouverte par la vue).</summary>
    public sealed record RecapRequest(string? Scope, Func<RecapPeriod, CancellationToken, Task<string>> Build, Func<RecapPeriod, string, Task> Save);

    public event Action<RecapRequest>? RecapRequested;

    /// <summary>Récapitulatif quotidien ou hebdomadaire, de tous les projets (paramètre null) ou d'un projet.</summary>
    [RelayCommand]
    private async Task ShowRecap(ProjectItemViewModel? project)
    {
        if (!Settings.AgentHistoryEnabled)
        {
            await _dialogs.ShowMessageAsync("Récapitulatif des développements",
                "L'historique des conversations est désactivé : il n'y a rien à récapituler. Activez-le dans Affichage › Paramètres des agents.");
            return;
        }
        string? filter = null;
        bool standaloneOnly = false;
        if (project is not null)
        {
            if (project.IsStandalone)
                standaloneOnly = true;
            else
                filter = project.Path;
        }
        var scope = project?.Name;
        // Sections relevées ici, sur le fil de l'interface ; l'historique est lu en arrière-plan.
        var sections = Projects.SelectMany(p => p.Sessions).Where(s => s.Section is not null)
            .GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First().Section!.FullName, StringComparer.Ordinal);

        Task<string> Build(RecapPeriod period, CancellationToken ct) => Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            IEnumerable<AgentSessionRecord> records = Agents.LoadAllRecords();
            if (standaloneOnly)
                records = records.Where(r => r.IsStandalone);
            var recap = DevelopmentRecap.Build(records, period, Agents.ProjectDisplayName,
                r => sections.TryGetValue(r.Id, out var path) ? path : null, filter);
            ct.ThrowIfCancellationRequested();
            return recap.ToMarkdown(scope);
        }, ct);

        async Task Save(RecapPeriod period, string markdown)
        {
            var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var name = ConversationExport.SuggestFileName($"Récapitulatif {period.FileStem}{(scope is null ? "" : " " + scope)}", DateTimeOffset.Now);
            // SuggestFileName ajoute la date du jour : inutile ici, la période est déjà dans le nom.
            name = name[..name.LastIndexOf(" - ", StringComparison.Ordinal)] + ".md";
            var path = await _dialogs.PickSaveFileAsync("Enregistrer le récapitulatif", name, Directory.Exists(documents) ? documents : null,
                [("Markdown", ".md"), ("Texte", ".txt")]);
            if (path is null)
                return;
            try
            {
                await AtomicFile.WriteAllTextAsync(path, markdown);
                StatusMessage = $"Récapitulatif enregistré : {path}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await _dialogs.ShowMessageAsync("Enregistrement impossible", $"Le fichier n'a pas pu être écrit :\n{path}\n\n{ex.Message}");
            }
        }

        RecapRequested?.Invoke(new RecapRequest(scope, Build, Save));
    }

    // ───────────── Export ─────────────

    /// <summary>Conversation et, si demandé, toutes ses conversations enfants (niveaux relatifs à la conversation).</summary>
    private static List<(ProjectSessionItemViewModel Item, int Depth)> WithDescendants(ProjectSessionItemViewModel item, bool includeChildren)
    {
        var list = new List<(ProjectSessionItemViewModel, int)> { (item, 0) };
        if (!includeChildren)
            return list;
        var sessions = item.Project.Sessions;
        for (var i = sessions.IndexOf(item) + 1; i >= 1 && i < sessions.Count && sessions[i].Depth > item.Depth; i++)
            list.Add((sessions[i], sessions[i].Depth - item.Depth));
        return list;
    }

    private List<ExportedConversation> Load(IEnumerable<(ProjectSessionItemViewModel Item, int Depth)> items) =>
        items.Select(x => Agents.LoadRecord(x.Item.Id) is { } record ? new ExportedConversation(record, x.Depth, x.Item.Section?.FullName) : null)
            .OfType<ExportedConversation>().ToList();

    [RelayCommand]
    private async Task ExportConversation(ProjectSessionItemViewModel? item)
    {
        if (item is not null)
            await ExportAsync(item.Title, Load(WithDescendants(item, includeChildren: false)));
    }

    [RelayCommand]
    private async Task ExportConversationWithChildren(ProjectSessionItemViewModel? item)
    {
        if (item is not null)
            await ExportAsync(item.Title, Load(WithDescendants(item, includeChildren: true)));
    }

    [RelayCommand]
    private async Task ExportSection(SectionItemViewModel? section)
    {
        if (section is null)
            return;
        // La section et ses sous-sections, dans l'ordre de l'arbre.
        var subtree = SectionStore.SubtreeIds(section.Project.SectionKey, section.Id);
        var sessions = subtree.SelectMany(id => section.Project.Sessions.Where(s => s.Section?.Id == id)).Select(s => (s, s.Depth));
        await ExportAsync($"{section.Project.Name} — {section.FullName}", Load(sessions));
    }

    [RelayCommand]
    private async Task ExportProject(ProjectItemViewModel? project)
    {
        if (project is not null)
            await ExportAsync(project.Name, Load(project.Sessions.Select(s => (s, s.Depth))));
    }

    /// <summary>Export de la conversation affichée (bouton de l'en-tête de la conversation).</summary>
    private async Task ExportCurrentConversationAsync(string id)
    {
        var item = Projects.SelectMany(p => p.Sessions).FirstOrDefault(s => s.Id == id);
        if (item is not null)
        {
            await ExportConversation(item);
            return;
        }
        if (Agents.LoadRecord(id) is { } record)
            await ExportAsync(record.Title, [new ExportedConversation(record)]);
    }

    private async Task ExportAsync(string title, IReadOnlyList<ExportedConversation> conversations)
    {
        if (conversations.Count == 0 || conversations.All(c => c.Record.Events.Count == 0))
        {
            await _dialogs.ShowMessageAsync("Exporter", "Il n'y a aucun échange à exporter : les conversations sans message ou absentes de l'historique sont ignorées.");
            return;
        }
        var count = conversations.Count == 1 ? "1 conversation" : $"{conversations.Count} conversations";
        var choice = await _dialogs.ChooseAsync("Exporter les échanges",
            $"Exporter {count} : « {title} ».\n\n" +
            "• Rapport complet : synthèse (tours, jetons, coût, fichiers touchés), demandes, réponses, actions de l'agent, fichiers modifiés et bilan de chaque tour.\n" +
            "• Réponses seulement : vos demandes et les réponses de l'agent.\n\n" +
            "Le format suit l'extension choisie : .md (Markdown lisible), .txt ou .json (structuré). Les secrets reconnus sont masqués.",
            "Rapport complet", "Réponses seulement", "Annuler");
        if (choice is not (0 or 1))
            return;
        var options = choice == 0 ? ConversationExportOptions.Full : ConversationExportOptions.ResponsesOnly;
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var path = await _dialogs.PickSaveFileAsync("Exporter les échanges", ConversationExport.SuggestFileName(title, DateTimeOffset.Now),
            Directory.Exists(documents) ? documents : null,
            [("Markdown", ".md"), ("Texte", ".txt"), ("JSON", ".json")]);
        if (path is null)
            return;
        try
        {
            var content = ConversationExport.Export(ConversationExport.FormatFor(path), title, conversations, options,
                r => Agents.ProjectDisplayName(r.WorkingDirectory));
            await AtomicFile.WriteAllTextAsync(path, content);
            StatusMessage = $"Échanges exportés : {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Export impossible", $"Le fichier n'a pas pu être écrit :\n{path}\n\n{ex.Message}");
        }
    }
}
