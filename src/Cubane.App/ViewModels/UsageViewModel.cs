using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.Core.Agents;
using Cubane.Core.Settings;

namespace Cubane.App.ViewModels;

/// <summary>Ligne d'une liste chiffrée du panneau de consommation (limite, conversation, projet, agent ou jour).</summary>
public sealed class UsageRowViewModel
{
    public string? Id { get; init; }
    public string Label { get; init; } = string.Empty;
    public string? Secondary { get; init; }
    public string Value { get; init; } = string.Empty;
    /// <summary>Part de la barre (0 à 1).</summary>
    public double Fraction { get; init; }
    public bool IsWarning { get; init; }
    public bool HasSecondary => !string.IsNullOrEmpty(Secondary);
    /// <summary>Largeur de la barre, pour une piste de 100 px mise à l'échelle par la vue.</summary>
    public double BarWidth => Math.Clamp(Fraction, 0, 1) * 100;
    /// <summary>Noms (conversation, projet) à masquer en mode incognito dans le libellé et le détail.</summary>
    public IReadOnlyList<string> IncognitoNames { get; init; } = [];
    public string AccessibleName => string.IsNullOrEmpty(Secondary) ? $"{Label} : {Value}" : $"{Label} : {Value}, {Secondary}";
}

/// <summary>
/// Jauge ronde de consommation et son panneau de détails : limite d'usage annoncée par la CLI, estimation, conversation
/// affichée et conversations qui consomment le plus. Tout est calculé sur l'historique local de Cubane.
/// </summary>
public partial class UsageViewModel : ObservableObject
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private readonly AppSettings _settings;
    private readonly AgentPanelViewModel _agents;
    private readonly Action _saveSettings;
    private readonly UsageLimitStore _limitStore;
    private List<UsageLimitInfo> _limits;
    private IReadOnlyList<SessionUsage> _sessions = [];
    private bool _refreshing;
    private bool _refreshPending;
    private readonly DispatcherTimer _clock;
    private int _openViews;

    public UsageViewModel(AppSettings settings, string configDirectory, AgentPanelViewModel agents, Action saveSettings)
    {
        _settings = settings;
        _agents = agents;
        _saveSettings = saveSettings;
        _limitStore = new UsageLimitStore(UsageLimitStore.DefaultPath(configDirectory));
        _limits = [.. _limitStore.Load()];
        _budgetText = settings.UsageTokenBudget is { } b ? b.ToString(CultureInfo.InvariantCulture) : string.Empty;

        agents.UsageLimitReported += OnLimitReported;
        agents.TurnFinished += _ => { if (_openViews > 0) Refresh(); };
        agents.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AgentPanelViewModel.CurrentSession))
                Rebuild();
        };
        // Les fenêtres de 5 heures glissent et les réinitialisations approchent : la jauge est recalculée chaque minute.
        _clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        _clock.Tick += (_, _) => Rebuild();
    }

    public void OpenView()
    {
        if (++_openViews == 1) _clock.Start();
        Refresh();
    }

    public void CloseView()
    {
        if (--_openViews == 0)
        {
            _clock.Stop();
            _refreshPending = false;
            _sessions = [];
        }
    }

    /// <summary>Demande d'ouverture d'une conversation depuis le panneau.</summary>
    public event Action<string>? SessionOpenRequested;

    // ───────────── Jauge ─────────────

    [ObservableProperty] private double _gaugeSweep;
    [ObservableProperty] private string _gaugeText = "—";
    [ObservableProperty] private string _gaugeCaption = "—";
    [ObservableProperty] private string _gaugeDetail = "Calcul de la consommation…";
    [ObservableProperty] private string _gaugeKindLabel = string.Empty;
    [ObservableProperty] private bool _gaugeIsWarning;
    [ObservableProperty] private bool _hasGaugeValue;

    public string GaugeToolTip => $"Consommation · {GaugeKindLabel}\n{GaugeDetail}\nCliquer pour le détail (tokens, limites, conversations).";

    partial void OnGaugeDetailChanged(string value) => OnPropertyChanged(nameof(GaugeToolTip));
    partial void OnGaugeKindLabelChanged(string value) => OnPropertyChanged(nameof(GaugeToolTip));

    // ───────────── Panneau ─────────────

    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _updatedText = string.Empty;

    public ObservableCollection<UsageRowViewModel> Limits { get; } = [];
    [ObservableProperty] private bool _hasLimits;
    [ObservableProperty] private string _limitsNote = string.Empty;

    [ObservableProperty] private bool _hasCurrent;
    [ObservableProperty] private string _currentTitle = string.Empty;
    [ObservableProperty] private string _currentTokens = string.Empty;
    [ObservableProperty] private string _currentDetail = string.Empty;
    [ObservableProperty] private bool _hasCurrentContext;
    [ObservableProperty] private string _currentContextText = string.Empty;
    [ObservableProperty] private double _currentContextBar;
    [ObservableProperty] private bool _currentContextWarning;

    public ObservableCollection<UsageRowViewModel> Periods { get; } = [];
    [ObservableProperty] private string _estimateText = string.Empty;
    public ObservableCollection<UsageRowViewModel> TopSessions { get; } = [];
    public ObservableCollection<UsageRowViewModel> ByProject { get; } = [];
    public ObservableCollection<UsageRowViewModel> ByProvider { get; } = [];
    public ObservableCollection<UsageRowViewModel> Daily { get; } = [];
    [ObservableProperty] private bool _hasTopSessions;

    [ObservableProperty] private string _budgetText;
    [ObservableProperty] private string? _budgetError;
    public bool HasBudget => _settings.UsageTokenBudget is > 0;

    private void OnLimitReported(string providerId, UsageLimitEvent e)
    {
        _limits = UsageLimits.Merge(_limits, UsageLimits.FromEvent(providerId, e));
        _ = SaveLimitsAsync();
        Rebuild();
    }

    private async Task SaveLimitsAsync()
    {
        try
        {
            await _limitStore.SaveAsync(_limits);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non bloquant : l'état sera de nouveau annoncé au prochain tour.
        }
    }

    /// <summary>Relit l'historique en arrière-plan puis recalcule (les demandes rapprochées sont regroupées).</summary>
    [RelayCommand]
    public void Refresh()
    {
        if (_refreshing)
        {
            _refreshPending = true;
            return;
        }
        _refreshing = true;
        IsLoading = true;
        _ = RefreshSessionsAsync();
    }

    private async Task RefreshSessionsAsync()
    {
        try
        {
            var summaries = await _agents.LoadSummariesAsync();
            if (_openViews > 0) _sessions = summaries.Select(s => s.Usage).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Conserver le dernier relevé si le dossier est momentanément inaccessible.
        }
        finally
        {
            _refreshing = false;
            IsLoading = false;
            Rebuild();
            if (_refreshPending)
            {
                _refreshPending = false;
                Refresh();
            }
        }
    }

    private SessionUsage? CurrentUsage()
    {
        if (_agents.CurrentSession?.Record is not { } record)
            return null;
        // La conversation affichée peut avoir avancé depuis la dernière lecture de l'historique.
        return SessionUsage.From(record);
    }

    private IReadOnlyList<SessionUsage> SessionsWithCurrent(SessionUsage? current)
    {
        if (current is null)
            return _sessions;
        var list = _sessions.Where(s => s.SessionId != current.SessionId).ToList();
        if (current.Turns.Count > 0)
            list.Add(current);
        return list;
    }

    private string ProjectLabel(string key) =>
        key == UsageStatistics.StandaloneKey ? AgentPanelViewModel.StandaloneLabel : _agents.ProjectDisplayName(key);

    /// <summary>Recalcule la jauge et le panneau à partir des données en mémoire (sans relire les fichiers).</summary>
    private void Rebuild()
    {
        if (_openViews == 0) return;
        var now = DateTimeOffset.Now;
        var current = CurrentUsage();
        var sessions = SessionsWithCurrent(current);
        var providerId = _agents.CurrentSession?.Provider.Id ?? _agents.SelectedProvider?.Provider.Id;

        // Jauge.
        var gauge = UsageStatistics.Gauge(_limits, sessions, now, providerId, _settings.UsageTokenBudget, current);
        HasGaugeValue = gauge.Fraction is not null;
        GaugeSweep = gauge.Fraction is { } f ? Math.Clamp(f, 0, 1) * 360 : 0;
        GaugeText = gauge.Fraction is { } g ? Math.Round(Math.Min(g, 9.99) * 100).ToString("0", Fr) : "—";
        GaugeCaption = gauge.Caption;
        GaugeDetail = gauge.Detail;
        GaugeIsWarning = gauge.IsWarning;
        GaugeKindLabel = gauge.Kind switch
        {
            UsageGaugeKind.ReportedLimit => "limite d'usage annoncée par la CLI",
            UsageGaugeKind.Budget => "estimation selon votre budget",
            UsageGaugeKind.Context => "contexte de la conversation affichée",
            _ => "aucune limite connue",
        };

        var report = UsageStatistics.Build(sessions, now, top: 6);

        // Limites annoncées.
        Limits.Clear();
        foreach (var limit in _limits.Where(l => !l.IsExpired(now) || l.ObservedAt > now.AddDays(-1))
                     .OrderBy(l => l.ProviderId).ThenBy(l => l.LimitType))
        {
            var expired = limit.IsExpired(now);
            var projection = expired ? null : UsageStatistics.Project(limit, sessions.ToList(), now, report.TokensPerHour);
            var parts = new List<string> { UsageLimits.StatusLabel(limit.Status) };
            if (limit.ResetsAt is { } r)
                parts.Add(expired ? "fenêtre terminée" : $"réinitialisation {UsageStatistics.FormatReset(r, now)}");
            if (projection?.TimeToFull is { } full)
                parts.Add($"≈ limite atteinte dans {UsageStatistics.FormatDuration(full)} au rythme actuel");
            else if (projection?.ProjectedFraction is { } projected)
                parts.Add($"≈ {UsageStatistics.Percent(projected)} à la réinitialisation au rythme actuel");
            if (limit.IsUsingOverage)
                parts.Add("usage supplémentaire en cours");
            Limits.Add(new UsageRowViewModel
            {
                Label = $"{ConversationExport.ProviderLabel(limit.ProviderId)} · {UsageLimits.LimitLabel(limit.LimitType)}",
                Value = expired ? "—" : limit.KnownFraction is { } k ? UsageStatistics.Percent(k) : "non précisé",
                Fraction = expired ? 0 : limit.KnownFraction ?? 0,
                Secondary = string.Join(" · ", parts),
                IsWarning = !expired && (limit.IsWarning || limit.IsRejected || limit.KnownFraction >= 0.8),
            });
        }
        HasLimits = Limits.Count > 0;
        LimitsNote = HasLimits
            ? "Annoncé par la CLI au fil des tours (Claude Code). La part consommée n'est communiquée que lorsqu'elle approche de la limite."
            : "Aucune limite communiquée pour l'instant. Claude Code annonce sa limite pendant les tours ; Codex ne la communique pas en mode non interactif.";
        if (_settings.UsageTokenBudget is { } budget && budget > 0)
        {
            var projection = UsageStatistics.ProjectBudget(budget, report.LastFiveHours.Usage.Total, report.TokensPerHour);
            Limits.Add(new UsageRowViewModel
            {
                Label = "Budget personnel sur 5 h (estimation)",
                Value = "≈" + UsageStatistics.Percent(projection.Fraction),
                Fraction = projection.Fraction,
                Secondary = $"{UsageStatistics.FormatTokens(report.LastFiveHours.Usage.Total)} / {UsageStatistics.FormatTokens(budget)} jetons"
                            + (projection.TimeToFull is { } t ? $" · ≈ atteint dans {UsageStatistics.FormatDuration(t)}" : string.Empty),
                IsWarning = projection.Fraction >= 0.8,
            });
            HasLimits = true;
        }

        // Conversation affichée.
        HasCurrent = current is not null && current.Turns.Count > 0;
        if (current is not null)
        {
            CurrentTitle = current.Title;
            var total = current.Total;
            CurrentTokens = $"{UsageStatistics.FormatTokens(total.Total)} jetons";
            CurrentDetail = $"{current.Turns.Count} tour(s) · entrée {UsageStatistics.FormatTokens(total.InputTokens)} · cache {UsageStatistics.FormatTokens(total.CacheReadTokens + total.CacheCreationTokens)} · sortie {UsageStatistics.FormatTokens(total.OutputTokens)}"
                            + (current.CostUsd is { } c ? $" · coût estimé {UsageStatistics.FormatCost(c)}" : string.Empty);
            var ctx = current.LastContext;
            HasCurrentContext = ctx is { ContextTokens: not null, ContextWindow: > 0 };
            if (HasCurrentContext)
            {
                var fraction = (double)ctx!.ContextTokens!.Value / ctx.ContextWindow!.Value;
                CurrentContextText = $"Contexte : {UsageStatistics.FormatTokens(ctx.ContextTokens.Value)} / {UsageStatistics.FormatTokens(ctx.ContextWindow.Value)} ({UsageStatistics.Percent(fraction)})";
                CurrentContextBar = Math.Clamp(fraction, 0, 1) * 100;
                CurrentContextWarning = fraction >= 0.8;
            }
        }

        // Périodes.
        Periods.Clear();
        void Period(string label, UsageRow row) => Periods.Add(new UsageRowViewModel
        {
            Label = label,
            Value = $"{UsageStatistics.FormatTokens(row.Usage.Total)} jetons",
            Secondary = $"{row.Turns} tour(s) · {row.Sessions} conversation(s)" + (row.CostUsd is { } cost ? $" · {UsageStatistics.FormatCost(cost)}" : string.Empty),
        });
        Period("5 dernières heures", report.LastFiveHours);
        Period("Aujourd'hui", report.Today);
        Period("7 derniers jours", report.LastSevenDays);
        Period("Tout l'historique", report.AllTime);
        EstimateText = report.TokensPerHour > 0
            ? $"Rythme récent : ≈ {UsageStatistics.FormatTokens((long)report.TokensPerHour)} jetons par heure (5 dernières heures)."
            : "Aucune activité sur les 5 dernières heures.";

        // Conversations les plus consommatrices.
        var byId = sessions.ToDictionary(s => s.SessionId, StringComparer.Ordinal);
        var maxTop = report.TopSessions.Select(r => r.Usage.Total).DefaultIfEmpty(1).Max();
        TopSessions.Clear();
        foreach (var row in report.TopSessions)
        {
            var s = byId[row.Key];
            var project = s.IsStandalone ? AgentPanelViewModel.StandaloneLabel : _agents.ProjectDisplayName(s.WorkingDirectory);
            TopSessions.Add(new UsageRowViewModel
            {
                Id = s.SessionId,
                Label = s.Title,
                IncognitoNames = [s.Title, project],
                Secondary = $"{project} · {ConversationExport.ProviderLabel(s.ProviderId)} · {row.Turns} tour(s)"
                            + (row.CostUsd is { } c ? $" · {UsageStatistics.FormatCost(c)}" : string.Empty),
                Value = UsageStatistics.FormatTokens(row.Usage.Total),
                Fraction = (double)row.Usage.Total / Math.Max(1, maxTop),
            });
        }
        HasTopSessions = TopSessions.Count > 0;

        Fill(ByProject, report.ByProject, ProjectLabel, maskLabel: true);
        Fill(ByProvider, report.ByProvider, ConversationExport.ProviderLabel);

        Daily.Clear();
        var maxDay = report.Daily.Select(d => d.Usage.Total).DefaultIfEmpty(1).Max();
        foreach (var day in report.Daily)
        {
            var date = DateTime.ParseExact(day.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            Daily.Add(new UsageRowViewModel
            {
                Label = date.ToString("ddd dd/MM", Fr),
                Value = day.Usage.Total > 0 ? UsageStatistics.FormatTokens(day.Usage.Total) : "—",
                Fraction = (double)day.Usage.Total / Math.Max(1, maxDay),
            });
        }

        UpdatedText = $"Mis à jour à {now.ToLocalTime():HH:mm}";
    }

    private static void Fill(ObservableCollection<UsageRowViewModel> target, IReadOnlyList<UsageRow> rows, Func<string, string> label, bool maskLabel = false)
    {
        target.Clear();
        var max = rows.Select(r => r.Usage.Total).DefaultIfEmpty(1).Max();
        foreach (var row in rows.Take(6))
            target.Add(new UsageRowViewModel
            {
                Label = label(row.Key),
                IncognitoNames = maskLabel ? [label(row.Key)] : [],
                Value = UsageStatistics.FormatTokens(row.Usage.Total),
                Secondary = $"{row.Turns} tour(s) · {row.Sessions} conversation(s)" + (row.CostUsd is { } c ? $" · {UsageStatistics.FormatCost(c)}" : string.Empty),
                Fraction = (double)row.Usage.Total / Math.Max(1, max),
            });
    }

    [RelayCommand]
    private void OpenSession(UsageRowViewModel? row)
    {
        if (row?.Id is { } id)
            SessionOpenRequested?.Invoke(id);
    }

    [RelayCommand]
    private void ApplyBudget()
    {
        BudgetError = UsageStatistics.TryParseTokenCount(BudgetText, out var budget);
        if (BudgetError is not null)
            return;
        _settings.UsageTokenBudget = budget;
        BudgetText = budget.ToString("N0", Fr);
        _saveSettings();
        OnPropertyChanged(nameof(HasBudget));
        Rebuild();
    }

    [RelayCommand]
    private void ClearBudget()
    {
        _settings.UsageTokenBudget = null;
        BudgetText = string.Empty;
        BudgetError = null;
        _saveSettings();
        OnPropertyChanged(nameof(HasBudget));
        Rebuild();
    }
}
