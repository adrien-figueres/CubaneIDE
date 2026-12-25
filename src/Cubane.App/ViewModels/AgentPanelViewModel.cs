using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.App.Services;
using Cubane.Core.Agents;
using Cubane.Core.Settings;
using Cubane.Core.Terminal;
using Cubane.Core.Workspace;

namespace Cubane.App.ViewModels;

/// <summary>Fournisseur affiché dans la liste, avec le résultat de sa dernière détection.</summary>
/// <summary>Raccourci de la zone de saisie vers un fichier d'instructions (existant, ou à créer s'il manque).</summary>
public sealed class InstructionShortcutViewModel(Cubane.Core.Agents.Configuration.InstructionShortcut shortcut)
{
    public Cubane.Core.Agents.Configuration.InstructionShortcut Shortcut { get; } = shortcut;
    public string Name => Shortcut.Name;
    public bool Exists => Shortcut.Exists;
    public bool IsMissing => !Shortcut.Exists;
    public string ToolTip => string.Join(Environment.NewLine,
        Shortcut.Exists ? $"Ouvrir {Shortcut.Name} ({Shortcut.File.ProviderName})" : $"Créer {Shortcut.Name} pour {Shortcut.File.ProviderName}",
        Shortcut.File.Purpose, Shortcut.Path);
}

public partial class ProviderItemViewModel(IAgentProvider provider) : ObservableObject
{
    [ObservableProperty] private ProviderDetection? _detection;
    [ObservableProperty] private bool _isDetecting;

    public IAgentProvider Provider { get; } = provider;
    public string Name => Provider.IsIntegrated ? Provider.DisplayName : $"{Provider.DisplayName} — non intégré";

    public string StatusText
    {
        get
        {
            if (IsDetecting)
                return "Détection en cours…";
            if (Detection is null)
                return "Non vérifié";
            if (!Detection.Installed)
                return "Non installé";
            var version = Detection.Version is null ? string.Empty : $" {Detection.Version}";
            if (Detection.Error is not null)
                return $"Détecté{version} — {Detection.Error}";
            return $"Version{version} · {Detection.AuthDetail ?? "connexion inconnue"}";
        }
    }

    public bool IsReady => Detection is { IsUsable: true } && Provider.IsIntegrated;
    public bool NeedsLogin => Detection is { IsUsable: true, Auth: AuthState.LoggedOut } && Provider.IsIntegrated;
    public bool IsMissing => Detection is { Installed: false };
    public IReadOnlyList<string> Warnings => Detection?.Warnings ?? [];
    public bool HasWarnings => Warnings.Count > 0;
    public bool HasSetupNotice => Detection is not null && (!IsReady || NeedsLogin || HasWarnings);
    public bool RequiresSetup => IsMissing || NeedsLogin || Detection?.Error is not null;
    public string SetupNoticeTitle => IsMissing ? $"Installer {Name}" : NeedsLogin ? $"Connecter {Name}" : Detection?.Error is not null ? "L’agent n’est pas disponible" : "Informations sur l’agent";

    partial void OnDetectionChanged(ProviderDetection? value) => Refresh();
    partial void OnIsDetectingChanged(bool value) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(NeedsLogin));
        OnPropertyChanged(nameof(IsMissing));
        OnPropertyChanged(nameof(Warnings));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(HasSetupNotice));
        OnPropertyChanged(nameof(RequiresSetup));
        OnPropertyChanged(nameof(SetupNoticeTitle));
    }
}

/// <summary>Entrée de la liste des sessions du projet.</summary>
public sealed record AgentSessionItem(string Id, string Title, string ProviderId, DateTimeOffset Updated)
{
    public string Label => $"{Title} — {Updated.ToLocalTime():dd/MM HH:mm}";
}

/// <summary>Dossier d'une conversation affiché dans l'en-tête : le dossier du projet ou un dossier associé.</summary>
/// <param name="FromProject">Dossier associé au projet (toutes ses conversations) : il se retire depuis le menu du projet.</param>
public sealed record ConversationFolderItem(string Path, bool IsPrimary, string? DisplayName = null, bool FromProject = false)
{
    public string Name => DisplayName ?? ProjectItemViewModel.NameOf(Path);
    public bool CanRemove => !IsPrimary && !FromProject;
    public string ToolTip => IsPrimary
        ? $"{Path}\nDossier du projet : dossier de travail de l'agent"
        : FromProject
            ? $"{Path}\nDossier associé au projet : accessible à toutes ses conversations (clic droit sur le projet pour le retirer)"
            : $"{Path}\nDossier associé : accessible à l'agent en plus du dossier de travail";
}

