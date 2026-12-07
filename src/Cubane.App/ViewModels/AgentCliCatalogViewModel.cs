using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.App.Services;
using Cubane.Core.Agents.Catalog;
using Cubane.Core.Settings;
using Cubane.Core.Terminal;

namespace Cubane.App.ViewModels;

/// <summary>Choix du filtre du catalogue.</summary>
public sealed record AgentCliFilterChoice(AgentCliFilter Filter, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Méthode d'installation validée sur ce système, avec son bouton de téléchargement et installation.</summary>
public sealed class CliInstallChoiceViewModel(AgentCliEntryViewModel owner, InstallMethodInfo method)
{
    public InstallMethodInfo Method { get; } = method;
    public string Label => $"Télécharger et installer avec {AgentCliCatalogFilter.OriginLabel(Method.Kind)}";
    public string Detail => $"Paquet {Method.Package}";
    public IAsyncRelayCommand InstallCommand { get; } = new AsyncRelayCommand(() => owner.InstallAsync(method));
}

/// <summary>Installation détectée : version, origine, dernier contrôle de mise à jour et commandes.</summary>
public sealed class CliInstallationViewModel
{
    public CliInstallationViewModel(AgentCliEntryViewModel owner, CliInstallation installation, bool isSelected, CliUpdateCheck? check)
    {
        Installation = installation;
        IsSelected = isSelected;
        Check = check;
        UseCommand = new RelayCommand(() => owner.UseInstallation(installation.Path));
        UpdateCommand = new AsyncRelayCommand(() => owner.UpdateAsync(installation));
    }

    public CliInstallation Installation { get; }
    public CliUpdateCheck? Check { get; }
    public string Path => Installation.Path;
    public bool IsSelected { get; }
    public bool CanUse => !IsSelected && Installation.Error is null;
    public IRelayCommand UseCommand { get; }
    public IAsyncRelayCommand UpdateCommand { get; }

    /// <summary>« Mettre à jour » n'est proposé qu'après une vérification qui a trouvé une version plus récente.</summary>
    public bool CanUpdate => Check?.State == CliVersionState.UpdateAvailable && Installation.Error is null;

    public string Summary
    {
        get
        {
            var parts = new List<string>
            {
                Installation.VersionText is { } v ? $"version « {v} »" : "version inconnue",
            };
            if (Installation.Version is null && Installation.VersionText is not null)
                parts.Add("format de version non reconnu");
            parts.Add("origine : " + AgentCliCatalogFilter.OriginLabel(Installation.Origin));
            if (Installation.IsForced)
                parts.Add("chemin imposé dans les réglages");
            if (IsSelected)
                parts.Add("utilisée par Cubane");
            return string.Join(" · ", parts);
        }
    }

    public string? ResolvedText => Installation.ResolvedPath is { } r ? "→ " + r : null;
    public string? Error => Installation.Error;
    public string? IdentityWarning => Installation.Identified ? null
        : "Nom d'exécutable générique : la sortie de version ne confirme pas qu'il s'agit de cet outil (homonyme possible).";

    public string? UpdateText => Check is null ? null : CheckText(Check);

    public string? UpdateSourceText => Check is null ? null
        : $"Contrôle du {Check.CheckedAt:dd/MM/yyyy à HH:mm}" + (Check.Channel is { } c ? $" · canal {c}" : "")
          + (Check.SourceUrl is { } u ? $" · source {u}" : "")
          + (Check.LocalVersion is { } l ? $" · version locale {l}" : "")
          + (Check.LatestVersion is { } lv ? $" · dernière version {lv}" : "");

    /// <summary>Dernier résultat réussi, affiché comme ancien après un échec de vérification.</summary>
    public string? StaleText => Check?.Previous is { } p
        ? $"Dernier résultat connu (ancien, du {p.CheckedAt:dd/MM/yyyy à HH:mm}) : {CheckText(p)}"
        : null;

    /// <summary>L'état, puis le message, sans répéter l'état quand le message commence déjà par lui (« À jour : … »).</summary>
    private static string CheckText(CliUpdateCheck check)
    {
        var label = CliUpdateCheck.StateLabel(check.State);
        return check.Message.StartsWith(label, StringComparison.Ordinal) ? check.Message : $"{label} — {check.Message}";
    }
}

/// <summary>Fiche du catalogue : description, plateformes, méthodes officielles, installations détectées et opérations.</summary>
public partial class AgentCliEntryViewModel : ObservableObject
{
    private readonly AgentCliCatalogViewModel _owner;
    private CliOperationPlan? _pendingPlan;
    private AgentCliDetection? _detectionBefore;
    private IDisposable? _operationGuard;

    [ObservableProperty] private AgentCliDetection? _detection;
    [ObservableProperty] private bool _isDetecting;
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private string? _operationMessage;
    [ObservableProperty] private bool _hasPendingOperation;

    public AgentCliEntryViewModel(AgentCliEntry entry, AgentCliCatalogViewModel owner)
    {
        Entry = entry;
        _owner = owner;
        InstallChoices = AgentCliOperations.InstallableMethods(entry, AgentCliCatalog.CurrentOs)
            .Select(m => new CliInstallChoiceViewModel(this, m)).ToList();
    }

    public AgentCliEntry Entry { get; }
    public string Id => Entry.Id;
    public string Name => Entry.Name;
    public string Publisher => Entry.Publisher;
    public string DocsUrl => Entry.DocsUrl;
    public string IntegrationText => AgentCliCatalogFilter.IntegrationLabel(Entry.Integration);
    public string Header => $"{Entry.Name} — {Entry.Publisher}";
    public string ExecutablesText => "Exécutable : " + string.Join(", ", Entry.Executables)
        + $" · version lue par « {string.Join(' ', Entry.VersionArguments)} »";

    public IReadOnlyList<CliInstallChoiceViewModel> InstallChoices { get; }
    public bool IsCustom => Entry.IsCustom;
    public bool IsCatalogEntry => !Entry.IsCustom;
    public bool HasDocs => !string.IsNullOrEmpty(Entry.DocsUrl);
    public string CustomText =>
        "CLI personnalisée : elle n'a pas le statut de source officielle. Cubane la détecte et peut l'ouvrir dans un terminal ; " +
        "installation, mises à jour et conversations restent indisponibles. Les modifications sont appliquées à l'enregistrement.";
    public bool CanOpenInTerminal => Entry.IsCustom && Detection?.Selected is { Missing: false, Error: null };
    /// <summary>Une installation utilisable existe : on propose la mise à jour, pas une seconde installation.</summary>
    public bool IsUsableInstalled => Detection?.Installations.Any(i => !i.Missing && i.Error is null) == true;

    public bool HasInstallChoices => InstallChoices.Count > 0 && !IsUsableInstalled;
    public string InstallUnavailableText => IsUsableInstalled
        ? "Déjà installé. Pour passer à une version plus récente : « Rechercher les mises à jour », puis « Mettre à jour » sur l'installation concernée."
        :
        "Installation guidée indisponible sur ce système. Ouvrez « Téléchargement officiel… » pour suivre le parcours de l’éditeur.";

    public IReadOnlyList<string> PlatformLines =>
    [
        "Windows natif : " + AgentCliCatalogFilter.PlatformLabel(Entry.PlatformFor("windows").Status) + Note(Entry.PlatformFor("windows").Note),
        "Linux : " + AgentCliCatalogFilter.PlatformLabel(Entry.PlatformFor("linux").Status) + Note(Entry.PlatformFor("linux").Note),
        "WSL : une installation dans WSL est distincte d'une installation Windows et n'est pas détectée depuis Windows.",
    ];

    public IReadOnlyList<string> PrerequisiteLines => Entry.Prerequisites.Count > 0 ? Entry.Prerequisites : ["Aucun prérequis indiqué dans le catalogue."];
    public string AuthenticationText => Entry.Authentication ?? "Selon le parcours officiel de l'outil.";

    public IReadOnlyList<string> InstallMethodLines => Entry.InstallMethods.Count == 0
        ? ["Voir la documentation officielle."]
        : Entry.InstallMethods.Select(m =>
            AgentCliCatalogFilter.OriginLabel(m.Kind) + (m.Package is { } p ? $" — paquet {p}" : "") + Note(m.Note)
            + (m.IsValidatedOn(AgentCliCatalog.CurrentOs) ? " (validée dans Cubane sur ce système)" : m.IsAvailableOn(AgentCliCatalog.CurrentOs) ? " (documentée par l’éditeur ; non testée dans Cubane sur ce système)" : " (non validée dans Cubane sur ce système : suivez la documentation officielle)")).ToList();

    public string StatusText
    {
        get
        {
            if (IsDetecting)
                return "Détection…";
            if (Detection is null)
                return "Non détecté — cliquez sur « Détecter les installations »";
            if (!Detection.Installed)
                return "Non installé (ni dans le PATH ni aux emplacements documentés)";
            var s = Detection.Selected!;
            var text = s.Missing ? "Chemin imposé introuvable"
                : s.Error is not null ? "Trouvé, mais inutilisable — la commande de version a échoué"
                : s.VersionText is { } v ? $"Installé — {v}" : "Installé — version inconnue";
            if (Detection.HasMultiple)
                text += $" · {Detection.Installations.Count} installations";
            if (_owner.LastCheck(Id, s.Path) is { State: CliVersionState.UpdateAvailable })
                text += " · mise à jour disponible";
            return text;
        }
    }

    public string CheckedText => Detection is null ? "" : $"Détection locale du {Detection.CheckedAt:dd/MM/yyyy à HH:mm:ss}";
    public bool HasMultiple => Detection?.HasMultiple == true;
    public bool CanCheckUpdates => Detection?.Installed == true && !IsCheckingUpdates;
    public bool HasOperationMessage => !string.IsNullOrEmpty(OperationMessage);

    public IReadOnlyList<CliInstallationViewModel> Installations =>
        Detection?.Installations.Select((i, index) => new CliInstallationViewModel(this, i, index == 0, _owner.LastCheck(Id, i.Path))).ToList() ?? [];

    public bool HasInstallations => Detection?.Installations.Count > 0;

    private static string Note(string? note) => string.IsNullOrWhiteSpace(note) ? "" : " — " + note;

    partial void OnDetectionChanged(AgentCliDetection? value) => Refresh();
    partial void OnIsDetectingChanged(bool value) => OnPropertyChanged(nameof(StatusText));
    partial void OnIsCheckingUpdatesChanged(bool value) => OnPropertyChanged(nameof(CanCheckUpdates));
    partial void OnOperationMessageChanged(string? value) => OnPropertyChanged(nameof(HasOperationMessage));

    internal void Refresh()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(CheckedText));
        OnPropertyChanged(nameof(HasMultiple));
        OnPropertyChanged(nameof(Installations));
        OnPropertyChanged(nameof(HasInstallations));
        OnPropertyChanged(nameof(HasInstallChoices));
        OnPropertyChanged(nameof(InstallUnavailableText));
        OnPropertyChanged(nameof(CanCheckUpdates));
        OnPropertyChanged(nameof(CanOpenInTerminal));
    }

    [RelayCommand]
    private Task RemoveCustom() => _owner.RemoveCustomAsync(this);

    [RelayCommand]
    private async Task OpenInTerminal()
    {
        if (Detection?.Selected is not { Missing: false, Error: null } selected)
            return;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (ExternalTerminal.Launch(selected.Path, [], home, Name) is { } error)
            await _owner.Dialogs.ShowMessageAsync(Name, $"Impossible d'ouvrir un terminal externe : {error}");
    }

    [RelayCommand]
    public Task DetectAsync() => _owner.DetectAsync(this);

    [RelayCommand]
    private Task OpenDocs() => _owner.OpenUrlAsync(DocsUrl);

    [RelayCommand]
    public async Task CheckUpdatesAsync()
    {
        if (Detection is not { Installed: true } || IsCheckingUpdates)
            return;
        IsCheckingUpdates = true;
        try
        {
            await _owner.CheckUpdatesAsync(this);
        }
        finally
        {
            IsCheckingUpdates = false;
            Refresh();
        }
    }

    internal void UseInstallation(string path)
    {
        _owner.SetForcedPath(Id, path);
        _ = DetectAsync();
    }

    internal async Task InstallAsync(InstallMethodInfo method)
    {
        await DetectAsync();
        if (IsDetecting)
            return;
        if (IsUsableInstalled)
        {
            await _owner.Dialogs.ShowMessageAsync("Agent déjà installé",
                "Une installation utilisable a été détectée. Utilisez « Rechercher les mises à jour » puis « Mettre à jour ».");
            return;
        }
        await LaunchAsync(AgentCliOperations.PlanInstall(Entry, method, AgentCliCatalog.CurrentOs), "Télécharger et installer");
    }

    internal Task UpdateAsync(CliInstallation installation)
    {
        var sessions = _owner.RunningSessions(Id);
        if (sessions.Count > 0)
            return _owner.Dialogs.ShowMessageAsync("Mise à jour différée",
                $"{Name} travaille encore dans {sessions.Count} session(s) :\n\n• {string.Join("\n• ", sessions)}\n\n" +
                "Cubane n'interrompt pas leur travail. Relancez la mise à jour quand ces tours seront terminés.");
        return LaunchAsync(AgentCliOperations.PlanUpdate(Entry, installation, AgentCliCatalog.CurrentOs), "Mettre à jour");
    }

    private async Task LaunchAsync(CliPlanResult planned, string confirmText)
    {
        var title = $"{confirmText} {Name}";
        if (planned.Plan is not { } plan)
        {
            await _owner.Dialogs.ShowMessageAsync(title, planned.Refusal!);
            return;
        }
        var guard = AgentCliOperations.TryBegin(Id);
        if (guard is null)
        {
            await _owner.Dialogs.ShowMessageAsync(title,
                $"Une installation ou une mise à jour de {Name} est déjà en cours. Terminez-la et cliquez sur « Vérifier le résultat ».");
            return;
        }
        var launched = false;
        try
        {
            if (!await _owner.Dialogs.ConfirmAsync(title, plan.Describe(), confirmText))
                return;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (ExternalTerminal.Launch(plan.Manager, plan.Arguments, home, title) is { } error)
            {
                await _owner.Dialogs.ShowMessageAsync(title,
                    $"Impossible d'ouvrir un terminal externe : {error}\n\nCommande à lancer vous-même : {plan.DisplayCommand}");
                return;
            }
            launched = true;
            _pendingPlan = plan;
            _detectionBefore = Detection;
            _operationGuard = guard;
            HasPendingOperation = true;
            OperationMessage = $"{(plan.IsUpdate ? "Mise à jour" : "Installateur")} lancé(e) dans un terminal externe : ce n'est pas encore " +
                               "une réussite. Quand la commande est terminée, cliquez sur « Vérifier le résultat ».";
        }
        finally
        {
            if (!launched)
                guard.Dispose();
        }
    }

    [RelayCommand]
    private async Task VerifyResult()
    {
        if (_pendingPlan is not { } plan)
            return;
        await DetectAsync();
        var result = AgentCliOperations.Evaluate(plan, _detectionBefore, Detection!);
        var message = result.Message;
        if (plan.IsUpdate && result.Outcome == CliOperationOutcome.Succeeded)
            message += " Les prochains tours et sessions utiliseront cette version. Cubane n'a modifié ni réglages, ni identifiants, " +
                       "ni historique ; pour revenir en arrière, réinstallez une version précise avec le même gestionnaire.";
        OperationMessage = message;
        // Introuvable : le suivi reste ouvert pour revérifier (PATH corrigé, commande relancée) ou abandonner.
        if (result.Outcome != CliOperationOutcome.NotFound)
            EndOperation();
    }

    [RelayCommand]
    private void AbandonOperation()
    {
        EndOperation();
        OperationMessage = "Suivi abandonné. Le terminal externe n'est pas arrêté par Cubane.";
    }

    internal void EndOperation()
    {
        _operationGuard?.Dispose();
        _operationGuard = null;
        _pendingPlan = null;
        _detectionBefore = null;
        HasPendingOperation = false;
    }
}

