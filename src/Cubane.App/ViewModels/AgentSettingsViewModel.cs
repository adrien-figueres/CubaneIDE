using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.App.Services;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;
using Cubane.Core.Settings;
using Cubane.Core.Terminal;

namespace Cubane.App.ViewModels;

/// <summary>
/// Réglages d'un fournisseur dans la fenêtre « Paramètres des agents » : état détecté, chemin de l'exécutable
/// et, selon les capacités annoncées, mode d'autorisation, modèle et outils autorisés.
/// </summary>
public partial class AgentProviderSettingsItemViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private string? _storedPermissionMode;

    [ObservableProperty] private ProviderDetection? _detection;
    [ObservableProperty] private bool _isChecking;
    [ObservableProperty] private string _executablePathText;
    [ObservableProperty] private string? _executablePathError;
    [ObservableProperty] private PermissionModeInfo? _selectedPermissionMode;
    [ObservableProperty] private string? _allowedTools;

    public AgentProviderSettingsItemViewModel(string providerId, AgentProviderSettings stored, IDialogService dialogs)
    {
        _dialogs = dialogs;
        _executablePathText = stored.ExecutablePath ?? string.Empty;
        _storedPermissionMode = stored.PermissionMode;
        _allowedTools = stored.AllowedTools;
        string? Configured() => AgentSettingsRules.NormalizeExecutablePath(ExecutablePathText);
        Provider = providerId switch
        {
            ClaudeCodeProvider.ProviderId => new ClaudeCodeProvider(Configured),
            Cubane.Core.Agents.Codex.CodexProvider.ProviderId => new Cubane.Core.Agents.Codex.CodexProvider(Configured),
            "gemini" => DetectedOnlyProvider.Gemini(Configured),
            _ => throw new ArgumentOutOfRangeException(nameof(providerId), providerId, "Fournisseur inconnu."),
        };
        ModelSelector.Load(AgentModelCatalog.For(Provider), stored.Model);
        LabelColor = new ColorChoiceViewModel(stored.LabelColor, AgentSettingsRules.DefaultLabelColor(providerId), Provider.DisplayName);
    }

    /// <summary>Couleur de la pastille de l'agent sous les conversations.</summary>
    public ColorChoiceViewModel LabelColor { get; }

    /// <summary>Modèle par défaut des nouvelles sessions et des prochains messages.</summary>
    public ModelSelectorViewModel ModelSelector { get; } = new();

    public IAgentProvider Provider { get; }
    public string Id => Provider.Id;
    public string DisplayName => Provider.DisplayName;
    public string Name => Provider.IsIntegrated ? Provider.DisplayName : $"{Provider.DisplayName} — non intégré";
    public string IntegrationText => Provider.IsIntegrated
        ? "Intégré à Cubane : sessions disponibles dans le panneau Agents."
        : "Détecté seulement : les sessions ne sont pas encore disponibles dans Cubane (la CLI reste utilisable dans le terminal).";
    public string InstallHint => Provider.InstallHint;
    public string UsageNotice => Provider.UsageNotice;

    public bool SupportsPermissionModes => Provider.Capabilities.HasFlag(AgentCapabilities.PermissionModes);
    public bool SupportsModelSelection => Provider.Capabilities.HasFlag(AgentCapabilities.ModelSelection);
    public bool SupportsToolAllowList => Provider.Capabilities.HasFlag(AgentCapabilities.ToolAllowList);
    public bool SupportsLogin => Provider.IsIntegrated;
    public bool HasNoAgentOptions => !SupportsPermissionModes && !SupportsModelSelection && !SupportsToolAllowList;

    public ObservableCollection<PermissionModeInfo> PermissionModes { get; } = [];

    /// <summary>Résumé des capacités, y compris celles qui manquent (affichées comme indisponibles, jamais simulées).</summary>
    public IReadOnlyList<string> CapabilityLines =>
    [
        Line(AgentCapabilities.Streaming, "Affichage au fil de l'eau"),
        Line(AgentCapabilities.Resume, "Reprise de conversation"),
        Line(AgentCapabilities.Interrupt, "Interruption d'un tour"),
        Line(AgentCapabilities.PermissionModes, "Modes d'autorisation"),
        Line(AgentCapabilities.ToolAllowList, "Liste d'outils autorisés"),
        Line(AgentCapabilities.ModelSelection, "Choix du modèle"),
        Line(AgentCapabilities.CostReport, "Coût ou consommation par tour"),
        Line(AgentCapabilities.AuthStatus, "État de connexion consultable"),
    ];

    private string Line(AgentCapabilities capability, string label) =>
        Provider.Capabilities.HasFlag(capability) ? $"✓ {label}" : $"✗ {label} — indisponible";

    public string StatusText
    {
        get
        {
            if (IsChecking)
                return "Vérification en cours…";
            if (Detection is null)
                return "Non vérifié";
            if (!Detection.Installed)
                return string.IsNullOrWhiteSpace(ExecutablePathText) ? "Non installé (introuvable dans le PATH et les emplacements usuels)" : "Exécutable imposé introuvable";
            if (Detection.VersionFailed)
                return "Trouvé, mais inutilisable — la commande de version a échoué";
            return Detection.Version is null ? "Installé (version inconnue)" : $"Installé — version {Detection.Version}";
        }
    }

    public string AuthText => Detection switch
    {
        null or { Installed: false } => "—",
        _ when !Provider.Capabilities.HasFlag(AgentCapabilities.AuthStatus) => "Indisponible pour ce fournisseur dans Cubane",
        { Auth: AuthState.LoggedIn } d => d.AuthDetail ?? "Connecté",
        { Auth: AuthState.LoggedOut } => "Non connecté",
        { } d => d.AuthDetail ?? "Inconnu",
    };

    public string? ErrorText => Detection?.Error;
    public bool HasError => !string.IsNullOrEmpty(ErrorText);
    public IReadOnlyList<string> Warnings => Detection?.Warnings ?? [];
    public bool HasWarnings => Warnings.Count > 0;
    public bool IsMissing => Detection is { Installed: false };
    public bool CanLogin => SupportsLogin && Detection is { IsUsable: true } && !IsChecking;

    /// <summary>Chemin réellement utilisé : imposé, ou trouvé par la détection automatique.</summary>
    public string EffectivePathText
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(ExecutablePathText))
                return "Chemin imposé (la détection automatique est ignorée).";
            return Detection?.ExecutablePath is { } p ? $"Détecté automatiquement : {p}" : "Détection automatique (PATH et emplacements usuels).";
        }
    }

    public bool IsDangerousModeSelected => SelectedPermissionMode?.IsDangerous == true;

    public string PermissionModesHint => Detection switch
    {
        null => "Cliquez sur « Vérifier » pour lire les modes annoncés par la CLI installée." +
                (_storedPermissionMode is null ? string.Empty : $" Mode enregistré : {_storedPermissionMode}."),
        { IsUsable: false } => "Modes indisponibles : la CLI n'est pas utilisable." +
                               (_storedPermissionMode is null ? string.Empty : $" Mode enregistré conservé : {_storedPermissionMode}."),
        _ => "Seuls les modes annoncés par la version installée sont proposés ; « bypassPermissions » n'est jamais proposé.",
    };

    /// <summary>Mode à enregistrer : celui choisi, ou le mode précédent tant que la liste n'est pas connue.</summary>
    public string? PermissionModeToSave => SelectedPermissionMode?.Id ?? _storedPermissionMode;

    partial void OnDetectionChanged(ProviderDetection? value)
    {
        PermissionModes.Clear();
        foreach (var mode in value?.PermissionModes ?? [])
        {
            if (!string.Equals(mode.Id, AgentSettingsRules.ForbiddenPermissionMode, StringComparison.OrdinalIgnoreCase))
                PermissionModes.Add(mode);
        }
        if (PermissionModes.Count > 0)
            SelectedPermissionMode = PermissionModes.FirstOrDefault(m => m.Id == _storedPermissionMode) ?? PermissionModes[0];
        // Certains fournisseurs (Codex) annoncent leurs modèles à la détection ; le choix en cours est conservé.
        if (SupportsModelSelection)
            ModelSelector.Load(AgentModelCatalog.For(Provider, value), ModelSelector.Value);
        RefreshState();
    }

    partial void OnIsCheckingChanged(bool value) => RefreshState();

    partial void OnSelectedPermissionModeChanged(PermissionModeInfo? value)
    {
        if (value is not null)
            _storedPermissionMode = value.Id;
        OnPropertyChanged(nameof(IsDangerousModeSelected));
    }

    partial void OnExecutablePathTextChanged(string value)
    {
        ExecutablePathError = AgentSettingsRules.ValidateExecutablePath(value);
        OnPropertyChanged(nameof(EffectivePathText));
        OnPropertyChanged(nameof(StatusText));
    }

    private void RefreshState()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(AuthText));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(Warnings));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(IsMissing));
        OnPropertyChanged(nameof(CanLogin));
        OnPropertyChanged(nameof(EffectivePathText));
        OnPropertyChanged(nameof(PermissionModesHint));
    }

    [RelayCommand]
    public async Task CheckAsync()
    {
        if (IsChecking)
            return;
        IsChecking = true;
        try
        {
            Detection = await Provider.DetectAsync();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Detection = new ProviderDetection { Installed = true, Error = $"Détection impossible : {ex.Message}" };
        }
        finally
        {
            IsChecking = false;
        }
    }

    [RelayCommand]
    private async Task Browse()
    {
        var files = await _dialogs.PickFilesAsync($"Exécutable de {DisplayName}");
        if (files.Count == 0)
            return;
        ExecutablePathText = AgentSettingsRules.NormalizeExecutablePath(files[0]) ?? string.Empty;
        await CheckAsync();
    }

    [RelayCommand]
    private async Task ResetPath()
    {
        ExecutablePathText = string.Empty;
        await CheckAsync();
    }

    [RelayCommand]
    private async Task Login()
    {
        if (Detection is not { } detection || Provider.GetLoginCommand(detection) is not { } command)
        {
            await _dialogs.ShowMessageAsync("Connexion", $"La connexion depuis Cubane n'est pas disponible pour {DisplayName}.");
            return;
        }
        var ok = await _dialogs.ConfirmAsync("Connexion",
            $"Cubane va ouvrir un terminal et lancer la connexion officielle de {DisplayName} :\n\n" +
            $"{command.Executable} {string.Join(' ', command.Arguments)}\n\n" +
            "Suivez les instructions dans ce terminal (navigateur, choix du compte). Cubane ne voit ni ne conserve vos identifiants. " +
            "Revenez ensuite ici et cliquez sur « Vérifier ».", "Ouvrir le terminal");
        if (!ok)
            return;
        var error = ExternalTerminal.Launch(command.Executable, command.Arguments,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), $"Connexion {DisplayName}");
        if (error is not null)
            await _dialogs.ShowMessageAsync("Terminal externe indisponible", error);
    }

    /// <summary>Recopie la saisie dans les réglages du fournisseur (validation faite au préalable).</summary>
    public void ApplyTo(AgentProviderSettings target)
    {
        target.ExecutablePath = AgentSettingsRules.NormalizeExecutablePath(ExecutablePathText);
        if (SupportsPermissionModes)
            target.PermissionMode = AgentSettingsRules.SanitizePermissionMode(PermissionModeToSave);
        if (SupportsModelSelection)
            target.Model = ModelSelector.Value;
        if (SupportsToolAllowList)
            target.AllowedTools = AgentSettingsRules.NormalizeAllowedTools(AllowedTools);
        target.LabelColor = LabelColor.ValueToSave;
    }
}