/// <summary>Panneau Agents : état des CLI, sessions du projet, fil de la session courante et envoi de messages.</summary>
public partial class AgentPanelViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly IDialogService _dialogs;
    private readonly Action _saveSettings;
    private readonly AgentHistoryStore _historyStore;
    private readonly string _configDirectory;
    /// <summary>Limite d'utilisation du serveur CubaneCloud, s'il y en a un.</summary>
    public Cubane.Core.Cloud.CloudQuotaBook Quota { get; }
    private readonly Dictionary<string, AgentMessageViewModel> _toolMessages = new(StringComparer.Ordinal);
    private bool _dangerousModeConfirmed;
    private bool _loadingSession;

    // Sessions chargées en mémoire : celle affichée et celles dont un tour tourne en arrière-plan (ADR 0003).
    private readonly Dictionary<string, AgentSession> _live = new(StringComparer.Ordinal);
    // Brouillon de message propre à chaque session.
    private readonly Dictionary<string, string> _drafts = new(StringComparer.Ordinal);
    // Images jointes au brouillon de chaque session (copies rangées par Cubane, ADR 0017).
    private readonly Dictionary<string, IReadOnlyList<string>> _draftImages = new(StringComparer.Ordinal);
    private readonly ImageAttachmentImporter _imageImporter;
    private readonly Dictionary<string, IReadOnlyList<AgentFileAttachment>> _draftFiles = new(StringComparer.Ordinal);
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    private bool _isImportingFiles;
    private string? _editorFolder;
    // Dernier modèle demandé dans chaque session, pour signaler un changement en cours de conversation.
    private readonly Dictionary<string, string?> _lastModels = new(StringComparer.Ordinal);

    [ObservableProperty] private ProviderItemViewModel? _selectedProvider;
    [ObservableProperty] private AgentSessionItem? _selectedSessionItem;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsPromptEmpty))]
    [NotifyCanExecuteChangedFor(nameof(UseSuggestionCommand))]
    private string _prompt = string.Empty;
    public bool IsPromptEmpty => string.IsNullOrEmpty(Prompt);
    [ObservableProperty] private PermissionModeInfo? _selectedPermissionMode;
    [ObservableProperty] private string? _allowedTools;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttachmentToolTip))]
    private bool _includeActiveFile = true;
    public string AttachmentToolTip => IncludeActiveFile ? "Pièces jointes · fichier ouvert inclus" : "Pièces jointes";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _workingDirectory;
    [ObservableProperty] private AgentSession? _currentSession;

    public AgentPanelViewModel(AppSettings settings, string configDirectory, IDialogService dialogs, Action saveSettings)
    {
        _settings = settings;
        _dialogs = dialogs;
        _saveSettings = saveSettings;
        _historyStore = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(configDirectory));
        _configDirectory = configDirectory;
        Quota = new(configDirectory);
        _imageImporter = new ImageAttachmentImporter(_historyStore.Attachments);
        _allowedTools = settings.AgentAllowedTools;

        string? Configured(string id) => settings.AgentExecutables.TryGetValue(id, out var path) ? path : null;
        IAgentProvider[] providers =
        [
            new Cubane.Core.Agents.ClaudeCode.ClaudeCodeProvider(() => Configured(Cubane.Core.Agents.ClaudeCode.ClaudeCodeProvider.ProviderId)),
            new Cubane.Core.Agents.Codex.CodexProvider(() => Configured(Cubane.Core.Agents.Codex.CodexProvider.ProviderId)),
            DetectedOnlyProvider.Gemini(() => Configured("gemini")),
        ];
        foreach (var p in providers)
            Providers.Add(new ProviderItemViewModel(p));
        _selectedProvider = Providers.FirstOrDefault(p => p.Provider.Id == settings.AgentProviderId) ?? Providers[0];
        LoadModelChoices();
        ModelSelector.ValueChanged += _ => OnModelSelected();
    }

    /// <summary>Choix du modèle dans la saisie ; pris en compte dès le prochain message, y compris dans une session en cours.</summary>
    public ModelSelectorViewModel ModelSelector { get; } = new();

    /// <summary>Modèle transmis à la CLI au prochain tour (null = modèle par défaut).</summary>
    public string? Model => ModelSelector.Value;

    /// <summary>Infobulle du sélecteur : choix courant et modèle annoncé par la CLI au dernier tour de la session.</summary>
    public string ModelToolTip
    {
        get
        {
            var text = $"Modèle : {ModelSelector.Summary}. Appliqué à partir du prochain message, y compris dans cette session.";
            var reported = CurrentSession?.Record.Events.OfType<SessionStartedEvent>().LastOrDefault()?.Model;
            return reported is null ? text : $"{text}\nModèle annoncé par la CLI au dernier tour : {reported}.";
        }
    }

    public ObservableCollection<ProviderItemViewModel> Providers { get; } = [];
    public ObservableCollection<AgentSessionItem> Sessions { get; } = [];
    private readonly DeferredObservableCollection<AgentMessageViewModel> _messages = new();
    public ObservableCollection<AgentMessageViewModel> Messages => _messages;
    public ObservableCollection<PermissionModeInfo> PermissionModes { get; } = [];

    /// <summary>Chemin et ligne du fichier actif, fournis par la fenêtre principale.</summary>
    public Func<(string Path, int Line)?>? ActiveFileProvider { get; set; }

    public bool HasFolder => WorkingDirectory is not null;
    public bool HasNoFolder => WorkingDirectory is null;
    // Pendant un tour, l'envoi reste possible : le message est mis en file et part à la fin du tour.
    public bool CanSend => !IsViewingSubAgent && !IsImportingFiles && HasFolder && SelectedProvider?.IsReady == true;

    /// <summary>Messages de la session affichée qui attendent la fin du tour en cours.</summary>
    public ObservableCollection<QueuedTurn> QueuedMessages { get; } = [];
    public bool HasQueuedMessages => QueuedMessages.Count > 0;
    public string SendToolTip => IsBusy ? "Mettre en file : envoyé à la fin du tour en cours (Ctrl+Entrée)" : "Envoyer (Ctrl+Entrée)";

    private void RefreshQueuedMessages()
    {
        QueuedMessages.Clear();
        foreach (var turn in CurrentSession?.Queue ?? [])
            QueuedMessages.Add(turn);
        OnPropertyChanged(nameof(HasQueuedMessages));
    }

    /// <summary>Retire un message de la file et le remet dans la saisie, devant le brouillon.</summary>
    [RelayCommand]
    private void RemoveQueued(QueuedTurn? turn)
    {
        if (turn is not null && CurrentSession is { } session && session.RemoveQueued(turn))
        {
            Prompt = QueuedTurn.RestoreToDraft([turn], Prompt);
            SetPendingImages(QueuedTurn.RestoreImages([turn], PendingImages.Select(i => i.Path)));
            SetPendingFiles(QueuedTurn.RestoreFiles([turn], PendingFiles));
        }
    }

    public ObservableCollection<AgentFileAttachment> PendingFiles { get; } = [];
    public bool HasPendingFiles => PendingFiles.Count > 0;

    private void SetPendingFiles(IEnumerable<AgentFileAttachment> files)
    {
        var snapshot = files.ToList();
        PendingFiles.Clear();
        foreach (var file in snapshot) PendingFiles.Add(file);
        OnPropertyChanged(nameof(HasPendingFiles));
    }

    public async Task AddFilesAsync(IEnumerable<string> paths)
    {
        if (IsImportingFiles || CurrentSession is not { } session) return;
        IsImportingFiles = true;
        var errors = new List<string>();
        var initialCount = PendingFiles.Count;
        var added = new List<AgentFileAttachment>();
        try
        {
            foreach (var path in paths)
            {
                if (AgentImages.LooksLikeImage(path) && SupportsImages)
                {
                    if (session == CurrentSession) await AddImageFilesAsync([path]);
                    continue;
                }
                if (initialCount + added.Count >= AgentFiles.MaxPerMessage)
                {
                    errors.Add($"{AgentFiles.MaxPerMessage} fichiers au plus par message.");
                    break;
                }
                try { added.Add(await AgentFiles.ImportAsync(_historyStore.Attachments, path)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
                { errors.Add($"{Path.GetFileName(path)} : {ex.Message}"); }
            }
            if (session == CurrentSession) SetPendingFiles(PendingFiles.Concat(added));
            else _draftFiles[session.Record.Id] = (_draftFiles.GetValueOrDefault(session.Record.Id) ?? []).Concat(added).ToList();
            if (errors.Count > 0) await _dialogs.ShowMessageAsync("Fichiers non joints", string.Join(Environment.NewLine, errors));
        }
        finally { IsImportingFiles = false; }
    }

    [RelayCommand]
    private async Task AttachFiles()
    {
        var files = await _dialogs.PickFilesAsync("Joindre des fichiers");
        await AddFilesAsync(files);
    }

    [RelayCommand]
    private void RemovePendingFile(AgentFileAttachment? file)
    {
        if (file is null || IsImportingFiles || !PendingFiles.Remove(file)) return;
        _historyStore.Attachments.Delete([file.Path]);
        OnPropertyChanged(nameof(HasPendingFiles));
    }

    [RelayCommand]
    private async Task PreviewFile(AgentFileAttachment? file)
    {
        if (file is null) return;
        try
        {
            var text = await AgentFiles.ReadTextAsync(file.Path);
            if (text is not null) await _dialogs.ShowTextPreviewAsync(file.Label, text);
            else await _dialogs.ShowMessageAsync(file.Label, "Contenu binaire ou texte de plus de 256 Kio. La copie sera accessible aux outils de lecture de l'agent si sa CLI le permet.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { await _dialogs.ShowMessageAsync("Fichier introuvable ou illisible", ex.Message); }
    }

    // ───────────── Images jointes (ADR 0017) ─────────────

    /// <summary>Images jointes au message en cours de rédaction, transmises à l'envoi.</summary>
    public ObservableCollection<AttachedImageViewModel> PendingImages { get; } = [];
    public bool HasPendingImages => PendingImages.Count > 0;

    /// <summary>La CLI choisie (version installée) sait recevoir des images.</summary>
    public bool SupportsImages => SelectedProvider?.Detection?.Features.Contains(AgentFeatures.Images) == true;

    public string ImageButtonToolTip => SupportsImages
        ? $"Joindre une image (PNG, JPEG, GIF, WebP ; {AgentImages.MaxPerMessage} au plus). Vous pouvez aussi coller une capture (Ctrl+V) ou glisser un fichier dans la saisie."
        : $"{SelectedProvider?.Name ?? "Ce fournisseur"} (version installée) ne permet pas de joindre des images.";

    private void SetPendingImages(IEnumerable<string> paths)
    {
        PendingImages.Clear();
        foreach (var path in paths)
            PendingImages.Add(new AttachedImageViewModel(path, 160));
        OnPropertyChanged(nameof(HasPendingImages));
    }

    /// <summary>Joint des fichiers image (sélecteur, glisser-déposer, fichiers copiés). Les autres fichiers sont signalés.</summary>
    public async Task AddImageFilesAsync(IEnumerable<string> files)
    {
        var rejected = new List<string>();
        foreach (var file in files)
        {
            if (!await CanAddImageAsync())
                break;
            try
            {
                AddPendingImage(await _imageImporter.ImportFileAsync(file));
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                rejected.Add($"{Path.GetFileName(file)} : {ex.Message}");
            }
        }
        if (rejected.Count > 0)
            await _dialogs.ShowMessageAsync("Image non jointe", string.Join(Environment.NewLine, rejected));
    }

    /// <summary>Joint une image collée depuis le presse-papiers (capture d'écran…).</summary>
    public async Task AddImageAsync(Avalonia.Media.Imaging.Bitmap bitmap)
    {
        if (!await CanAddImageAsync())
            return;
        try
        {
            AddPendingImage(await _imageImporter.ImportBitmapAsync(bitmap));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Image non jointe", ex.Message);
        }
    }

    private async Task<bool> CanAddImageAsync()
    {
        if (!SupportsImages)
        {
            await _dialogs.ShowMessageAsync("Images non prises en charge", ImageButtonToolTip);
            return false;
        }
        if (PendingImages.Count >= AgentImages.MaxPerMessage)
        {
            await _dialogs.ShowMessageAsync("Trop d'images", $"{AgentImages.MaxPerMessage} images au plus par message.");
            return false;
        }
        return true;
    }

    private void AddPendingImage(string path)
    {
        PendingImages.Add(new AttachedImageViewModel(path, 160));
        OnPropertyChanged(nameof(HasPendingImages));
    }

    [RelayCommand]
    private async Task AttachImages()
    {
        var files = await _dialogs.PickFilesAsync("Joindre des images");
        if (files.Count > 0)
            await AddImageFilesAsync(files);
    }

    /// <summary>Retire une image de la saisie et supprime la copie rangée par Cubane (pas le fichier d'origine).</summary>
    [RelayCommand]
    private void RemovePendingImage(AttachedImageViewModel? image)
    {
        if (image is null || !PendingImages.Remove(image))
            return;
        _historyStore.Attachments.Delete([image.Path]);
        OnPropertyChanged(nameof(HasPendingImages));
    }

    /// <summary>Ouvre une image jointe avec l'application par défaut du système.</summary>
    [RelayCommand]
    private async Task OpenImage(AttachedImageViewModel? image)
    {
        if (image is null)
            return;
        if (!_historyStore.Attachments.Owns(image.Path) || !AgentImages.IsSupported(image.Path))
        {
            await _dialogs.ShowMessageAsync("Ouverture refusée", "Seules les images copiées par Cubane peuvent être ouvertes depuis une pièce jointe.");
            return;
        }
        if (!File.Exists(image.Path))
        {
            await _dialogs.ShowMessageAsync("Image introuvable", image.Path);
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(image.Path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            await _dialogs.ShowMessageAsync("Ouverture impossible", ex.Message);
        }
    }

    /// <summary>Supprime les images du brouillon d'une conversation supprimée.</summary>
    private void DiscardDraftImages(string sessionId)
    {
        if (CurrentSession?.Record.Id == sessionId)
        {
            _historyStore.Attachments.Delete(PendingFiles.Select(f => f.Path));
            SetPendingFiles([]);
        }
        if (_draftFiles.Remove(sessionId, out var files))
            _historyStore.Attachments.Delete(files.Select(f => f.Path));
        if (_draftImages.Remove(sessionId, out var images))
            _historyStore.Attachments.Delete(images);
    }

    /// <summary>
    /// Arrête le tour d'une session ; les messages en file ne sont pas envoyés mais rendus à sa saisie (ou à son brouillon).
    /// </summary>
    private void StopSession(AgentSession session)
    {
        var queued = session.TakeQueue();
        if (queued.Count > 0)
        {
            if (session == CurrentSession)
            {
                Prompt = QueuedTurn.RestoreToDraft(queued, Prompt);
                SetPendingImages(QueuedTurn.RestoreImages(queued, PendingImages.Select(i => i.Path)));
                SetPendingFiles(QueuedTurn.RestoreFiles(queued, PendingFiles));
            }
            else
            {
                _draftFiles[session.Record.Id] = QueuedTurn.RestoreFiles(queued, _draftFiles.GetValueOrDefault(session.Record.Id) ?? []);
                _drafts[session.Record.Id] = QueuedTurn.RestoreToDraft(queued, _drafts.GetValueOrDefault(session.Record.Id, string.Empty));
                var images = QueuedTurn.RestoreImages(queued, _draftImages.GetValueOrDefault(session.Record.Id) ?? []);
                if (images.Count > 0)
                    _draftImages[session.Record.Id] = images;
            }
        }
        session.Cancel();
    }
    public bool HasNoMessages => Messages.Count == 0;
    public string UsageNotice => SelectedProvider?.Provider.UsageNotice ?? string.Empty;
    public string InstallHint => SelectedProvider?.Provider.InstallHint ?? string.Empty;
    public string? PermissionDescription => SelectedPermissionMode?.Description;
    public string SessionHeader => HasNoMessages && CurrentSession?.Record.Title is null or "Nouvelle session"
        ? string.Empty : CurrentSession?.Record.Title ?? "Nouvelle session";
    public string? ParentConversationLabel { get; private set; }
    /// <summary>Titre de la conversation parente, à masquer en mode incognito.</summary>
    public string? ParentConversationTitle { get; private set; }
    public bool HasParentConversation => ParentConversationLabel is not null;

    /// <summary>Vrai quand la vue doit placer le curseur dans la saisie après le prochain changement du prompt.</summary>
    public bool PromptFocusRequested { get; set; }

    /// <summary>Suggestion de l'accueil : pré-remplit la saisie (jamais envoyée automatiquement).</summary>
    [RelayCommand(CanExecute = nameof(IsPromptEmpty))]
    private void UseSuggestion(string? kind)
    {
        if (!IsPromptEmpty) return;
        var text = kind switch
        {
            "plan" => "Aide-moi à préparer un plan avant de coder. Voici mon idée : ",
            "debug" => "Trouve la cause de ce bug et aide-moi à le corriger : ",
            "explain" => "Fais-moi découvrir ce projet. Par où commencer pour comprendre le code, le compiler et le tester ?",
            "tests" => "Écris des tests pour ",
            _ => string.Empty,
        };
        if (kind == "plan" && PermissionModes.FirstOrDefault(m => m.Id == "plan") is { } planMode)
            SelectedPermissionMode = planMode;
        PromptFocusRequested = true;
        Prompt = text;
        if (Prompt == text && PromptFocusRequested)
            OnPropertyChanged(nameof(Prompt));
    }

    /// <summary>Événement pour que la vue fasse défiler le fil jusqu'en bas.</summary>
    /// <summary>Messages ajoutés au fil ; l'argument vaut vrai s'il faut aller en bas quelle que soit la position de lecture.</summary>
    public event Action<bool>? MessagesAppended;

    /// <summary>La liste des sessions ou la session courante a changé (pour la barre latérale).</summary>
    public event Action? SessionsChanged;

    /// <summary>Un tour vient de se terminer dans une session (affichée ou non) : l'éditeur revérifie ses fichiers.</summary>
    public event Action<AgentSession>? TurnFinished;

    /// <summary>Une session doit être montrée à l'utilisateur (transmission de contexte…).</summary>
    public event Action? SessionRequested;

    /// <summary>Dossiers de projets proposés comme destinations (fournis par la fenêtre principale).</summary>
    public Func<IReadOnlyList<string>>? ProjectFoldersProvider { get; set; }

    /// <summary>Registre partagé des tours en cours, pour signaler les travaux concurrents.</summary>
    public WorkspaceActivity Activity { get; } = new();

    public string? CurrentSessionId => CurrentSession is { } s && (s.Record.Events.Count > 0 || s.Record.ParentSessionId is not null) ? s.Record.Id : null;

    public int RunningCount => _live.Values.Count(s => s.IsBusy);
    public bool HasRunning => RunningCount > 0;
    public string RunningText
    {
        get
        {
            var text = RunningCount == 1 ? "1 agent en cours" : $"{RunningCount} agents en cours";
            var sub = RunningSubAgents;
            return sub == 0 ? text : $"{text} · {sub} sous-agent{(sub > 1 ? "s" : "")}";
        }
    }

    public bool IsSessionRunning(string id) => _live.TryGetValue(id, out var s) && s.IsBusy;

    /// <summary>Titres des sessions dont un tour est en cours avec ce fournisseur (mise à jour d'une CLI différée).</summary>
    public IReadOnlyList<string> RunningSessionTitles(string providerId) =>
        _live.Values.Where(s => s.IsBusy && s.Provider.Id == providerId)
            .Select(s => $"{s.Record.Title} ({ContextName(s.Record)})").ToList();

    public string ProjectName => IsStandalone ? StandaloneLabel : WorkingDirectory is { } wd ? ProjectDisplayName(wd) : string.Empty;

    /// <summary>Nom affiché d'un projet : le nom choisi dans Cubane, sinon le nom de son dossier.</summary>
    public string ProjectDisplayName(string folder) => Cubane.Core.Projects.ProjectEntries.DisplayName(_settings, folder);

    /// <summary>Toutes les conversations de l'historique avec leurs événements (récapitulatif) ; vide si l'historique est désactivé.</summary>
    public IReadOnlyList<AgentSessionRecord> LoadAllRecords() => _settings.AgentHistoryEnabled ? _historyStore.LoadAll() : [];

    /// <summary>Chemin de la section d'une conversation (« Front › Bugs »), fourni par la fenêtre principale.</summary>
    public Func<AgentSessionRecord, string?>? SectionPathOf { get; set; }

    /// <summary>Préfixe développé pour le titre d'une nouvelle conversation, ou null (aucun préfixe réglé).</summary>
    private string? TitlePrefixFor(AgentSessionRecord record)
    {
        if (ConversationTitlePrefix.TemplateFor(_settings, record.WorkingDirectory, record.IsStandalone) is not { } template)
            return null;
        var context = new ConversationPrefixContext(record.IsStandalone ? null : ProjectDisplayName(record.WorkingDirectory),
            SectionPathOf?.Invoke(record), record.ProviderId, DateTimeOffset.Now);
        return ConversationTitlePrefix.Expand(template, context);
    }

    public const string StandaloneLabel = "Hors projet";

    /// <summary>Nom du projet d'une conversation, ou « Hors projet ».</summary>
    public string ContextName(AgentSessionRecord record) =>
        record.IsStandalone ? StandaloneLabel : ProjectDisplayName(record.WorkingDirectory);

    // ───────────── Dossiers de la conversation ─────────────

    /// <summary>La conversation affichée n'appartient à aucun projet.</summary>
    public bool IsStandalone => CurrentSession?.Record.IsStandalone == true;

    /// <summary>Dossier du projet (sauf hors projet) puis dossiers associés de la conversation affichée.</summary>
    public ObservableCollection<ConversationFolderItem> Folders { get; } = [];
    public bool HasAdditionalFolders => Folders.Count > (IsStandalone ? 0 : 1);
    public bool HasAssociatedFolders => CurrentSession?.Record.ExtraDirectories.Count > 0;

    /// <summary>Dossier de travail, à masquer en mode incognito dans l'info-bulle du projet.</summary>
    public string? WorkingFolderName => WorkingDirectory is { } wd ? ProjectItemViewModel.NameOf(wd) : null;

    public string ProjectToolTip => IsStandalone
        ? $"Conversation hors projet : elle n'appartient à aucun projet.\nDossier de travail propre : {WorkingDirectory}"
        : WorkingDirectory ?? string.Empty;

    public string AddFolderToolTip
    {
        get
        {
            var text = "Associer un dossier à cette conversation : l'agent pourra y accéder en plus de son dossier de travail.";
            return SelectedProvider?.Detection is { } d && !d.Features.Contains(AgentFeatures.AdditionalDirectories)
                ? $"{text}\nLa version détectée de {SelectedProvider.Provider.DisplayName} n'accepte pas de dossier supplémentaire : seul le dossier principal lui sera transmis."
                : text;
        }
    }

    private void RefreshFolders()
    {
        Folders.Clear();
        if (CurrentSession?.Record is { } record)
        {
            if (!record.IsStandalone)
                Folders.Add(new ConversationFolderItem(record.WorkingDirectory, IsPrimary: true, ProjectDisplayName(record.WorkingDirectory)));
            foreach (var folder in record.ExtraDirectories)
                Folders.Add(new ConversationFolderItem(folder, IsPrimary: false));
            foreach (var folder in ProjectFoldersOf(record))
                if (!Folders.Any(f => ConversationFolders.PathEquals(f.Path, folder)))
                    Folders.Add(new ConversationFolderItem(folder, IsPrimary: false, FromProject: true));
        }
        OnPropertyChanged(nameof(IsStandalone));
        OnPropertyChanged(nameof(HasAdditionalFolders));
        OnPropertyChanged(nameof(HasAssociatedFolders));
        OnPropertyChanged(nameof(ProjectName));
        OnPropertyChanged(nameof(ProjectToolTip));
        OnPropertyChanged(nameof(WorkingFolderName));
        OnPropertyChanged(nameof(AddFolderToolTip));
    }

    /// <summary>Associe un dossier choisi par l'utilisateur à la conversation affichée (pris en compte au prochain message).</summary>
    [RelayCommand]
    private async Task AddFolder()
    {
        if (CurrentSession is { } session)
            await AddFolderToSessionAsync(session.Record.Id);
    }

    [RelayCommand]
    private async Task RemoveFolder(ConversationFolderItem? item)
    {
        if (item is not null && !item.IsPrimary && CurrentSession is { } session)
            await RemoveFolderFromSessionAsync(session.Record.Id, item.Path);
    }

    /// <summary>
    /// Associe un dossier choisi par l'utilisateur à une conversation, affichée ou non (menu contextuel de la liste).
    /// Pris en compte au prochain message ; la date d'activité ne change pas.
    /// </summary>
    public async Task AddFolderToSessionAsync(string id)
    {
        if (FindFolderTarget(id) is not { } target)
        {
            await _dialogs.ShowMessageAsync("Associer un dossier", "Cette conversation n'est pas dans l'historique.");
            return;
        }
        var folder = await _dialogs.PickFolderAsync($"Associer un dossier à « {target.Record.Title} »");
        if (folder is null)
            return;
        // Relire : la conversation a pu être ouverte, modifiée ou supprimée pendant le choix du dossier.
        if (FindFolderTarget(id) is not { } current)
            return;
        if ((ConversationFolders.Validate(current.Record, folder)
             ?? (ProjectFoldersOf(current.Record).Any(f => ConversationFolders.PathEquals(f, folder))
                 ? "Ce dossier est déjà associé au projet : toutes ses conversations y ont accès." : null)) is { } error)
        {
            await _dialogs.ShowMessageAsync("Associer un dossier", error);
            return;
        }
        var providerName = Providers.FirstOrDefault(p => p.Provider.Id == current.Record.ProviderId)?.Provider.DisplayName ?? current.Record.ProviderId;
        if (!await EnsureTrustedAsync([folder], providerName))
            return;
        if (FindFolderTarget(id) is not { } final || ConversationFolders.Validate(final.Record, folder) is not null)
            return;
        ConversationFolders.Add(final.Record, folder);
        await PersistFoldersAsync(final);
    }

    /// <summary>Retire un dossier associé d'une conversation, affichée ou non. Aucun fichier n'est supprimé.</summary>
    public async Task RemoveFolderFromSessionAsync(string id, string folder)
    {
        if (FindFolderTarget(id) is not { } target || !ConversationFolders.Remove(target.Record, folder))
            return;
        await PersistFoldersAsync(target);
    }

    /// <summary>Dossiers associés au projet d'une conversation (aucun hors projet).</summary>
    public IReadOnlyList<string> ProjectFoldersOf(AgentSessionRecord record) =>
        record.IsStandalone ? [] : Cubane.Core.Projects.ProjectEntries.Folders(_settings, record.WorkingDirectory);

    /// <summary>Associe un dossier à un projet : toutes ses conversations y ont accès à partir de leur prochain message.</summary>
    public async Task AddProjectFolderAsync(string projectPath)
    {
        var folder = await _dialogs.PickFolderAsync($"Associer un dossier au projet « {ProjectDisplayName(projectPath)} »");
        if (folder is null)
            return;
        if (Cubane.Core.Projects.ProjectEntries.ValidateFolder(_settings, projectPath, folder) is { } error)
        {
            await _dialogs.ShowMessageAsync("Associer un dossier au projet", error);
            return;
        }
        if (!await EnsureTrustedAsync([folder], "Chaque agent de ce projet"))
            return;
        if (Cubane.Core.Projects.ProjectEntries.ValidateFolder(_settings, projectPath, folder) is not null)
            return;
        Cubane.Core.Projects.ProjectEntries.AddFolder(_settings, projectPath, folder);
        OnProjectFoldersChanged();
    }

    /// <summary>Retire un dossier associé à un projet (aucun fichier n'est supprimé).</summary>
    public Task RemoveProjectFolderAsync(string projectPath, string folder)
    {
        if (Cubane.Core.Projects.ProjectEntries.RemoveFolder(_settings, projectPath, folder))
            OnProjectFoldersChanged();
        return Task.CompletedTask;
    }

    private void OnProjectFoldersChanged()
    {
        _saveSettings();
        RefreshFolders();
        SessionsChanged?.Invoke();
    }

    /// <summary>Dossiers associés d'une conversation de la liste : ceux de la conversation chargée, plus récents que son fichier pendant un tour.</summary>
    public IReadOnlyList<string> AssociatedFoldersOf(AgentSessionRecord listed) =>
        _live.TryGetValue(listed.Id, out var live) ? live.Record.ExtraDirectories : listed.ExtraDirectories;

    /// <summary>Conversation chargée en mémoire, sinon lue dans l'historique (null si elle n'y est pas).</summary>
    private (AgentSessionRecord Record, AgentSession? Live)? FindFolderTarget(string id)
    {
        if (_live.TryGetValue(id, out var live))
            return (live.Record, live);
        return _settings.AgentHistoryEnabled && _historyStore.Load(id) is { } record ? (record, null) : null;
    }

    private Task PersistFoldersAsync((AgentSessionRecord Record, AgentSession? Live) target) =>
        target.Live is { } live ? PersistFoldersAsync(live) : PersistRecordFoldersAsync(target.Record);

    /// <summary>Enregistre les dossiers d'une conversation qui n'est pas chargée en mémoire.</summary>
    private async Task PersistRecordFoldersAsync(AgentSessionRecord record)
    {
        try
        {
            await _historyStore.SaveAsync(record, touch: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Dossiers non enregistrés", $"L'historique n'a pas pu être modifié : {ex.Message}");
            return;
        }
        SessionsChanged?.Invoke();
    }

    /// <summary>Enregistre les dossiers d'une conversation déjà présente dans l'historique, sans changer sa date d'activité.</summary>
    private async Task PersistFoldersAsync(AgentSession session)
    {
        if (session == CurrentSession)
            RefreshFolders();
        // Pendant un tour, l'enregistrement de fin de tour conserve la nouvelle liste ; une session vide est enregistrée à son premier message.
        if (!_settings.AgentHistoryEnabled || session.IsBusy || (session.Record.Events.Count == 0 && session.Record.ParentSessionId is null))
        {
            SessionsChanged?.Invoke(); // la liste reflète la nouvelle liste de dossiers
            return;
        }
        try
        {
            await _historyStore.SaveAsync(session.Record, touch: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Dossiers non enregistrés", $"L'historique n'a pas pu être modifié : {ex.Message}");
        }
        SessionsChanged?.Invoke();
    }

    /// <summary>
    /// Demande l'autorisation des dossiers pas encore autorisés (le dossier de travail propre d'une conversation
    /// hors projet, créé par Cubane, n'en a pas besoin). Faux si l'utilisateur refuse.
    /// </summary>
    private async Task<bool> EnsureTrustedAsync(IReadOnlyList<string> folders, string providerName)
    {
        var untrusted = folders.Where(f => !_settings.IsAgentFolderTrusted(f) && !ConversationFolders.IsStandaloneDirectory(_configDirectory, f))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (untrusted.Count == 0)
            return true;
        var several = untrusted.Count > 1;
        var trusted = await _dialogs.ConfirmAsync(several ? "Autoriser l'agent dans ces dossiers" : "Autoriser l'agent dans ce dossier",
            $"{providerName} va pouvoir accéder à :\n{string.Join("\n", untrusted)}\n\n" +
            $"Il pourra lire les fichiers de {(several ? "ces dossiers" : "ce dossier")} et, selon le mode d'autorisation choisi, les modifier ou lancer des commandes. " +
            "En mode non interactif, la CLI ne présente pas sa propre demande de confiance : n'autorisez que des dossiers de confiance.",
            several ? "Autoriser ces dossiers" : "Autoriser ce dossier");
        if (!trusted)
            return false;
        foreach (var folder in untrusted)
            _settings.TrustedAgentFolders.Add(folder);
        _saveSettings();
        return true;
    }

    /// <summary>Arrête tous les tours en cours (fermeture de Cubane).</summary>
    public void CancelAll()
    {
        foreach (var s in _live.Values.Where(s => s.IsBusy).ToList())
            s.Cancel();
    }

    /// <summary>Une CLI a annoncé l'état d'une limite d'usage (fournisseur, état).</summary>
    public event Action<string, UsageLimitEvent>? UsageLimitReported;

    /// <summary>Les sessions actives priment sur la version disque, parfois en retard d'un tour.</summary>
    public async Task<IReadOnlyList<ConversationSummary>> LoadSummariesAsync()
    {
        var byId = new Dictionary<string, ConversationSummary>(StringComparer.Ordinal);
        if (_settings.AgentHistoryEnabled)
        {
            foreach (var summary in await Task.Run(_historyStore.ListSummaries))
                byId[summary.Usage.SessionId] = summary;
        }
        foreach (var session in _live.Values)
            if (session.Record.Events.Count > 0)
                byId[session.Record.Id] = ConversationSummary.From(session.Record);
        return byId.Values.ToList();
    }

    /// <summary>Copie superficielle : la liste d'événements d'une session en cours continue de grandir.</summary>
    private static AgentSessionRecord CopyForReading(AgentSessionRecord r) => new()
    {
        Id = r.Id, ProviderId = r.ProviderId, Title = r.Title, WorkingDirectory = r.WorkingDirectory, IsStandalone = r.IsStandalone,
        AdditionalDirectories = r.AdditionalDirectories, ParentSessionId = r.ParentSessionId, ProviderSessionId = r.ProviderSessionId,
        Created = r.Created, Updated = r.Updated, Events = [.. r.Events],
    };

    /// <summary>Une conversation avec ses échanges (en mémoire si elle est chargée, sinon depuis l'historique).</summary>
    public AgentSessionRecord? LoadRecord(string id) =>
        _live.TryGetValue(id, out var live) ? CopyForReading(live.Record) : _historyStore.Load(id);

    /// <summary>Sessions enregistrées pour un dossier, de la plus récente à la plus ancienne.</summary>
    public IReadOnlyList<AgentSessionRecord> ListSessions(string folder)
    {
        if (!_settings.AgentHistoryEnabled)
            return [];
        try
        {
            return _historyStore.List(folder);
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <summary>Affiche une session (de n'importe quel projet) ; un tour en cours ailleurs continue.</summary>
    public LoadingViewModel Loading { get; set; } = new();
    private int _sessionOpenVersion;

    public async Task<IReadOnlyList<AgentSessionRecord>> ListSessionHeadersAsync()
    {
        if (!_settings.AgentHistoryEnabled) return [];
        try { return await Task.Run(() => _historyStore.List()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    public async void OpenSession(string id)
    {
        ReturnToParent();
        var version = ++_sessionOpenVersion;
        if (id == CurrentSession?.Record.Id)
            return;
        if (_live.TryGetValue(id, out var live))
        {
            AttachSession(live);
            return;
        }
        using var operation = Loading.Begin("Ouverture de la conversation…");
        var record = await Task.Run(() => _historyStore.Load(id));
        if (version != _sessionOpenVersion) return;
        // Cubane Remote a pu lancer un tour dans cette conversation pendant sa lecture.
        if (_live.TryGetValue(id, out live))
        {
            AttachSession(live);
            return;
        }
        var provider = Providers.FirstOrDefault(p => p.Provider.Id == record?.ProviderId);
        if (record is null || provider is null)
        {
            _ = _dialogs.ShowMessageAsync("Session illisible", "Cette session n'a pas pu être chargée depuis l'historique.");
            return;
        }
        _loadingSession = true;
        try
        {
            SelectedProvider = provider;
        }
        finally
        {
            _loadingSession = false;
        }
        AttachSession(NewSession(provider.Provider, record));
        if (!provider.Provider.Capabilities.HasFlag(AgentCapabilities.Resume))
            CurrentSession!.AddNotice("Ce fournisseur ne permet pas de reprendre la conversation : un nouveau message repartira sans contexte.");
    }

    /// <summary>Démarre une nouvelle session vide dans un dossier (par défaut celui de la session affichée ou de l'éditeur).</summary>
    /// <remarks>Sans dossier indiqué, une conversation hors projet affichée est suivie d'une nouvelle conversation hors projet.</remarks>
    public void BeginNewSession(string? folder = null)
    {
        if (folder is null && IsStandalone)
            BeginStandaloneSession();
        else
            StartNewSession(folder ?? WorkingDirectory ?? _editorFolder);
    }

    /// <summary>
    /// Démarre une conversation hors projet : l'agent travaille dans un dossier propre à la conversation, créé par
    /// Cubane au premier message, et dans les dossiers qui lui sont associés ensuite.
    /// </summary>
    public void BeginStandaloneSession()
    {
        if (SelectedProvider is null)
            return;
        AttachSession(NewSession(SelectedProvider.Provider, ConversationFolders.CreateStandalone(_configDirectory, SelectedProvider.Provider.Id)));
    }

    [RelayCommand]
    private void NewStandaloneSession()
    {
        BeginStandaloneSession();
        SessionRequested?.Invoke();
    }

    /// <summary>Conversations enregistrées du même ensemble que celle indiquée : son projet, ou les conversations hors projet.</summary>
    private IReadOnlyList<AgentSessionRecord> SiblingSessions(AgentSessionRecord record) =>
        record.IsStandalone ? ListStandaloneSessions() : ListSessions(record.WorkingDirectory);

    /// <summary>Conversations hors projet enregistrées, de la plus récente à la plus ancienne.</summary>
    public IReadOnlyList<AgentSessionRecord> ListStandaloneSessions()
    {
        if (!_settings.AgentHistoryEnabled)
            return [];
        try
        {
            return _historyStore.ListStandalone();
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <summary>Crée une conversation indépendante, rattachée visuellement à son parent et enregistrée dès sa création.</summary>
    public async Task BeginChildSessionAsync(string parentId)
    {
        if (!_settings.AgentHistoryEnabled)
        {
            await _dialogs.ShowMessageAsync("Historique désactivé", "Activez l'historique dans les paramètres des agents pour conserver les conversations enfants.");
            return;
        }
        var parent = _live.TryGetValue(parentId, out var live) ? live.Record : _historyStore.Load(parentId);
        var provider = Providers.FirstOrDefault(p => p.Provider.Id == parent?.ProviderId);
        if (parent is null || provider is null)
        {
            await _dialogs.ShowMessageAsync("Session illisible", "La conversation parente n'a pas pu être chargée.");
            return;
        }
        var child = AgentSessionHierarchy.CreateChild(parent);
        try
        {
            await _historyStore.SaveAsync(child);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Création impossible", $"La conversation enfant n'a pas pu être enregistrée : {ex.Message}");
            return;
        }
        _loadingSession = true;
        try { SelectedProvider = provider; }
        finally { _loadingSession = false; }
        AttachSession(NewSession(provider.Provider, child));
        SessionRequested?.Invoke();
    }

    private AgentSession NewSession(IAgentProvider provider, AgentSessionRecord record) =>
        new(provider, record, _settings.AgentHistoryEnabled ? _historyStore : null, Activity, _settings.AgentTrackFileChanges) { Quota = Quota };

    // ───────────── Détection ─────────────

    public async Task InitializeAsync()
    {
        if (_settings.AgentHistoryEnabled)
        {
            try { _historyStore.Prune(Math.Max(0, _settings.AgentHistoryMaxSessions)); } catch (IOException) { }
        }
        StartRemote();
        await DetectAllAsync();
    }

    [RelayCommand]
    private async Task DetectAll()
    {
        await Task.WhenAll(Providers.Select(DetectAsync));
        UpdatePermissionModes();
        // Certains fournisseurs (Codex) annoncent leurs modèles à la détection.
        LoadModelChoices();
        NotifyState();
    }

    private Task DetectAllAsync() => DetectAllCommand.ExecuteAsync(null);

    /// <summary>
    /// Relit les réglages d'agents après la fenêtre « Paramètres des agents » (modèle, outils, mode, fournisseur par défaut,
    /// chemins d'exécutables) puis relance la détection. Le fournisseur n'est pas changé pendant un tour en cours.
    /// </summary>
    public async Task ReloadSettingsAsync()
    {
        ModelSelector.SetValue(SelectedProvider is null ? null : StoredModel(SelectedProvider.Provider.Id));
        AllowedTools = _settings.AgentAllowedTools;
        if (!IsBusy && Providers.FirstOrDefault(p => p.Provider.Id == _settings.AgentProviderId) is { } provider && provider != SelectedProvider)
            SelectedProvider = provider;
        await DetectAllAsync();
    }

    private static async Task DetectAsync(ProviderItemViewModel item)
    {
        item.IsDetecting = true;
        try
        {
            item.Detection = await item.Provider.DetectAsync();
        }
        catch (Exception ex)
        {
            item.Detection = new ProviderDetection { Installed = true, Error = $"Détection impossible : {ex.Message}" };
        }
        finally
        {
            item.IsDetecting = false;
        }
    }

    partial void OnSelectedProviderChanged(ProviderItemViewModel? value)
    {
        if (value is not null)
        {
            _settings.AgentProviderId = value.Provider.Id;
            _saveSettings();
        }
        UpdatePermissionModes();
        LoadModelChoices();
        RefreshInstructionShortcuts();
        OnPropertyChanged(nameof(SupportsAllowedTools));
        if (!_loadingSession && CurrentSession is not null && CurrentSession.Provider.Id != value?.Provider.Id)
            BeginNewSession();
        NotifyState();
    }

    private void UpdatePermissionModes()
    {
        PermissionModes.Clear();
        foreach (var mode in SelectedProvider?.Detection?.PermissionModes ?? [])
            PermissionModes.Add(mode);
        var stored = SelectedProvider is null ? null : StoredPermissionMode(SelectedProvider.Provider.Id);
        SelectedPermissionMode = PermissionModes.FirstOrDefault(m => m.Id == stored) ?? PermissionModes.FirstOrDefault();
    }

    partial void OnSelectedPermissionModeChanged(PermissionModeInfo? value)
    {
        if (value is not null && SelectedProvider is { } provider && value.Id != StoredPermissionMode(provider.Provider.Id))
        {
            SetStoredPermissionMode(provider.Provider.Id, value.Id);
            _dangerousModeConfirmed = false;
            _saveSettings();
        }
        OnPropertyChanged(nameof(PermissionDescription));
    }

    private void OnModelSelected()
    {
        if (SelectedProvider is not { } provider || !provider.Provider.Capabilities.HasFlag(AgentCapabilities.ModelSelection))
            return;
        SetStoredModel(provider.Provider.Id, ModelSelector.Value);
        _saveSettings();
        OnPropertyChanged(nameof(Model));
        OnPropertyChanged(nameof(ModelToolTip));
    }

    /// <summary>La liste d'outils autorisés n'a de sens que pour un fournisseur qui la prend en charge (Claude Code).</summary>
    public bool SupportsAllowedTools => SelectedProvider?.Provider.Capabilities.HasFlag(AgentCapabilities.ToolAllowList) == true;

    /// <summary>Recharge la liste des modèles du fournisseur choisi (liste annoncée à la détection pour Codex).</summary>
    private void LoadModelChoices()
    {
        var item = SelectedProvider;
        ModelSelector.Load(item is null ? [] : AgentModelCatalog.For(item.Provider, item.Detection), item is null ? null : StoredModel(item.Provider.Id));
        OnPropertyChanged(nameof(Model));
        OnPropertyChanged(nameof(ModelToolTip));
    }

    // Claude Code lit encore les propriétés « à plat » (miroir) ; les autres fournisseurs, leur entrée dans AgentProviders.
    private static bool IsClaude(string providerId) => providerId == AgentSettingsRules.ClaudeCodeId;

    private string? StoredModel(string providerId) =>
        IsClaude(providerId) ? _settings.AgentModel : AgentSettingsRules.GetOrCreate(_settings, providerId).Model;

    private void SetStoredModel(string providerId, string? model)
    {
        if (IsClaude(providerId))
            _settings.AgentModel = model;
        else
            AgentSettingsRules.GetOrCreate(_settings, providerId).Model = model;
    }

    private string? StoredPermissionMode(string providerId) =>
        IsClaude(providerId) ? _settings.AgentPermissionMode : AgentSettingsRules.GetOrCreate(_settings, providerId).PermissionMode;

    private void SetStoredPermissionMode(string providerId, string mode)
    {
        if (IsClaude(providerId))
            _settings.AgentPermissionMode = mode;
        else
            AgentSettingsRules.GetOrCreate(_settings, providerId).PermissionMode = AgentSettingsRules.SanitizePermissionMode(mode);
    }

    partial void OnAllowedToolsChanged(string? value)
    {
        _settings.AgentAllowedTools = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        _saveSettings();
    }

    [RelayCommand]
    private async Task Login()
    {
        if (SelectedProvider?.Detection is not { } detection || SelectedProvider.Provider.GetLoginCommand(detection) is not { } command)
            return;
        var ok = await _dialogs.ConfirmAsync("Connexion",
            $"Cubane va ouvrir un terminal et lancer la connexion officielle de {SelectedProvider.Provider.DisplayName} :\n\n" +
            $"{command.Executable} {string.Join(' ', command.Arguments)}\n\n" +
            "Suivez les instructions dans ce terminal (navigateur, choix du compte). Cubane ne voit ni ne conserve vos identifiants. " +
            "Revenez ensuite ici et cliquez sur « Vérifier ».", "Ouvrir le terminal");
        if (!ok)
            return;
        var error = ExternalTerminal.Launch(command.Executable, command.Arguments,
            WorkingDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $"Connexion {SelectedProvider.Provider.DisplayName}");
        if (error is not null)
            await _dialogs.ShowMessageAsync("Terminal externe indisponible", error);
    }

    // ───────────── Sessions ─────────────

    /// <summary>
    /// Appelé quand le dossier ouvert dans l'éditeur change. Le panneau passe à une nouvelle session de ce dossier ;
    /// les tours en cours dans d'autres sessions continuent en arrière-plan.
    /// </summary>
    public void SetWorkingDirectory(string? folder)
    {
        _editorFolder = folder;
        if (folder is null && CurrentSession is { } current && (current.IsBusy || current.Record.Events.Count > 0 || current.Record.IsStandalone))
            return; // on garde la conversation affichée
        // Sans projet, la conversation proposée est hors projet : aucun dossier n'est exigé pour discuter avec un agent.
        if (folder is null)
            BeginStandaloneSession();
        else
            StartNewSession(folder);
    }

    partial void OnWorkingDirectoryChanged(string? value)
    {
        RefreshInstructionShortcuts();
        RefreshSessionList();
        OnPropertyChanged(nameof(ProjectName));
        NotifyState();
    }

    private int _sessionListVersion;
    private async void RefreshSessionList()
    {
        var version = ++_sessionListVersion;
        var folder = WorkingDirectory;
        var standalone = IsStandalone;
        if (folder is null || !_settings.AgentHistoryEnabled) { Sessions.Clear(); return; }
        var headers = await ListSessionHeadersAsync();
        if (version != _sessionListVersion) return;
        _loadingSession = true;
        try
        {
            Sessions.Clear();
            foreach (var r in headers.Where(r => standalone ? r.IsStandalone
                         : !r.IsStandalone && ConversationFolders.PathEquals(r.WorkingDirectory, folder)))
                Sessions.Add(new AgentSessionItem(r.Id, r.Title, r.ProviderId, r.Updated));
            SelectedSessionItem = Sessions.FirstOrDefault(s => s.Id == CurrentSessionId);
        }
        finally { _loadingSession = false; }
        SessionsChanged?.Invoke();
    }

    [RelayCommand]
    private void NewSession() => BeginNewSession();

    private void StartNewSession(string? folder)
    {
        AttachSession(folder is null || SelectedProvider is null
            ? null
            : NewSession(SelectedProvider.Provider, new AgentSessionRecord { ProviderId = SelectedProvider.Provider.Id, WorkingDirectory = folder }));
    }

    partial void OnSelectedSessionItemChanged(AgentSessionItem? value)
    {
        if (_loadingSession || value is null || value.Id == CurrentSession?.Record.Id)
            return;
        OpenSession(value.Id);
    }

    [RelayCommand]
    private async Task DeleteSession()
    {
        if (CurrentSessionId is { } id)
            await DeleteSessionAsync(id);
    }

    [RelayCommand]
    private async Task RenameSession()
    {
        if (CurrentSessionId is { } id)
            await RenameSessionAsync(id);
    }

    /// <summary>Demande d'export de la conversation affichée (traitée par la fenêtre principale).</summary>
    public event Action<string>? ExportRequested;

    [RelayCommand]
    private void ExportSession()
    {
        if (CurrentSession?.Record is { Events.Count: > 0 } record)
            ExportRequested?.Invoke(record.Id);
    }

    private AgentSessionRecord? FindRecord(string id) => _live.TryGetValue(id, out var live) ? live.Record : _historyStore.Load(id);

    /// <summary>Un tour en cours empêche l'action : propose de l'arrêter (l'action sera à relancer une fois le tour terminé).</summary>
    private async Task<bool> RefuseWhileRunningAsync(IReadOnlyList<AgentSessionRecord> running, string action)
    {
        if (running.Count == 0)
            return false;
        if (running.Any(r => _live.TryGetValue(r.Id, out var session) && session.IsRetained))
        {
            await _dialogs.ShowMessageAsync("Conversation ouverte", $"Fermez les vues Modifications et Vérifications des conversations concernées avant de {action}. Leurs résultats restent liés à leur conversation d’origine.");
            return true;
        }
        var names = string.Join("\n", running.Select(r => $"• {r.Title}"));
        var message = running.Count == 1
            ? $"« {running[0].Title} » est en cours d'exécution. Arrêtez le tour avant de {action}."
            : $"Ces conversations sont en cours d'exécution :\n{names}\n\nArrêtez leurs tours avant de {action}.";
        if (await _dialogs.ChooseAsync("Conversation en cours", message, "Arrêter le tour", "Annuler") == 0)
            foreach (var r in running)
                if (_live.TryGetValue(r.Id, out var s))
                    StopSession(s);
        return true;
    }

    /// <summary>
    /// Renomme une conversation (ouverte ou non) sans changer sa date d'activité. Possible pendant un tour : une session
    /// en cours est en mémoire, son enregistrement est modifié directement et l'enregistrement de fin de tour garde le titre.
    /// </summary>
    public async Task RenameSessionAsync(string id)
    {
        if (!_settings.AgentHistoryEnabled || FindRecord(id) is not { } record)
        {
            await _dialogs.ShowMessageAsync("Renommer", "Cette conversation n'est pas dans l'historique.");
            return;
        }
        var title = await _dialogs.PromptAsync("Renommer la conversation", "Nouveau titre :", record.Title, AgentSessionOperations.ValidateTitle);
        // La session a pu être chargée (ou libérée) pendant la saisie : on renomme l'enregistrement en mémoire s'il existe.
        var loaded = _live.TryGetValue(id, out var live) ? live.Record : null;
        if (title is null || AgentSessionOperations.NormalizeTitle(title) == (loaded ?? record).Title)
            return;
        try
        {
            await AgentSessionOperations.RenameAsync(_historyStore, id, title, loaded);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Renommage impossible", $"Le titre n'a pas pu être enregistré : {ex.Message}");
            return;
        }
        ScheduleWorkRefresh(); // titre affiché dans « Activité des agents »
        RefreshSessionList();
        UpdateParentConversationLabel();
        OnPropertyChanged(nameof(SessionHeader));
        SessionsChanged?.Invoke();
    }

    /// <summary>
    /// Supprime une conversation de l'historique après confirmation. Si elle a des enfants, l'utilisateur choisit de les
    /// conserver (ils deviennent des conversations principales) ou de les supprimer avec elle. Refusé pendant un tour.
    /// </summary>
    public async Task DeleteSessionAsync(string id)
    {
        var record = FindRecord(id);
        if (record is null)
        {
            await _dialogs.ShowMessageAsync("Supprimer", "Cette conversation n'est plus dans l'historique.");
            return;
        }
        var sessions = SiblingSessions(record).ToList();
        if (sessions.All(s => s.Id != id))
            sessions.Add(record);
        var plan = AgentSessionOperations.PlanDeletion(sessions, id, includeDescendants: false, IsSessionProtected);
        if (await RefuseWhileRunningAsync(plan.Running, "la supprimer"))
            return;

        var cliNote = "La conversation conservée par la CLI elle-même n'est pas supprimée. Cette action est irréversible.";
        if (record.IsStandalone && Directory.Exists(record.WorkingDirectory))
            cliNote = $"Le dossier de travail de la conversation est conservé, avec les fichiers que l'agent y a créés :\n{record.WorkingDirectory}\n{cliNote}";
        var withChildren = false;
        if (plan.Descendants.Count == 0)
        {
            if (!await _dialogs.ConfirmAsync("Supprimer la conversation",
                    $"Supprimer « {record.Title} » de l'historique de Cubane ?\n{cliNote}", "Supprimer", destructive: true))
                return;
        }
        else
        {
            var count = plan.Descendants.Count;
            var children = count == 1 ? "1 conversation enfant" : $"{count} conversations enfants";
            var choice = await _dialogs.ChooseAsync("Supprimer la conversation",
                $"« {record.Title} » a {children}.\n\n" +
                "• Supprimer seulement celle-ci : ses enfants sont conservés et deviennent des conversations principales.\n" +
                $"• Supprimer avec ses enfants : les {count + 1} conversations sont supprimées.\n\n{cliNote}",
                "Annuler", "Supprimer seulement celle-ci", "Supprimer avec ses enfants");
            if (choice <= 0)
                return;
            withChildren = choice == 2;
        }
        // Contrôle refait après la confirmation : un tour a pu démarrer entre-temps, y compris dans un enfant.
        plan = AgentSessionOperations.PlanDeletion(sessions, id, withChildren, IsSessionProtected);
        if (await RefuseWhileRunningAsync(plan.Running, withChildren ? "les supprimer" : "la supprimer"))
            return;
        try
        {
            AgentSessionOperations.Delete(_historyStore, plan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Suppression impossible", $"L'historique n'a pas pu être modifié : {ex.Message}");
            RefreshSessionList();
            SessionsChanged?.Invoke();
            return;
        }
        FinishSessionDeletion(plan.ToDelete);
    }

    public async Task<IReadOnlyCollection<string>> DeleteSelectedSessionsAsync(IReadOnlyCollection<string> ids)
    {
        if (ids.Count == 0)
            return [];

        IReadOnlyList<AgentSessionRecord> ProtectedSessions() =>
            ids.Where(IsSessionProtected).Select(id => _live[id].Record).ToList();

        if (await RefuseWhileRunningAsync(ProtectedSessions(), "supprimer la sélection"))
            return [];

        var target = ids.Count == 1 ? "la conversation sélectionnée" : $"les {ids.Count} conversations sélectionnées";
        if (!await _dialogs.ConfirmAsync("Supprimer la sélection",
                $"Supprimer {target} de l’historique de Cubane ? Cette action est irréversible.\n\n" +
                "Les conversations non cochées, les dossiers de travail et les historiques des CLI sont conservés.",
                "Supprimer", destructive: true))
            return [];

        if (await RefuseWhileRunningAsync(ProtectedSessions(), "supprimer la sélection"))
            return [];

        var deleted = new List<string>();
        var failures = 0;
        foreach (var id in ids)
        {
            try
            {
                _historyStore.Delete(id);
                deleted.Add(id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures++;
            }
        }

        FinishSessionDeletion(deleted);
        if (failures > 0)
            await _dialogs.ShowMessageAsync("Suppression incomplète",
                $"Conversations supprimées : {deleted.Count}. Erreurs d’accès à l’historique : {failures}.");
        return deleted;
    }

    private void FinishSessionDeletion(IReadOnlyCollection<string> ids)
    {
        var showsDeleted = CurrentSession is { } current && ids.Contains(current.Record.Id);
        foreach (var deleted in ids)
        {
            if (CurrentSession?.Record.Id != deleted)
                _live.Remove(deleted);
            _drafts.Remove(deleted);
            DiscardDraftImages(deleted);
        }
        if (showsDeleted)
        {
            var folder = CurrentSession!.Record.WorkingDirectory;
            var standalone = CurrentSession.Record.IsStandalone;
            _live.Remove(CurrentSession.Record.Id);
            CurrentSession.EventAdded -= OnEventAdded;
            CurrentSession = null; // le brouillon de la conversation supprimée n'est pas conservé
            if (standalone)
                BeginStandaloneSession();
            else
                StartNewSession(folder);
        }
        RefreshSessionList();
        UpdateParentConversationLabel();
        SessionsChanged?.Invoke();
    }

    /// <summary>Le nom affiché d'un projet a changé : met à jour l'en-tête de la conversation.</summary>
    public void NotifyProjectNamesChanged() => RefreshFolders();

    /// <summary>
    /// Supprime un projet de Cubane avec toutes ses conversations (enfants compris), après confirmation. Le dossier du
    /// projet et ses fichiers ne sont pas touchés. Refusé pendant un tour dans l'une de ses conversations.
    /// <paramref name="beforeDelete"/> s'exécute après la confirmation (fermeture du dossier ouvert, par exemple) ;
    /// s'il renvoie faux, rien n'est supprimé. Renvoie vrai si le projet a été supprimé.
    /// </summary>
    public async Task<bool> DeleteProjectAsync(string folder, Func<Task<bool>>? beforeDelete = null)
    {
        var name = ProjectDisplayName(folder);
        AgentProjectDeletionPlan Plan() => AgentSessionOperations.PlanProjectDeletion(
            [.. ListSessions(folder), .. _live.Values.Select(s => s.Record)], folder, IsSessionProtected);
        var plan = Plan();
        if (await RefuseWhileRunningAsync(plan.Running, "supprimer le projet"))
            return false;

        var conversations = ListSessions(folder).Count switch
        {
            0 => "Ce projet n'a aucune conversation enregistrée.",
            1 => "Sa conversation est supprimée de l'historique de Cubane.",
            var n => $"Ses {n} conversations (enfants compris) sont supprimées de l'historique de Cubane.",
        };
        if (!await _dialogs.ConfirmAsync("Supprimer le projet",
                $"Supprimer le projet « {name} » de Cubane ?\n\n{conversations}\n\n" +
                $"Le dossier et ses fichiers sont conservés :\n{folder}\n" +
                "Les conversations conservées par les CLI elles-mêmes ne sont pas supprimées. Cette action est irréversible.",
                "Supprimer", destructive: true))
            return false;

        // Contrôle refait après la confirmation : un tour a pu démarrer entre-temps.
        plan = Plan();
        if (await RefuseWhileRunningAsync(plan.Running, "supprimer le projet"))
            return false;
        if (beforeDelete is not null && !await beforeDelete())
            return false;
        try
        {
            AgentSessionOperations.DeleteProject(_historyStore, plan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await _dialogs.ShowMessageAsync("Suppression impossible", $"L'historique n'a pas pu être modifié : {ex.Message}");
            RefreshSessionList();
            SessionsChanged?.Invoke();
            return false;
        }

        var showsDeleted = CurrentSession is { } current && plan.Sessions.Any(s => s.Id == current.Record.Id);
        foreach (var deleted in plan.Sessions)
        {
            if (CurrentSession?.Record.Id != deleted.Id)
                _live.Remove(deleted.Id);
            _drafts.Remove(deleted.Id);
            DiscardDraftImages(deleted.Id);
        }
        if (string.Equals(_editorFolder, folder, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            _editorFolder = null;
        if (showsDeleted)
        {
            _live.Remove(CurrentSession!.Record.Id);
            CurrentSession.EventAdded -= OnEventAdded;
            CurrentSession = null; // le brouillon d'une conversation supprimée n'est pas conservé
            BeginStandaloneSession();
        }
        RefreshSessionList();
        UpdateParentConversationLabel();
        SessionsChanged?.Invoke();
        return true;
    }

    private int _parentLabelVersion;
    private async void UpdateParentConversationLabel()
    {
        var version = ++_parentLabelVersion;
        var parentId = CurrentSession?.Record.ParentSessionId;
        string? title = null;
        if (parentId is not null)
        {
            // Le titre du parent ne nécessite jamais de charger deux fois son historique complet.
            title = _live.TryGetValue(parentId, out var parent) ? parent.Record.Title
                : (await ListSessionHeadersAsync()).FirstOrDefault(r => r.Id == parentId)?.Title;
        }
        if (version != _parentLabelVersion) return;
        ParentConversationTitle = title;
        ParentConversationLabel = parentId is null ? null : title is not null
            ? $"Conversation enfant de « {title} » · Contexte indépendant"
            : "Conversation parente indisponible · Contexte indépendant";
        OnPropertyChanged(nameof(ParentConversationTitle));
        OnPropertyChanged(nameof(ParentConversationLabel));
        OnPropertyChanged(nameof(HasParentConversation));
    }

    /// <summary>Garde une session en mémoire et suit son activité, qu'elle soit affichée ou non.</summary>
    private void TrackSession(AgentSession session)
    {
        if (!_live.TryAdd(session.Record.Id, session))
            return;
        session.RetentionReleased += () => ForgetIfIdle(session);
        session.BusyChanged += () => OnSessionBusyChanged(session);
        session.QueueChanged += () =>
        {
            if (session == CurrentSession)
                RefreshQueuedMessages();
        };
        session.Saved += () => OnSessionSaved(session);
        session.EventAdded += e =>
        {
            if (e is UsageLimitEvent limit)
            {
                UsageLimitReported?.Invoke(session.Provider.Id, limit);
                return;
            }
            if (e is not AssistantTextDeltaEvent and not AssistantTextEvent and not ThinkingEvent and not SubAgentDeltaEvent and not SubAgentTextEvent)
                ScheduleWorkRefresh();
        };
    }

    private void AttachSession(AgentSession? session)
    {
        ReturnToParent();
        ++_sessionOpenVersion;
        var previous = CurrentSession;
        if (previous is not null)
        {
            previous.EventAdded -= OnEventAdded;
            _drafts[previous.Record.Id] = Prompt;
            _draftFiles[previous.Record.Id] = PendingFiles.ToList();
            if (PendingImages.Count > 0)
                _draftImages[previous.Record.Id] = PendingImages.Select(i => i.Path).ToList();
            else
                _draftImages.Remove(previous.Record.Id);
            ForgetIfIdle(previous, keepCurrent: false);
        }
        if (session is not null)
            TrackSession(session);

        _loadingSession = true;
        try
        {
            CurrentSession = session;
            WorkingDirectory = session?.Record.WorkingDirectory;
            SelectedSessionItem = Sessions.FirstOrDefault(s => s.Id == session?.Record.Id);
            Prompt = session is not null && _drafts.Remove(session.Record.Id, out var draft) ? draft : string.Empty;
            SetPendingFiles(session is not null && _draftFiles.Remove(session.Record.Id, out var draftFiles) ? draftFiles : []);
            SetPendingImages(session is not null && _draftImages.Remove(session.Record.Id, out var draftImages) ? draftImages : []);
            RefreshQueuedMessages();
        }
        finally
        {
            _loadingSession = false;
        }

        using var messageBatch = _messages.DeferChanges();
        Messages.Clear();
        _toolMessages.Clear();
        _activity = null;
        _plan.Reset();
        EndStream();
        if (session is not null)
        {
            var verifications = TurnVerification.ResultsByTurn(session.Record);
            for (int i = 0; i < session.Record.Events.Count; i++)
                AppendEvent(session.Record.Events[i], i);
            foreach (var message in Messages)
            {
                if (!message.IsActivity) continue;
                message.FlushCodeRows();
                if (message.TurnId is { } key && verifications.TryGetValue(key, out var results))
                    message.SetVerifications(results);
            }
            // Réponse en cours de rédaction dans une session qu'on rouvre : ce qui est déjà reçu s'affiche aussitôt.
            if (session.PartialText is { Length: > 0 } partial)
                AppendEvent(new AssistantTextDeltaEvent(partial));
            session.EventAdded += OnEventAdded;
        }
        RefreshFolders();
        OnBusyChanged();
        UpdateParentConversationLabel();
        OnPropertyChanged(nameof(SessionHeader));
        OnPropertyChanged(nameof(HasNoMessages));
        RefreshWork();
        messageBatch.Dispose();
        MessagesAppended?.Invoke(true);
        SessionsChanged?.Invoke();
    }

    // ───────────── Raccourcis vers les fichiers d'instructions (CLAUDE.md, AGENTS.md…) ─────────────

    /// <summary>Fichiers d'instructions du dossier de travail pour l'agent choisi, en haut à droite de la saisie.</summary>
    public ObservableCollection<InstructionShortcutViewModel> InstructionShortcuts { get; } = [];
    public bool HasInstructionShortcuts => InstructionShortcuts.Count > 0;

    /// <summary>Ouvre un fichier dans l'éditeur de code (fourni par la fenêtre principale).</summary>
    public Func<string, Task>? OpenFileInEditor { get; set; }

    private void RefreshInstructionShortcuts()
    {
        var providerId = SelectedProvider?.Provider.Id;
        var shortcuts = providerId is null ? []
            : Cubane.Core.Agents.Configuration.AgentConfigurationCatalog.InstructionShortcuts(providerId, WorkingDirectory, File.Exists);
        if (shortcuts.Select(s => (s.Path, s.Exists)).SequenceEqual(InstructionShortcuts.Select(s => (s.Shortcut.Path, s.Shortcut.Exists))))
            return;
        InstructionShortcuts.Clear();
        foreach (var shortcut in shortcuts)
            InstructionShortcuts.Add(new InstructionShortcutViewModel(shortcut));
        OnPropertyChanged(nameof(HasInstructionShortcuts));
    }

    [RelayCommand]
    private async Task OpenInstructionShortcut(InstructionShortcutViewModel? item)
    {
        if (item is null || OpenFileInEditor is null) return;
        var path = item.Shortcut.Path;
        if (!File.Exists(path))
        {
            var folder = Path.GetDirectoryName(path) ?? string.Empty;
            if (!await _dialogs.ConfirmAsync($"Créer {item.Name}",
                    string.Join(Environment.NewLine, $"{item.Name} n'existe pas encore dans ce dossier :", folder, string.Empty,
                        item.Shortcut.File.Purpose, string.Empty) + Environment.NewLine +
                    "Cubane va créer le fichier avec un modèle à compléter, puis l'ouvrir dans l'éditeur.", "Créer"))
                return;
            try
            {
                Directory.CreateDirectory(folder);
                // CreateNew : jamais d'écrasement, même si le fichier vient d'apparaître.
                await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                await using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false));
                await writer.WriteAsync(item.Shortcut.File.Template);
            }
            catch (IOException) when (File.Exists(path)) { /* créé entre-temps : on ouvre celui-là */ }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                await _dialogs.ShowMessageAsync($"Créer {item.Name}", $"Impossible de créer le fichier : {e.Message}");
                return;
            }
            RefreshInstructionShortcuts();
        }
        await OpenFileInEditor(path);
    }

    // ───────────── Suivi des sous-agents, tâches et commandes en arrière-plan ─────────────

    /// <summary>Travaux lancés par l'agent dans la session affichée (volet au-dessus de la saisie).</summary>
    public AgentWorkViewModel Work { get; } = new();

    /// <summary>Volet « Agents » à droite de la fenêtre : agents qui travaillent en même temps (sessions et sous-agents).</summary>
    public AgentRosterViewModel Roster { get; } = new();

    /// <summary>Sessions chargées dont un tour tourne ou qui ont lancé des travaux (vue « Activité des agents »).</summary>
    public ObservableCollection<SessionWorkViewModel> WorkSessions { get; } = [];
    public bool HasNoWorkSessions => WorkSessions.Count == 0;

    /// <summary>Nombre de sous-agents en cours dans toutes les sessions.</summary>
    public int RunningSubAgents => WorkSessions.Sum(s => s.Work.Snapshot.RunningSubAgents);

    private bool _workRefreshPosted;
    private Avalonia.Threading.DispatcherTimer? _workTimer;

    /// <summary>Les événements arrivent par rafales : le suivi n'est recalculé qu'une fois par passage du répartiteur.</summary>
    private void ScheduleWorkRefresh()
    {
        if (_workRefreshPosted)
            return;
        _workRefreshPosted = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(RefreshWork, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void RefreshWork()
    {
        _workRefreshPosted = false;
        var current = CurrentSession;
        Work.Update(current is null ? AgentWorkSnapshot.Empty : AgentWork.Build(current.Record.Events, current.IsBusy));

        var shown = new List<SessionWorkViewModel>();
        foreach (var session in _live.Values)
        {
            var snapshot = session == current ? Work.Snapshot : AgentWork.Build(session.Record.Events, session.IsBusy);
            if (!session.IsBusy && snapshot.IsEmpty)
                continue;
            var item = WorkSessions.FirstOrDefault(w => w.SessionId == session.Record.Id) ?? new SessionWorkViewModel(session.Record.Id);
            item.Title = session.Record.Title;
            item.ProjectName = ContextName(session.Record);
            item.IsRunning = session.IsBusy;
            item.IsCurrent = session == current;
            item.Work.Update(snapshot);
            shown.Add(item);
        }
        // Tours en cours d'abord, puis la session affichée ; ordre stable sinon.
        shown = shown.OrderByDescending(s => s.IsRunning).ThenByDescending(s => s.IsCurrent).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            var at = WorkSessions.IndexOf(shown[i]);
            if (at < 0)
                WorkSessions.Insert(i, shown[i]);
            else if (at != i)
                WorkSessions.Move(at, i);
        }
        while (WorkSessions.Count > shown.Count)
            WorkSessions.RemoveAt(WorkSessions.Count - 1);
        Roster.OpenSession ??= id => OpenSession(id);
        Roster.OpenSubAgent ??= OpenSubAgentThread;
        Roster.Update(_live.Values
            .Select(session =>
            {
                var snapshot = session == current ? Work.Snapshot : WorkSessions.FirstOrDefault(w => w.SessionId == session.Record.Id)?.Work.Snapshot ?? AgentWorkSnapshot.Empty;
                var (prompt, actions) = session.IsBusy ? AgentWork.CurrentTurn(session.Record.Events) : (null, []);
                return new AgentRosterViewModel.Source(session.Record.Id, session.Record.Title, ContextName(session.Record),
                    session.Provider.DisplayName, Cubane.Core.Settings.AgentSettingsRules.LabelColorOf(_settings, session.Provider.Id),
                    session.IsBusy, snapshot, prompt, actions);
            })
            .Where(s => s.IsRunning || s.Work.RunningSubAgents > 0)
            .OrderByDescending(s => s.SessionId == current?.Record.Id)
            .ToList());
        OnPropertyChanged(nameof(HasNoWorkSessions));
        RefreshSubAgentComposer();
        OnPropertyChanged(nameof(RunningSubAgents));
        OnPropertyChanged(nameof(RunningText));

        // Les durées avancent tant qu'un sous-agent ou une commande tourne.
        var ticking = WorkSessions.Any(s => s.Work.Snapshot.RunningSubAgents > 0);
        if (ticking)
        {
            _workTimer ??= new Avalonia.Threading.DispatcherTimer(TimeSpan.FromSeconds(1), Avalonia.Threading.DispatcherPriority.Background, (_, _) =>
            {
                var now = DateTimeOffset.Now;
                Work.Tick(now);
                foreach (var s in WorkSessions)
                    if (s.Work != Work)
                        s.Work.Tick(now);
            });
            _workTimer.Start();
        }
        else
            _workTimer?.Stop();
    }

    /// <summary>Affiche une session depuis la vue « Activité des agents ».</summary>
    [RelayCommand]
    private void OpenWorkSession(SessionWorkViewModel? item)
    {
        if (item is null)
            return;
        OpenSession(item.SessionId);
        SessionRequested?.Invoke();
    }

    /// <summary>Libère une session qui n'est ni affichée ni en cours ; son brouillon non vide est conservé.</summary>
    private void ForgetIfIdle(AgentSession session, bool keepCurrent = true)
    {
        // Entre deux tours d'une file d'attente, la session n'est pas libérée.
        if (session.IsBusy || session.IsRetained || session.Queue.Count > 0 || (keepCurrent && session == CurrentSession))
            return;
        // Une session vide sans brouillon n'a rien à garder.
        if (_drafts.TryGetValue(session.Record.Id, out var draft) && string.IsNullOrWhiteSpace(draft))
            _drafts.Remove(session.Record.Id);
        if (session.Record.Events.Count > 0 || !_drafts.ContainsKey(session.Record.Id))
            _live.Remove(session.Record.Id);
    }

    private bool IsSessionProtected(string id) => IsSessionRunning(id) || _live.TryGetValue(id, out var session) && session.IsRetained;

    private void OnSessionSaved(AgentSession session)
    {
        // Une session apparaît dans les listes dès son premier enregistrement (début du premier tour).
        if (session == CurrentSession)
        {
            RefreshSessionList();
            _loadingSession = true;
            try
            {
                SelectedSessionItem = Sessions.FirstOrDefault(s => s.Id == session.Record.Id);
            }
            finally
            {
                _loadingSession = false;
            }
            OnPropertyChanged(nameof(SessionHeader));
        }
        SessionsChanged?.Invoke();
    }

    private void OnSessionBusyChanged(AgentSession session)
    {
        if (session == CurrentSession)
            OnBusyChanged();
        if (!session.IsBusy)
        {
            TurnFinished?.Invoke(session);
            ForgetIfIdle(session);
        }
        ScheduleWorkRefresh();
        OnPropertyChanged(nameof(RunningCount));
        OnPropertyChanged(nameof(HasRunning));
        OnPropertyChanged(nameof(RunningText));
        SessionsChanged?.Invoke();
    }

    private void OnEventAdded(AgentEvent e)
    {
        if (e is UserPromptEvent) ReturnToParent();
        AppendEvent(e);
        if (_childThread is not null)
        {
            if (_childThread.Project(e) is { } child)
            {
                AppendChildMessage(child);
                MessagesAppended?.Invoke(false);
            }
            return;
        }
        if (e is SubAgentDeltaEvent or SubAgentTextEvent or SubAgentInputEvent or SubAgentRunEvent) return;
        // Le volet « En réflexion… » naît avec la demande, après le passage de la session à l'état occupé.
        if (e is UserPromptEvent)
            UpdateActivityTimer();
        OnPropertyChanged(nameof(HasNoMessages));
        // Une demande envoyée par l'utilisateur ramène toujours en bas ; le reste ne suit que s'il y était déjà.
        MessagesAppended?.Invoke(e is UserPromptEvent);
    }

    private void AppendEvent(AgentEvent e, int? historyIndex = null)
    {
        if (e is SubAgentDeltaEvent or SubAgentTextEvent or SubAgentInputEvent or SubAgentRunEvent) return;
        if (e is TurnVerificationEvent verified)
        {
            if (historyIndex.HasValue) return;
            var target = Messages.FirstOrDefault(m => m.IsActivity && m.TurnId == verified.TurnId);
            if (CurrentSession is not null) target?.SetVerifications(TurnVerification.Results(CurrentSession.Record, verified.TurnId));
            return;
        }
        if (!historyIndex.HasValue && e is ToolResultEvent && _activity?.TurnId is { } verificationTurn && CurrentSession is not null)
            _activity.SetVerifications(TurnVerification.Results(CurrentSession.Record, verificationTurn));
        _activity?.ApplyCodeActivity(e, deferRows: historyIndex.HasValue);
        if (e is WorkspaceObservedEvent or ConcurrentFileEvent or CodeActionProgressEvent)
            return; // Ne pas interrompre la réponse textuelle progressive pour un constat local.
        // État des limites d'usage : suivi par la jauge, pas affiché dans le fil (et sans interrompre une réponse en cours).
        if (e is UsageLimitEvent)
            return;
        if (e is AssistantTextDeltaEvent delta)
        {
            AppendDelta(delta.Text);
            return;
        }
        if (e is AssistantTextEvent full && _streaming is not null)
        {
            // Le texte complet de la CLI remplace les morceaux affichés pendant la rédaction.
            var target = _streaming;
            _streaming = null;
            _pendingBody = null;
            target.Body = _stream.Complete(full.Text);
            return;
        }
        if (e is not (ToolCallEvent { ParentToolUseId: not null } or ToolResultEvent { ParentToolUseId: not null }))
            EndStream();
        // Plan de l'agent (liste de tâches) : affiché sous l'activité du tour où il est écrit ou mis à jour.
        if (_plan.Apply(e) && _activity is not null)
            _activity.SetPlan(_plan.Todos);
        if (e is ThinkingEvent thinking && _activity?.IsRunning == true)
            _activity.LatestThought = TurnActivity.ThinkingPreview(thinking.Text);
        if (e is ToolResultEvent result)
        {
            // Le résultat d'un outil s'affiche sous l'appel correspondant.
            if (_toolMessages.TryGetValue(result.ToolCallId, out var call))
            {
                call.Detail = result.Content;
                call.DetailIsError = result.IsError;
            }
            return;
        }
        var message = AgentMessageViewModel.From(e, CurrentSession?.Provider.DisplayName ?? "Agent");
        if (message is null)
            return;
        if (e is FilesChangedEvent) message.TurnId = _activity?.TurnId;
        if (message.Kind is AgentMessageKind.Tool or AgentMessageKind.Summary or AgentMessageKind.Error)
            message.Body = Relativize(message.Body);
        if (message.ToolCallId is { Length: > 0 } id)
            _toolMessages[id] = message;

        // Volet d'activité : ouvert au début du tour, juste sous la demande, et clos par la fin du tour.
        if (_activity?.IsRunning == true && TurnActivity.BelongsToActivity(e))
        {
            // Un texte suivi de travail (outil, réflexion) n'est pas la réponse finale : note de travail.
            if (Messages.Count > 0 && Messages[^1].IsAssistant && !Messages[^1].IsInterim && IsInCurrentTurn(Messages.Count - 1))
                Messages[^1].IsInterim = true;
            _activity.Children.Add(message);
            return;
        }
        // Textes successifs de l'agent sans travail entre eux : une seule réponse continue, sans en-têtes répétés.
        if (message.IsAssistant && Messages.Count > 0 && Messages[^1].IsAssistant && !Messages[^1].IsInterim)
        {
            Messages[^1].Body = ThreadText.JoinResponse(Messages[^1].Body, message.Body);
            return;
        }
        Messages.Add(message);
        if (e is UserPromptEvent)
        {
            _activity = AgentMessageViewModel.StartActivity(e.Time, CurrentSession?.Record.WorkingDirectory, CurrentSession?.Record.AllDirectories);
            if (CurrentSession is not null && e is UserPromptEvent prompt)
                _activity.TurnId = historyIndex is int index ? TurnVerification.KeyAt(prompt, index) : TurnVerification.Key(CurrentSession.Record, prompt);
            Messages.Add(_activity);
        }
        else if (_activity is not null && TurnActivity.FinalState(e) is { } state)
        {
            _activity.FinishActivity(state, e.Time, e is TurnCompletedEvent { DurationMs: > 0 } r ? TimeSpan.FromMilliseconds(r.DurationMs) : null);
            PromoteFinalAnswer();
        }
    }

    /// <summary>Vrai si le message d'indice donné suit le volet d'activité du tour affiché.</summary>
    private bool IsInCurrentTurn(int index)
    {
        // Recherche depuis la fin : le volet du tour est proche, même dans un long historique.
        for (var i = index - 1; i >= 0; i--)
            if (Messages[i].IsActivity) return ReferenceEquals(Messages[i], _activity);
        return false;
    }

    /// <summary>
    /// Fin de tour sans texte après le dernier travail : le dernier texte de l'agent redevient la réponse,
    /// pour qu'un tour ait toujours une réponse mise en avant quand l'agent a écrit quelque chose.
    /// </summary>
    private void PromoteFinalAnswer()
    {
        for (var i = Messages.Count - 1; i >= 0 && !Messages[i].IsActivity; i--)
        {
            if (!Messages[i].IsAssistant) continue;
            if (Messages[i].IsInterim) Messages[i].IsInterim = false;
            return;
        }
    }

    /// <summary>Réponse de l'agent en cours de rédaction (affichage progressif).</summary>
    private readonly ResponseStream _stream = new();
    private AgentMessageViewModel? _streaming;
    private string? _pendingBody;
    private bool _flushPosted;

    private void AppendDelta(string text)
    {
        if (_streaming is null)
        {
            // Suite d'une réponse déjà affichée dans ce tour, ou nouvelle réponse.
            if (Messages.Count > 0 && Messages[^1].IsAssistant && !Messages[^1].IsInterim)
                _streaming = Messages[^1];
            else
            {
                _streaming = AgentMessageViewModel.From(new AssistantTextEvent(string.Empty), CurrentSession?.Provider.DisplayName ?? "Agent");
                if (_streaming is null)
                    return;
                Messages.Add(_streaming);
            }
            _stream.Begin(_streaming.Body);
        }
        _pendingBody = _stream.Append(text);
        // Les morceaux arrivent par rafales : le rendu Markdown n'est refait qu'une fois par passage du répartiteur.
        if (_flushPosted)
            return;
        _flushPosted = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(FlushStream, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void FlushStream()
    {
        _flushPosted = false;
        if (_streaming is not null && _pendingBody is not null)
            _streaming.Body = _pendingBody;
        _pendingBody = null;
    }

    /// <summary>Fin de la rédaction (texte complet reçu, outil appelé, tour fini) : ce qui est affiché est conservé.</summary>
    private void EndStream()
    {
        if (_streaming is null)
            return;
        FlushStream();
        _streaming = null;
        _stream.End();
    }

    /// <summary>Volet d'activité du dernier tour affiché.</summary>
    private AgentMessageViewModel? _activity;
    private Avalonia.Threading.DispatcherTimer? _activityTimer;

    /// <summary>Liste d'étapes de l'agent dans la session affichée, suivie au fil des événements.</summary>
    private readonly AgentPlanTracker _plan = new();

    /// <summary>Fait avancer la durée « En réflexion… » tant que le tour affiché est en cours.</summary>
    private void UpdateActivityTimer()
    {
        if (IsBusy && _activity?.IsRunning == true)
        {
            _activityTimer ??= new Avalonia.Threading.DispatcherTimer(TimeSpan.FromSeconds(1), Avalonia.Threading.DispatcherPriority.Background,
                (_, _) => _activity?.Tick(DateTimeOffset.Now));
            _activity.Tick(DateTimeOffset.Now);
            _activityTimer.Start();
            return;
        }
        _activityTimer?.Stop();
        // Tour arrêté sans événement de fin (processus interrompu, historique d'un tour inachevé).
        if (!IsBusy && _activity?.IsRunning == true)
        {
            var last = CurrentSession?.Record.Events.LastOrDefault()?.Time ?? DateTimeOffset.Now;
            _activity.FinishActivity(TurnActivityState.Interrupted, last);
        }
    }

    /// <summary>Raccourcit les chemins absolus du dossier de travail en chemins relatifs, plus lisibles.</summary>
    private string Relativize(string text)
    {
        var root = CurrentSession?.Record.WorkingDirectory;
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(text))
            return text;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = Path.TrimEndingDirectorySeparator(root);
        text = text.Replace(prefix + Path.DirectorySeparatorChar, string.Empty, comparison);
        if (OperatingSystem.IsWindows())
            text = text.Replace(prefix.Replace(Path.DirectorySeparatorChar, '/') + "/", string.Empty, comparison);
        return text;
    }

    private void OnBusyChanged()
    {
        IsBusy = CurrentSession?.IsBusy == true;
        if (!IsBusy) RefreshInstructionShortcuts(); // l'agent a pu créer ou supprimer un fichier d'instructions
        UpdateActivityTimer();
        {
            RefreshSessionList();
            _loadingSession = true;
            try
            {
                SelectedSessionItem = Sessions.FirstOrDefault(s => s.Id == CurrentSession?.Record.Id);
            }
            finally
            {
                _loadingSession = false;
            }
            OnPropertyChanged(nameof(SessionHeader));
        }
        NotifyState();
    }

    // ───────────── Envoi ─────────────

    // Plusieurs sessions peuvent avoir un tour en cours : l'envoi n'est pas bloqué par un tour d'une autre session.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task Send()
    {
        var text = Prompt.Trim();
        if (IsImportingFiles || (text.Length == 0 && PendingImages.Count == 0 && PendingFiles.Count == 0) || !CanSend || CurrentSession is not { } session || SelectedProvider is not { Detection: { } detection } providerItem
            || WorkingDirectory is null)
            return;
        // Avant de vider la saisie : le message reste prêt à partir plus tard.
        if (Quota.Refusal() is { } refusal)
        {
            await _dialogs.ShowMessageAsync("Limite d'utilisation atteinte", refusal);
            return;
        }
        var folder = session.Record.WorkingDirectory;
        // Dossier principal et dossiers associés existants (ceux qui ont disparu seront signalés dans le fil).
        var projectFolders = ProjectFoldersOf(session.Record);
        IReadOnlyList<string> folders = [folder, .. ConversationFolders.ForTurn(session.Record, projectFolders).Existing];

        if (!await EnsureTrustedAsync(folders, providerItem.Provider.DisplayName))
            return;

        // Travail concurrent dans le même dossier : signalé, l'utilisateur décide (ADR 0003).
        var others = Activity.Overlapping(folders, session.Record.Id);
        if (others.Count > 0 && !await _dialogs.ConfirmAsync("Autre agent en cours dans ce dossier",
                $"{(others.Count == 1 ? "La session" : "Les sessions")} {string.Join(", ", others.Select(o => $"« {o.SessionTitle} »"))} " +
                $"{(others.Count == 1 ? "travaille" : "travaillent")} déjà dans un dossier de cette conversation ou un dossier voisin :\n{others[0].SharedFolder(folders) ?? others[0].Folder}\n\n" +
                "Deux agents peuvent modifier les mêmes fichiers sans se voir. Cubane listera les fichiers modifiés à la fin du tour, " +
                "mais ne peut pas empêcher les écrasements. Lancer quand même ?", "Lancer quand même"))
            return;

        if (ModelSelector.Error is { } modelError)
        {
            await _dialogs.ShowMessageAsync("Modèle invalide", $"Modèle « {ModelSelector.CustomModel?.Trim()} » : {modelError}");
            return;
        }

        if (SelectedPermissionMode is { IsDangerous: true } mode && !_dangerousModeConfirmed)
        {
            if (!await _dialogs.ConfirmAsync("Mode d'autorisation étendu",
                    $"Mode « {mode.Label} » : {mode.Description}\n\nContinuer avec ce mode ?", "Continuer"))
                return;
            _dangerousModeConfirmed = true;
        }

        var prompt = text;
        // Le fichier actif n'est joint que s'il appartient à l'un des dossiers de la conversation :
        // chemin relatif dans le dossier principal, chemin complet dans un dossier associé.
        if (IncludeActiveFile && ActiveFileProvider?.Invoke() is { } active
            && folders.FirstOrDefault(f => WorkspaceActivity.SameTree(f, active.Path)
                && !Path.GetRelativePath(f, active.Path).StartsWith("..", StringComparison.Ordinal)) is { } owner)
        {
            var shown = owner == folder ? Path.GetRelativePath(folder, active.Path) : active.Path;
            prompt = $"[Contexte transmis par Cubane : fichier ouvert dans l'éditeur « {shown} », ligne {active.Line}]\n\n{text}";
        }

        IReadOnlyList<AgentFileAttachment>? files = PendingFiles.Count > 0 ? PendingFiles.ToList() : null;
        SetPendingFiles([]);
        Prompt = string.Empty;
        IReadOnlyList<string>? images = PendingImages.Count > 0 ? PendingImages.Select(i => i.Path).ToList() : null;
        SetPendingImages([]);
        var tools = (AllowedTools ?? string.Empty)
            .Split([',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
        var model = Model;
        var modelLabel = ModelSelector.Summary;
        // Préfixe automatique du titre (premier message seulement), développé maintenant : projet, section, date.
        if (session.Record.Events.Count == 0)
            session.TitlePrefix = TitlePrefixFor(session.Record);
        // Toujours en passant par la file : un message écrit pendant un tour part à la fin de celui-ci (ADR 0016).
        session.Enqueue(new QueuedTurn(text, prompt, detection, SelectedPermissionMode?.Id, model, tools, _settings.AgentTaskListHint, projectFolders, images, files));
        await session.RunQueueAsync(turn =>
        {
            if (_lastModels.TryGetValue(session.Record.Id, out var previous) && !string.Equals(previous, turn.Model, StringComparison.Ordinal))
                session.AddNotice($"Modèle changé : {AgentModelCatalog.Describe(ModelSelector.Choices, previous)} → " +
                                  $"{(turn.Model == model ? modelLabel : AgentModelCatalog.Describe(ModelSelector.Choices, turn.Model))}, à partir de ce message.");
            _lastModels[session.Record.Id] = turn.Model;
        });
        OnPropertyChanged(nameof(ModelToolTip));

        // La connexion a pu changer (erreur d'authentification…) : on revérifie discrètement.
        if (session.Record.Events.LastOrDefault(e => e is AgentErrorEvent) is AgentErrorEvent { Code: "authentication_failed" })
            await DetectAsync(providerItem);
    }

    [RelayCommand]
    private void Stop()
    {
        if (CurrentSession is { } session)
            StopSession(session);
    }

    // ───────────── Transmission de contexte (ADR 0003) ─────────────

    /// <summary>Destination d'une transmission ; <c>Folder</c> null = conversation hors projet.</summary>
    private sealed record TransferTarget(string Label, string? SessionId, string? Folder);

    /// <summary>
    /// Propose de transmettre un message à une autre session : le texte, précédé de son origine, est placé dans la saisie
    /// de la session choisie pour être relu puis envoyé par l'utilisateur. Rien n'est envoyé automatiquement.
    /// </summary>
    [RelayCommand]
    private async Task TransferMessage(AgentMessageViewModel? message)
    {
        if (message is null || CurrentSession is not { } source)
            return;

        var targets = new List<TransferTarget>();
        var folders = new List<string>();
        if (!source.Record.IsStandalone)
            folders.Add(source.Record.WorkingDirectory);
        foreach (var f in ProjectFoldersProvider?.Invoke() ?? [])
            if (!folders.Any(x => WorkspacePathEquals(x, f)))
                folders.Add(f);
        foreach (var live in _live.Values.Where(l => l != source && !l.Record.IsStandalone && l.Record.Events.Count > 0
                     && !folders.Any(f => WorkspacePathEquals(f, l.Record.WorkingDirectory))))
            folders.Add(live.Record.WorkingDirectory);

        void AddTargets(string name, string? folder, IEnumerable<AgentSessionRecord> sessions)
        {
            targets.Add(new TransferTarget($"{name} · ＋ Nouvelle session", null, folder));
            foreach (var r in sessions.Where(r => r.Id != source.Record.Id).Take(8))
            {
                var provider = Providers.FirstOrDefault(p => p.Provider.Id == r.ProviderId)?.Provider.DisplayName ?? r.ProviderId;
                var running = IsSessionRunning(r.Id) ? " — en cours" : string.Empty;
                targets.Add(new TransferTarget($"{name} · {r.Title} ({provider}){running}", r.Id, folder));
            }
        }
        foreach (var folder in folders)
            AddTargets(ProjectDisplayName(folder), folder, ListSessions(folder));
        AddTargets(StandaloneLabel, null, ListStandaloneSessions());

        var index = await _dialogs.PickAsync("Transmettre à une autre session",
            "Le message sera placé dans la zone de saisie de la session choisie, précédé de son origine. " +
            "Vous pourrez le relire et le compléter avant de l'envoyer.",
            targets.Select(t => t.Label).ToList(), "Préparer le message");
        if (index < 0 || index >= targets.Count)
            return;
        var target = targets[index];

        var composed = ContextTransfer.Compose(source.Record.Title, ContextName(source.Record),
            source.Provider.DisplayName, DateTimeOffset.Now, message.TransferText);

        if (target.SessionId is not null)
            OpenSession(target.SessionId);
        else if (target.Folder is null)
            BeginStandaloneSession();
        else
            StartNewSession(target.Folder);
        if (CurrentSession is not { } destination || destination == source)
            return;

        Prompt = ContextTransfer.PrependToDraft(composed, Prompt);
        var destinationTitle = destination.Record.Events.Count > 0 ? $"« {destination.Record.Title} »" : "une nouvelle session";
        var destinationContext = destination.Record.IsStandalone ? "hors projet" : $"projet {ContextName(destination.Record)}";
        source.AddNotice($"Message transmis vers {destinationTitle} ({destinationContext}, " +
                         $"{destination.Provider.DisplayName}) : à relire et envoyer depuis cette session.");
        if (source.Record.Events.Count > 0)
            _ = source.SaveAsync();
        SessionRequested?.Invoke();
    }

    private static bool WorkspacePathEquals(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    partial void OnIsBusyChanged(bool value) => NotifyState();

    private void NotifyState()
    {
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(HasNoFolder));
        OnPropertyChanged(nameof(CanSend));
        OnPropertyChanged(nameof(SendToolTip));
        OnPropertyChanged(nameof(UsageNotice));
        OnPropertyChanged(nameof(InstallHint));
        OnPropertyChanged(nameof(AddFolderToolTip));
        OnPropertyChanged(nameof(ModelToolTip));
        OnPropertyChanged(nameof(SupportsImages));
        OnPropertyChanged(nameof(ImageButtonToolTip));
    }
}