/// <summary>
/// Onglet « Catalogue » des paramètres des agents (§3.3.2) : recherche, filtres, détection locale, installation guidée en
/// terminal externe et recherche manuelle des mises à jour. Rien n'est lancé sans clic de l'utilisateur.
/// </summary>
public partial class AgentCliCatalogViewModel : ObservableObject, IDisposable
{
    private readonly Func<string, string?> _forcedPath;
    private readonly Action<string, string> _setForcedPath;
    private readonly Func<string, IReadOnlyList<string>> _runningSessions;
    private readonly AgentCliDetector _detector = new();
    private readonly AgentCliUpdateChecker _checker = new();
    private readonly CliUpdateCheckStore _checks;
    private readonly Dictionary<string, AgentCliDetection> _detections = new(StringComparer.Ordinal);
    private readonly List<AgentCliEntryViewModel> _all;

    [ObservableProperty] private string? _query;
    [ObservableProperty] private AgentCliFilterChoice _selectedFilter;
    [ObservableProperty] private AgentCliEntryViewModel? _selectedEntry;
    [ObservableProperty] private bool _isDetectingAll;
    [ObservableProperty] private bool _isCheckingAll;
    [ObservableProperty] private bool _updateCheckEnabled;
    [ObservableProperty] private IntervalChoice _selectedInterval;
    private readonly List<CustomAgentCli> _custom;