/// <summary>
/// Fenêtre « Paramètres des agents » : fournisseurs, fournisseur par défaut, historique et dossiers autorisés.
/// Les modifications ne sont appliquées qu'à l'enregistrement.
/// </summary>
public partial class AgentSettingsViewModel : ObservableObject
{
    /// <summary>Fournisseurs connus, dans l'ordre d'affichage.</summary>
    public static readonly string[] KnownProviderIds = [ClaudeCodeProvider.ProviderId, Cubane.Core.Agents.Codex.CodexProvider.ProviderId, "gemini"];

    private readonly AppSettings _settings;
    private readonly IDialogService _dialogs;
    private readonly Action _saveSettings;
    /// <summary>Chemins imposés depuis le catalogue pour des outils sans onglet fournisseur, appliqués à l'enregistrement.</summary>
    private readonly Dictionary<string, string> _catalogForcedPaths = new(StringComparer.Ordinal);

    [ObservableProperty] private AgentProviderSettingsItemViewModel? _selectedProvider;
    [ObservableProperty] private AgentProviderSettingsItemViewModel? _defaultProvider;
    [ObservableProperty] private bool _historyEnabled;
    /// <summary>Consigne de liste de tâches envoyée à l'agent (plan affiché dans le fil).</summary>
    [ObservableProperty] private bool _taskListHint;
    [ObservableProperty] private string _historyMaxSessionsText;
    [ObservableProperty] private string? _historyMaxSessionsError;
    /// <summary>Modèle de préfixe des titres des nouvelles conversations (vide : aucun).</summary>
    [ObservableProperty] private string _titlePrefix = string.Empty;
    [ObservableProperty] private string? _titlePrefixError;
    [ObservableProperty] private string _titlePrefixPreview = string.Empty;
    [ObservableProperty] private string? _selectedTrustedFolder;

