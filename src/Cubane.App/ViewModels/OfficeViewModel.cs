using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.App.Services;
using Cubane.Core.Office;

namespace Cubane.App.ViewModels;

/// <summary>Sous-agent en cours, debout près du poste de la conversation qui l'a lancé.</summary>
public sealed record OfficeHelper(string Id, string Name, string State, string? LastAction);

/// <summary>Agent présent dans le bureau : une conversation, telle qu'elle est affichée (noms déjà masqués en mode incognito).</summary>
public sealed record OfficeWorker(string Id, string Title, string Project, string Provider, string Color, OfficeAgentState State, string Age,
    string? CurrentTodo, string? Task, IReadOnlyList<string> RecentActions, IReadOnlyList<OfficeHelper> Helpers)
{
    public string StateText => State switch
    {
        OfficeAgentState.Working => "Au travail",
        OfficeAgentState.Waiting => $"Réponse à lire · {Age}",
        _ => $"En pause · {Age}",
    };
    public bool IsWorking => State == OfficeAgentState.Working;
    public bool IsWaiting => State == OfficeAgentState.Waiting;
    public bool HasCurrentTodo => !string.IsNullOrEmpty(CurrentTodo);
    public bool HasTask => !string.IsNullOrEmpty(Task);
    public bool HasRecentActions => RecentActions.Count > 0;
    public bool HasHelpers => Helpers.Count > 0;
    public bool HasNoDetails => !HasCurrentTodo && !HasTask && !HasRecentActions && !HasHelpers;
    public string NoDetailsText => IsWorking ? "Aucune action pour l'instant." : "Aucun tour en cours. Ouvrez la conversation pour relire les échanges.";

    public bool SameAs(OfficeWorker other) => this with { RecentActions = [], Helpers = [] } == other with { RecentActions = [], Helpers = [] }
        && RecentActions.SequenceEqual(other.RecentActions) && Helpers.SequenceEqual(other.Helpers);
}

/// <summary>
/// Vue « Bureau » : les projets sont des pièces et les conversations récentes des personnes à leur poste. Tout vient de la
/// liste des conversations et du suivi des agents déjà en place ; rien n'est lancé ni supposé.
/// </summary>
public sealed partial class OfficeViewModel(MainWindowViewModel main) : ObservableObject
{
    /// <summary>Au-delà, une conversation en pause n'occupe plus de poste.</summary>
    public static readonly TimeSpan RecentPeriod = TimeSpan.FromDays(14);

    private readonly OfficePlanner _planner = new();
    private Dictionary<string, OfficeWorker> _workers = new(StringComparer.Ordinal);
    private Dictionary<string, ProjectSessionItemViewModel> _sessions = new(StringComparer.Ordinal);
    private IReadOnlyList<OfficeProject> _projects = [];

    public OfficePlan Plan { get; private set; } = new OfficePlanner().Update([]);
    public IReadOnlyDictionary<string, OfficeWorker> Workers => _workers;
    /// <summary>Nom affiché de chaque pièce.</summary>
    public IReadOnlyDictionary<string, string> RoomNames { get; private set; } = new Dictionary<string, string>();

    /// <summary>Le plan ou les personnes ont changé. Vrai si le bâtiment lui-même est à redessiner.</summary>
    public event Action<bool>? Changed;
    /// <summary>Demande de se rendre auprès d'une personne.</summary>
    public event Action<string>? VisitRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private OfficeWorker? _selected;
    [ObservableProperty] private string _summary = string.Empty;
    [ObservableProperty] private string? _hiddenText;
    [ObservableProperty] private bool _isEmpty = true;

    public bool HasSelection => Selected is not null;
    public bool AnimationsAllowed => Views.ConversationBackdrop.SystemAllowsAnimation();

    /// <summary>Relit les conversations et leur activité ; ne signale un changement que s'il y en a un.</summary>
    public void Refresh()
    {
        var incognito = IncognitoMode.Current;
        var limit = DateTimeOffset.Now - RecentPeriod;
        var roster = main.Agents.Roster.Items.ToList();
        var workers = new Dictionary<string, OfficeWorker>(StringComparer.Ordinal);
        var sessions = new Dictionary<string, ProjectSessionItemViewModel>(StringComparer.Ordinal);
        var projects = new List<OfficeProject>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var project in main.Projects)
        {
            var agents = new List<OfficeAgent>();
            foreach (var session in project.Sessions)
            {
                var active = roster.FirstOrDefault(i => !i.IsSubAgent && i.SessionId == session.Id);
                var helpers = roster.Where(i => i.IsSubAgent && i.IsActive && i.SessionId == session.Id)
                    .Select(i => new OfficeHelper(i.Id[(session.Id.Length + 1)..], incognito.Display(i.Name), i.StateText, Visible(i.LastAction))).ToList();
                var state = session.IsRunning || active is not null ? OfficeAgentState.Working
                    : session.IsUnread ? OfficeAgentState.Waiting : OfficeAgentState.Idle;
                if (state == OfficeAgentState.Idle && helpers.Count == 0 && session.Updated < limit) continue;
                sessions[session.Id] = session;
                workers[session.Id] = new(session.Id, incognito.Display(session.Title), incognito.Display(project.Name), session.ProviderLabel, session.ProviderColor,
                    state, session.Age, Visible(active?.CurrentTodo, whole: true), Visible(active?.Task, whole: true),
                    [.. (active?.RecentActions ?? []).Reverse().Select(a => Visible(a)!)], helpers);
                agents.Add(new(session.Id, state, session.Updated) { Helpers = [.. helpers.Take(OfficeSeat.MaxHelpers).Select(h => h.Id)] });
            }
            if (agents.Count == 0) continue;
            projects.Add(new(project.SectionKey, agents));
            names[project.SectionKey] = incognito.Display(project.Name);
        }