    public sealed record IntervalChoice(int Hours, string Label)
    {
        public override string ToString() => Label;
    }

    public IReadOnlyList<IntervalChoice> IntervalChoices { get; } =
        AgentCliUpdateSchedule.Choices.Select(c => new IntervalChoice(c.Hours, c.Label)).ToList();

    public string LastRunText { get; }

    /// <summary>Applique les réglages de l'onglet (recherche périodique, CLI personnalisées) à l'enregistrement.</summary>
    public void ApplyTo(AppSettings settings)
    {
        settings.AgentCliUpdateCheckEnabled = UpdateCheckEnabled;
        settings.AgentCliUpdateCheckIntervalHours = SelectedInterval.Hours;
        settings.CustomAgentClis = _custom.ToList();
    }

    [RelayCommand]
    private async Task AddCustom()
    {
        if (_custom.Count >= CustomAgentCliRules.MaxCount)
        {
            await Dialogs.ShowMessageAsync("CLI personnalisée", $"{CustomAgentCliRules.MaxCount} CLI personnalisées au plus.");
            return;
        }
        var name = await Dialogs.PromptAsync("Ajouter une CLI personnalisée", "Nom de l'outil :", "",
            v => string.IsNullOrWhiteSpace(v) ? "Le nom est obligatoire." : null);
        if (name is null)
            return;
        var files = await Dialogs.PickFilesAsync($"Exécutable de {name}");
        if (files.Count == 0)
            return;
        var args = await Dialogs.PromptAsync("Ajouter une CLI personnalisée", "Arguments qui affichent la version :", "--version",
            v => CustomAgentCliRules.ParseVersionArguments(v) is null ? "Lettres, chiffres et tirets seulement (ex. « --version »)." : null);
        if (args is null)
            return;
        var docs = await Dialogs.PromptAsync("Ajouter une CLI personnalisée", "Documentation (adresse https, facultative) :", "");
        if (docs is null)
            return;
        var cli = new CustomAgentCli
        {
            Id = CustomAgentCliRules.NewId(name, _all.Select(e => e.Id)),
            Name = name.Trim(),
            ExecutablePath = files[0],
            VersionArguments = [.. CustomAgentCliRules.ParseVersionArguments(args)!],
            DocsUrl = string.IsNullOrWhiteSpace(docs) ? null : docs.Trim(),
        };
        if (CustomAgentCliRules.Validate(cli, _custom) is { Count: > 0 } errors)
        {
            await Dialogs.ShowMessageAsync("CLI personnalisée", string.Join("\n", errors));
            return;
        }
        _custom.Add(cli);
        var item = new AgentCliEntryViewModel(CustomAgentCliRules.ToEntry(cli), this);
        _all.Add(item);
        Query = null;
        ApplyFilter();
        SelectedEntry = item;
        await DetectAsync(item);
    }