    /// <summary>Variables utilisables dans le préfixe, une par ligne.</summary>
    public string TitlePrefixVariables => ConversationTitlePrefix.VariablesHelp;

    partial void OnTitlePrefixChanged(string value)
    {
        TitlePrefixError = ConversationTitlePrefix.Validate(value);
        var expanded = TitlePrefixError is null
            ? ConversationTitlePrefix.Expand(value, new ConversationPrefixContext("Boutique", "Front › Bugs", DefaultProvider?.Id ?? "claude-code", DateTimeOffset.Now))
            : string.Empty;
        TitlePrefixPreview = expanded.Length == 0
            ? "Aperçu : « Corriger le build » (aucun préfixe)"
            : $"Aperçu (projet « Boutique », section « Front › Bugs ») : « {ConversationTitlePrefix.Apply(expanded, "Corriger le build")} »";
    }

    public AgentSettingsViewModel(AppSettings settings, string configDirectory, IDialogService dialogs, Action saveSettings,
        Func<string, IReadOnlyList<string>>? runningSessions = null)
    {
        _settings = settings;
        _dialogs = dialogs;
        _saveSettings = saveSettings;
        // Le panneau Agents a pu modifier les valeurs à plat depuis le dernier enregistrement : elles font foi.
        AgentSettingsRules.SyncFromLegacy(settings);

        foreach (var id in KnownProviderIds)
            Providers.Add(new AgentProviderSettingsItemViewModel(id, AgentSettingsRules.GetOrCreate(settings, id).Clone(), dialogs));
        _selectedProvider = Providers[0];
        _defaultProvider = Providers.FirstOrDefault(p => p.Id == settings.AgentProviderId) ?? Providers[0];
        _historyEnabled = settings.AgentHistoryEnabled;
        _taskListHint = settings.AgentTaskListHint;
        TitlePrefix = ConversationTitlePrefix.Normalize(settings.ConversationTitlePrefix);
        OnTitlePrefixChanged(TitlePrefix);
        _historyMaxSessionsText = settings.AgentHistoryMaxSessions.ToString(System.Globalization.CultureInfo.InvariantCulture);
        HistoryDirectory = AgentHistoryStore.DefaultDirectory(configDirectory);
        foreach (var folder in settings.TrustedAgentFolders)
            TrustedFolders.Add(folder);
        AgeColor = new ColorChoiceViewModel(settings.ConversationAgeColor, AgentSettingsRules.DefaultAgeColor, "8 j");
        Catalog = new AgentCliCatalogViewModel(CatalogForcedPath, SetCatalogForcedPath, dialogs, configDirectory, runningSessions, settings: settings);
    }

