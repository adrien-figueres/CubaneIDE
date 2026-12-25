using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.Core.Agents;

namespace Cubane.App.ViewModels;

/// <summary>Ligne d'un travail lancé par un agent (sous-agent, tâche, commande en arrière-plan).</summary>
public partial class AgentWorkItemViewModel : ObservableObject
{
    public AgentWorkItemViewModel(AgentWorkItem item) => Item = item;

    public AgentWorkItem Item { get; private set; }

    public string Glyph => AgentWork.StateGlyph(Item.State);
    public string Title => Item.Title;
    public bool IsRunning => Item.State == AgentWorkState.Running;

    /// <summary>Faux quand le tour qui a écrit cette étape est fini : une étape restée « en cours » n'est plus mise en avant.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAsRunning))]
    private bool _isLive = true;

    public bool ShowAsRunning => IsRunning && IsLive;
    public bool IsDone => Item.State == AgentWorkState.Completed;
    public bool IsFailed => Item.State == AgentWorkState.Failed;
    public string StateText => AgentWork.StateLabel(Item);

    /// <summary>Seconde ligne : type de sous-agent, nombre d'actions, dernière action, durée.</summary>
    public string Meta
    {
        get
        {
            var parts = new List<string>();
            if (Item.Kind != AgentWorkKind.Todo)
                parts.Add(StateText);
            if (Item.Kind == AgentWorkKind.SubAgent && Item.Detail is { } type)
                parts.Add(type);
            if (Item.Actions > 0)
                parts.Add(Item.Actions == 1 ? "1 action" : $"{Item.Actions} actions");
            if (Elapsed is { } elapsed)
                parts.Add(elapsed);
            return string.Join(" · ", parts);
        }
    }

    public bool HasMeta => Meta.Length > 0;
    public string? LastAction => IsRunning ? Item.LastAction : null;
    public bool HasLastAction => LastAction is not null;
    [ObservableProperty] private bool _isViewed;
    public bool IsSubAgent => Item.Kind == AgentWorkKind.SubAgent;

    private DateTimeOffset _now = DateTimeOffset.Now;

    private string? Elapsed => Item.Started is { } start && (Item.Ended is not null || IsRunning)
        ? TurnActivity.FormatRunning((Item.Ended ?? _now) - start)
        : null;

    public string ToolTip => Item.Kind switch
    {
        AgentWorkKind.SubAgent => $"Sous-agent : {Item.Title}\nÉtat : {StateText}" +
                                  (Item.LastAction is { } a ? $"\nDernière action : {a}" : string.Empty),
        AgentWorkKind.BackgroundCommand => $"Commande en arrière-plan : {Item.Detail ?? Item.Title}\nÉtat : {StateText}" +
                                           (Item.State == AgentWorkState.Detached
                                               ? "\nLa CLI ne rapporte pas la fin de cette commande pendant le tour."
                                               : string.Empty),
        _ => $"Tâche : {Item.Title}\nÉtat : {StateText}",
    };

    public string AccessibleName => $"{Item.Title}, {StateText}";

    public void Update(AgentWorkItem item)
    {
        Item = item;
        OnPropertyChanged(string.Empty);
    }

    public void Tick(DateTimeOffset now)
    {
        _now = now;
        if (IsRunning)
            OnPropertyChanged(nameof(Meta));
    }
}

/// <summary>Travaux d'une session : sous-agents, liste de tâches, commandes en arrière-plan.</summary>
public partial class AgentWorkViewModel : ObservableObject
{
    [ObservableProperty] private bool _isExpanded;

    public AgentWorkSnapshot Snapshot { get; private set; } = AgentWorkSnapshot.Empty;

    public ObservableCollection<AgentWorkItemViewModel> SubAgents { get; } = [];
    public ObservableCollection<AgentWorkItemViewModel> Todos { get; } = [];
    public ObservableCollection<AgentWorkItemViewModel> Commands { get; } = [];

    public bool IsEmpty => Snapshot.IsEmpty;
    public bool HasWork => !Snapshot.IsEmpty;
    public bool HasSubAgents => SubAgents.Count > 0;
    public bool HasTodos => Todos.Count > 0;
    public bool HasCommands => Commands.Count > 0;
    public bool HasActivity => Snapshot.HasActivity;
    public string Summary => Snapshot.Summary;
    public string TodosHeader => $"Tâches · {Snapshot.CompletedTodos}/{Snapshot.Todos.Count}";
    public string SubAgentsHeader => $"Sous-agents · {Snapshot.SubAgents.Count}";
    public string CommandsHeader => $"Commandes en arrière-plan · {Snapshot.BackgroundCommands.Count}";

    /// <summary>Tâche en cours, rappelée dans l'en-tête replié.</summary>
    public string? CurrentTodo => Snapshot.CurrentTodo?.Title;
    public bool HasCurrentTodo => CurrentTodo is not null;
    public string ExpandGlyph => IsExpanded ? "▾" : "▸";
    public string ExpandToolTip => IsExpanded ? "Replier le suivi des tâches" : "Afficher les sous-agents, tâches et commandes lancés par l'agent";

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ExpandGlyph));
        OnPropertyChanged(nameof(ExpandToolTip));
    }

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    public void Update(AgentWorkSnapshot snapshot)
    {
        Snapshot = snapshot;
        Sync(SubAgents, snapshot.SubAgents);
        Sync(Todos, snapshot.Todos);
        // Tour fini : une tâche laissée « en cours » n'est plus mise en avant.
        foreach (var todo in Todos)
            todo.IsLive = snapshot.TurnRunning;
        Sync(Commands, snapshot.BackgroundCommands);
        OnPropertyChanged(string.Empty);
    }

    public void Tick(DateTimeOffset now)
    {
        foreach (var item in SubAgents)
            item.Tick(now);
        foreach (var item in Commands)
            item.Tick(now);
    }

    /// <summary>Met à jour les lignes en place (pas de clignotement ni de perte de défilement).</summary>
    internal static void Sync(ObservableCollection<AgentWorkItemViewModel> target, IReadOnlyList<AgentWorkItem> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (i < target.Count)
            {
                if (target[i].Item != items[i])
                    target[i].Update(items[i]);
            }
            else
                target.Add(new AgentWorkItemViewModel(items[i]));
        }
        while (target.Count > items.Count)
            target.RemoveAt(target.Count - 1);
    }
}

/// <summary>Une session dans la vue « Activité des agents ».</summary>
public partial class SessionWorkViewModel(string sessionId) : ObservableObject
{
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _projectName = string.Empty;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isCurrent;

    public string SessionId { get; } = sessionId;
    public AgentWorkViewModel Work { get; } = new() { IsExpanded = true };
    public string StateText => IsRunning ? "Tour en cours" : "Tour terminé";
    public string AccessibleName => $"{Title}, projet {ProjectName}, {StateText}";

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(AccessibleName));
    }
}