    internal async Task RemoveCustomAsync(AgentCliEntryViewModel item)
    {
        if (!item.IsCustom)
            return;
        var ok = await Dialogs.ConfirmAsync("Retirer la CLI personnalisée",
            $"Retirer « {item.Name} » du catalogue de Cubane ?\n\nAucun fichier n'est supprimé. Le retrait est appliqué à l'enregistrement.",
            "Retirer", destructive: true);
        if (!ok)
            return;
        _custom.RemoveAll(c => c.Id == item.Id);
        _all.Remove(item);
        _detections.Remove(item.Id);
        ApplyFilter();
    }

    /// <param name="forcedPath">Chemin imposé (réglages en cours d'édition) pour une fiche.</param>
    /// <param name="setForcedPath">Impose une installation pour une fiche ; appliqué à l'enregistrement de la fenêtre.</param>
    /// <param name="runningSessions">Titres des sessions en cours pour un fournisseur (mise à jour différée).</param>
    public AgentCliCatalogViewModel(Func<string, string?> forcedPath, Action<string, string> setForcedPath, IDialogService dialogs,
        string configDirectory, Func<string, IReadOnlyList<string>>? runningSessions = null, AgentCliCatalog? catalog = null,
        AppSettings? settings = null)
    {
        settings ??= new AppSettings();
        _custom = settings.CustomAgentClis.Select(c => new CustomAgentCli
        {
            Id = c.Id, Name = c.Name, ExecutablePath = c.ExecutablePath, VersionArguments = [.. c.VersionArguments], DocsUrl = c.DocsUrl,
        }).ToList();
        _updateCheckEnabled = settings.AgentCliUpdateCheckEnabled;
        var hours = AgentCliUpdateSchedule.NormalizeInterval(settings.AgentCliUpdateCheckIntervalHours);
        _selectedInterval = IntervalChoices.MinBy(c => Math.Abs(c.Hours - hours))!;
        LastRunText = AgentCliUpdateSchedule.LastRunText(settings.AgentCliUpdateCheckLastRun);
        _forcedPath = forcedPath;
        _setForcedPath = setForcedPath;
        _runningSessions = runningSessions ?? (_ => []);
        Dialogs = dialogs;
        _checks = new CliUpdateCheckStore(CliUpdateCheckStore.DefaultPath(configDirectory));
        _checks.Load();
        Catalog = catalog ?? AgentCliCatalog.BuiltIn;
        _all = Catalog.Entries.Concat(_custom.Select(CustomAgentCliRules.ToEntry)).Select(e => new AgentCliEntryViewModel(e, this)).ToList();
        _selectedFilter = Filters[0];
        ApplyFilter();
        _selectedEntry = Items.FirstOrDefault();
    }