    /// <summary>Couleur de la pastille d'ancienneté sous les conversations.</summary>
    public ColorChoiceViewModel AgeColor { get; }

    /// <summary>Onglet « Catalogue » (§3.3.2).</summary>
    public AgentCliCatalogViewModel Catalog { get; }

    public Func<Task>? EditAgentFiles { get; set; }

    [RelayCommand]
    private async Task OpenAgentFiles()
    {
        if (EditAgentFiles is not null) await EditAgentFiles();
    }

    private string? CatalogForcedPath(string id)
    {
        if (Providers.FirstOrDefault(p => p.Id == id) is { } provider)
            return AgentSettingsRules.NormalizeExecutablePath(provider.ExecutablePathText);
        if (_catalogForcedPaths.TryGetValue(id, out var pending))
            return pending;
        return _settings.AgentProviders is { } map && map.TryGetValue(id, out var stored) ? stored.ExecutablePath : null;
    }

    private void SetCatalogForcedPath(string id, string path)
    {
        if (Providers.FirstOrDefault(p => p.Id == id) is { } provider)
            provider.ExecutablePathText = path;
        else
            _catalogForcedPaths[id] = path;
    }

    public ObservableCollection<AgentProviderSettingsItemViewModel> Providers { get; } = [];
    public ObservableCollection<string> TrustedFolders { get; } = [];
    public string HistoryDirectory { get; }
    public bool HasTrustedFolders => TrustedFolders.Count > 0;
    public bool HasNoTrustedFolders => TrustedFolders.Count == 0;