        var building = projects.Count != _projects.Count || !projects.Zip(_projects).All(p => Same(p.First, p.Second));
        var changed = building || workers.Any(w => !_workers.TryGetValue(w.Key, out var old) || !old.SameAs(w.Value))
            || names.Any(n => RoomNames.GetValueOrDefault(n.Key) != n.Value);
        _sessions = sessions;
        if (!changed) return;
        _workers = workers;
        RoomNames = names;
        if (building)
        {
            _projects = projects;
            Plan = _planner.Update(projects);
        }
        if (Selected is { } selected) Selected = workers.GetValueOrDefault(selected.Id);
        IsEmpty = workers.Count == 0;
        Summary = Describe(workers.Values);
        var hidden = Plan.Rooms.Sum(r => r.HiddenAgents);
        HiddenText = (hidden, Plan.HiddenProjects) switch
        {
            (0, 0) => null,
            (_, 0) => $"{hidden} conversation{(hidden > 1 ? "s" : "")} sans poste, faute de place",
            _ => $"{Plan.HiddenProjects} projet{(Plan.HiddenProjects > 1 ? "s" : "")} sans pièce, faute de place",
        };
        Changed?.Invoke(building);
    }

    private static string Describe(IEnumerable<OfficeWorker> workers)
    {
        var counts = workers.CountBy(w => w.State).ToDictionary();
        var parts = new List<string>();
        if (counts.GetValueOrDefault(OfficeAgentState.Working) is > 0 and var working) parts.Add($"{working} au travail");
        if (counts.GetValueOrDefault(OfficeAgentState.Waiting) is > 0 and var waiting) parts.Add($"{waiting} à lire");
        if (counts.GetValueOrDefault(OfficeAgentState.Idle) is > 0 and var idle) parts.Add($"{idle} en pause");
        return string.Join(" · ", parts);
    }

    // En incognito, une action ne garde que le nom de l'outil : le reste cite des fichiers et des commandes.
    private static string? Visible(string? text, bool whole = false) =>
        !IncognitoMode.Current.IsEnabled || text is null ? text : whole ? null : text.Split(" · ")[0];

    private static bool Same(OfficeProject a, OfficeProject b) => a.Key == b.Key && a.Agents.Count == b.Agents.Count
        && a.Agents.Zip(b.Agents).All(p => p.First.Id == p.Second.Id && p.First.State == p.Second.State && p.First.Updated == p.Second.Updated
            && p.First.Helpers.SequenceEqual(p.Second.Helpers));

    public void Select(string? id) => Selected = id is null ? null : _workers.GetValueOrDefault(id);

    [RelayCommand] private void CloseCard() => Selected = null;

    /// <summary>Ouvre la conversation comme depuis la liste de gauche.</summary>
    [RelayCommand]
    private async Task Open(OfficeWorker? worker)
    {
        if ((worker ?? Selected) is { } target && _sessions.TryGetValue(target.Id, out var session))
            await main.OpenProjectSessionCommand.ExecuteAsync(session);
    }

    [RelayCommand]
    private void OpenHelper(OfficeHelper? helper)
    {
        if (helper is not null && Selected is { } selected) main.Agents.Roster.OpenSubAgent?.Invoke(selected.Id, helper.Id);
    }

    [RelayCommand]
    private void Visit(OfficeWorker? worker)
    {
        if ((worker ?? Selected) is { } target) VisitRequested?.Invoke(target.Id);
    }

    /// <summary>Passe au suivant : ceux qui travaillent, puis les réponses à lire, puis les autres, dans l'ordre des postes.</summary>
    [RelayCommand]
    private void Next()
    {
        var order = Plan.Rooms.SelectMany(r => r.Seats).Where(s => s.Agent is not null).Select(s => s.Agent!)
            .OrderBy(a => a.State switch { OfficeAgentState.Working => 0, OfficeAgentState.Waiting => 1, _ => 2 }).Select(a => a.Id).ToList();
        if (order.Count == 0) return;
        var id = order[(order.IndexOf(Selected?.Id ?? string.Empty) + 1) % order.Count];
        Select(id);
        VisitRequested?.Invoke(id);
    }
}