    public AgentCliCatalog Catalog { get; }
    internal IDialogService Dialogs { get; }
    public ObservableCollection<AgentCliEntryViewModel> Items { get; } = [];

    public IReadOnlyList<AgentCliFilterChoice> Filters { get; } =
    [
        new(AgentCliFilter.All, "Tous"),
        new(AgentCliFilter.Installed, "Installés"),
        new(AgentCliFilter.NotInstalled, "Non installés"),
        new(AgentCliFilter.UpdateAvailable, "Mise à jour disponible"),
        new(AgentCliFilter.Integrated, "Intégrés"),
        new(AgentCliFilter.DetectionOnly, "Détection seulement"),
    ];

    /// <summary>Une ligne : le détail de « Détecter » (local) et « Rechercher les mises à jour » (réseau) est dans les infobulles des boutons.</summary>
    public string CatalogText =>
        $"Catalogue {Catalog.CatalogVersion} livré avec Cubane · sources officielles consultées le {Catalog.SourcesCheckedOn} · « Détecter » est local, « Rechercher les mises à jour » interroge npm ou PyPI.";

    public string? StoreError => _checks.LoadError is { } e ? $"Historique des vérifications en lecture seule : {e}" : null;

    public bool IsEmpty => Items.Count == 0;

    public string EmptyText => _all.Count == 0 ? "Le catalogue est vide."
        : "Aucun outil ne correspond à cette recherche ou à ce filtre. Choisissez « Tous » ou effacez la recherche.";