    /// <summary>Ouvre un dossier dans le gestionnaire de fichiers (fourni par la vue).</summary>
    public Func<string, Task<bool>>? OpenFolder { get; set; }

    /// <summary>Déclenché après un enregistrement réussi.</summary>
    public event Action? Saved;

    /// <summary>Demande de fermeture de la fenêtre (vrai = enregistré).</summary>
    public event Action<bool>? CloseRequested;

    partial void OnHistoryMaxSessionsTextChanged(string value) =>
        HistoryMaxSessionsError = AgentSettingsRules.ValidateHistoryMaxSessions(value, out _);

    public Task CheckAllAsync() => Task.WhenAll(Providers.Select(p => p.CheckAsync()));

    [RelayCommand]
    private Task CheckAll() => CheckAllAsync();

    [RelayCommand]
    private async Task OpenHistoryFolder()
    {
        try
        {
            Directory.CreateDirectory(HistoryDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Dossier d'historique", $"Impossible de créer {HistoryDirectory} : {ex.Message}");
            return;
        }
        if (OpenFolder is null || !await OpenFolder(HistoryDirectory))
            await _dialogs.ShowMessageAsync("Dossier d'historique", $"Impossible d'ouvrir le dossier automatiquement.\n\n{HistoryDirectory}");
    }

    [RelayCommand]
    private async Task RemoveTrustedFolder(string? folder)
    {
        folder ??= SelectedTrustedFolder;
        if (folder is null)
            return;
        var ok = await _dialogs.ConfirmAsync("Retirer l'autorisation",
            $"Les agents ne pourront plus s'exécuter dans ce dossier sans nouvelle autorisation :\n\n{folder}\n\n" +
            "Aucun fichier n'est supprimé. Le retrait sera appliqué à l'enregistrement.", "Retirer", destructive: true);
        if (!ok)
            return;
        TrustedFolders.Remove(folder);
        OnPropertyChanged(nameof(HasTrustedFolders));
        OnPropertyChanged(nameof(HasNoTrustedFolders));
    }

    [RelayCommand]
    private async Task Save()
    {
        var invalid = Providers.FirstOrDefault(p => p.ExecutablePathError is not null);
        if (invalid is not null)
        {
            SelectedProvider = invalid;
            await _dialogs.ShowMessageAsync("Paramètres des agents",
                $"Chemin de l'exécutable de {invalid.DisplayName} invalide : {invalid.ExecutablePathError}\n\n" +
                "Corrigez-le ou cliquez sur « Réinitialiser » pour revenir à la détection automatique.");
            return;
        }
        if (Providers.FirstOrDefault(p => p.SupportsModelSelection && p.ModelSelector.HasError) is { } badModel)
        {
            SelectedProvider = badModel;
            await _dialogs.ShowMessageAsync("Paramètres des agents",
                $"Modèle de {badModel.DisplayName} invalide : {badModel.ModelSelector.Error}");
            return;
        }
        if (Providers.FirstOrDefault(p => p.LabelColor.Error is not null) is { } badColor)
        {
            SelectedProvider = badColor;
            await _dialogs.ShowMessageAsync("Paramètres des agents", $"Couleur de {badColor.DisplayName} invalide : {badColor.LabelColor.Error}");
            return;
        }
        if (AgeColor.Error is { } ageError)
        {
            await _dialogs.ShowMessageAsync("Paramètres des agents", $"Couleur de l'ancienneté des conversations invalide : {ageError}");
            return;
        }
        if (AgentSettingsRules.ValidateHistoryMaxSessions(HistoryMaxSessionsText, out var maxSessions) is { } historyError)
        {
            await _dialogs.ShowMessageAsync("Paramètres des agents", $"Nombre maximal de sessions : {historyError}");
            return;
        }
        if (ConversationTitlePrefix.Validate(TitlePrefix) is { } prefixError)
        {
            await _dialogs.ShowMessageAsync("Paramètres des agents", $"Préfixe des conversations : {prefixError}");
            return;
        }

        foreach (var p in Providers.Where(p => p.IsDangerousModeSelected))
        {
            var stored = AgentSettingsRules.GetOrCreate(_settings, p.Id).PermissionMode;
            if (stored == p.PermissionModeToSave)
                continue;
            var ok = await _dialogs.ConfirmAsync("Mode automatique",
                $"Avec le mode « {p.SelectedPermissionMode!.Label} », {p.DisplayName} décide lui-même du risque de chaque action " +
                "(modifications, commandes) sans vous demander. Vérifiez sa documentation officielle avant de l'utiliser.\n\n" +
                "Enregistrer ce mode comme mode par défaut ?", "Enregistrer", destructive: true);
            if (!ok)
                return;
        }

        foreach (var p in Providers)
            p.ApplyTo(AgentSettingsRules.GetOrCreate(_settings, p.Id));
        foreach (var (id, path) in _catalogForcedPaths)
            AgentSettingsRules.GetOrCreate(_settings, id).ExecutablePath = path;
        Catalog.ApplyTo(_settings);
        AgentSettingsRules.SyncToLegacy(_settings);
        if (DefaultProvider is not null)
            _settings.AgentProviderId = DefaultProvider.Id;
        _settings.AgentHistoryEnabled = HistoryEnabled;
        _settings.AgentTaskListHint = TaskListHint;
        _settings.ConversationAgeColor = AgeColor.ValueToSave;
        _settings.ConversationTitlePrefix = ConversationTitlePrefix.Normalize(TitlePrefix) is { Length: > 0 } prefix ? prefix : null;
        _settings.AgentHistoryMaxSessions = maxSessions;
        var kept = TrustedFolders.ToHashSet(StringComparer.Ordinal);
        _settings.TrustedAgentFolders.RemoveAll(f => !kept.Contains(f));

        _saveSettings();
        Saved?.Invoke();
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);
}