    public string CountText => Items.Count == _all.Count ? $"{_all.Count} outils" : $"{Items.Count} sur {_all.Count} outils";

    /// <summary>Ouvre une adresse dans le navigateur (fourni par la vue).</summary>
    public Func<string, Task<bool>>? OpenUrl { get; set; }

    partial void OnQueryChanged(string? value) => ApplyFilter();
    partial void OnSelectedFilterChanged(AgentCliFilterChoice value) => ApplyFilter();

    internal CliUpdateCheck? LastCheck(string entryId, string path) => _checks.Get(entryId, path);
    internal IReadOnlyList<string> RunningSessions(string entryId) => _runningSessions(entryId);
    internal void SetForcedPath(string entryId, string path) => _setForcedPath(entryId, path);

    private void ApplyFilter()
    {
        var updates = _all.Where(e => _detections.TryGetValue(e.Id, out var d) && d.Selected is { } s
                                      && _checks.Get(e.Id, s.Path)?.State == CliVersionState.UpdateAvailable)
            .Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var keep = AgentCliCatalogFilter.Apply(_all.Select(e => e.Entry), Query, SelectedFilter.Filter, _detections, updates)
            .Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        var selected = SelectedEntry;
        Items.Clear();
        foreach (var item in _all.Where(e => keep.Contains(e.Id)))
            Items.Add(item);
        SelectedEntry = selected is not null && Items.Contains(selected) ? selected : Items.FirstOrDefault();
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(IsEmpty));
    }

    public async Task DetectAsync(AgentCliEntryViewModel item)
    {
        if (item.IsDetecting)
            return;
        item.IsDetecting = true;
        try
        {
            var forced = item.Entry.CustomExecutablePath ?? _forcedPath(item.Id);
            var detection = await Task.Run(() => _detector.DetectAsync(item.Entry, forced));
            _detections[item.Id] = detection;
            item.Detection = detection;
        }
        finally
        {
            item.IsDetecting = false;
        }
    }

    internal async Task CheckUpdatesAsync(AgentCliEntryViewModel item)
    {
        foreach (var installation in item.Detection?.Installations.Where(i => !i.Missing && i.Error is null) ?? [])
        {
            var check = await _checker.CheckAsync(item.Entry, installation);
            await _checks.RecordAsync(check);
        }
    }

    [RelayCommand]
    private Task DetectAll() => ForEachAsync(DetectAsync, v => IsDetectingAll = v);

    /// <summary>Recherche manuelle pour tout le catalogue installé (détecté au préalable).</summary>
    [RelayCommand]
    private async Task CheckAllUpdates()
    {
        if (_detections.Count == 0)
            await DetectAll();
        await ForEachAsync(item => item.CheckUpdatesAsync(), v => IsCheckingAll = v, onlyInstalled: true);
    }

    private async Task ForEachAsync(Func<AgentCliEntryViewModel, Task> action, Action<bool> setBusy, bool onlyInstalled = false)
    {
        setBusy(true);
        try
        {
            // Quelques fiches à la fois : chaque commande ou requête est déjà bornée dans le temps.
            using var gate = new SemaphoreSlim(4);
            await Task.WhenAll(_all.Where(i => !onlyInstalled || i.Detection?.Installed == true).Select(async item =>
            {
                await gate.WaitAsync();
                try
                {
                    await action(item);
                }
                finally
                {
                    gate.Release();
                }
            }));
        }
        finally
        {
            setBusy(false);
            ApplyFilter();
        }
    }

    internal async Task OpenUrlAsync(string url)
    {
        if (OpenUrl is null || !await OpenUrl(url))
            await Dialogs.ShowMessageAsync("Documentation", $"Impossible d'ouvrir le navigateur.\n\n{url}");
    }

    /// <summary>Fin de la fenêtre : les opérations suivies sont relâchées (le terminal externe continue sans Cubane).</summary>
    public void Dispose()
    {
        foreach (var item in _all)
            item.EndOperation();
    }
}
