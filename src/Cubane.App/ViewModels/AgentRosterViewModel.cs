using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.Core.Agents;

namespace Cubane.App.ViewModels;

/// <summary>Agent affiché dans le volet « Agents » : session dont un tour tourne, ou sous-agent lancé par une session.</summary>
public partial class AgentRosterItemViewModel(string id, string sessionId, bool isSubAgent) : ObservableObject
{
    public string Id { get; } = id;
    /// <summary>Conversation à ouvrir pour suivre cet agent (la sienne, ou celle qui a lancé le sous-agent).</summary>
    public string SessionId { get; } = sessionId;
    public bool IsSubAgent { get; } = isSubAgent;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _context = string.Empty;
    [ObservableProperty] private string _stateText = string.Empty;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private string? _lastAction;
    [ObservableProperty] private string? _task;
    [ObservableProperty] private string? _currentTodo;
    [ObservableProperty] private IReadOnlyList<string> _recentActions = [];
    [ObservableProperty] private IBrush _badgeBrush = Brushes.Gray;
    [ObservableProperty] private IBrush _badgeTextBrush = Brushes.White;
    [ObservableProperty] private string _badge = string.Empty;
    [ObservableProperty] private bool _isSelected;

    public string KindText => IsSubAgent ? "Sous-agent" : "Agent";
    public bool HasLastAction => !string.IsNullOrEmpty(LastAction);
    public bool HasTask => !string.IsNullOrEmpty(Task);
    public bool HasCurrentTodo => !string.IsNullOrEmpty(CurrentTodo);
    public bool HasRecentActions => RecentActions.Count > 0;
    public string AccessibleName => $"{KindText} {Name}, {StateText}";

    partial void OnLastActionChanged(string? value) => OnPropertyChanged(nameof(HasLastAction));
    partial void OnTaskChanged(string? value) => OnPropertyChanged(nameof(HasTask));
    partial void OnCurrentTodoChanged(string? value) => OnPropertyChanged(nameof(HasCurrentTodo));
    partial void OnRecentActionsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasRecentActions));
    partial void OnNameChanged(string value) => OnPropertyChanged(nameof(AccessibleName));
    partial void OnStateTextChanged(string value) => OnPropertyChanged(nameof(AccessibleName));
}

/// <summary>
/// Volet « Agents » à droite de la fenêtre : il apparaît seul quand au moins deux agents travaillent en même temps
/// (plusieurs conversations en cours, ou une conversation et ses sous-agents), reste tant qu'un agent travaille et se
/// referme quand tous ont fini. Un clic sur un agent montre sa consigne et ses dernières actions.
/// </summary>
public partial class AgentRosterViewModel : ObservableObject
{
    /// <summary>Longueur maximale de la consigne affichée (le reste est dans la conversation).</summary>
    private const int MaxTaskLength = 800;

    private int _dismissedAt = -1;

    public ObservableCollection<AgentRosterItemViewModel> Items { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private AgentRosterItemViewModel? _selected;

    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private string _header = "Agents";

    public bool HasSelection => Selected is not null;

    /// <summary>Ouvre la conversation d'un agent (fourni par le panneau des agents).</summary>
    public Action<string>? OpenSession { get; set; }
    public Action<string, string>? OpenSubAgent { get; set; }

    /// <summary>Description d'une session vivante, transmise par le panneau des agents.</summary>
    public sealed record Source(string SessionId, string Title, string Context, string ProviderName, string ProviderColor,
        bool IsRunning, AgentWorkSnapshot Work, string? Prompt, IReadOnlyList<string> Actions);

    public void Update(IReadOnlyList<Source> sessions)
    {
        var next = new List<AgentRosterItemViewModel>();
        foreach (var s in sessions)
        {
            var (badge, text) = ChipBrushes(s.ProviderColor);
            if (s.IsRunning)
            {
                var item = Find(s.SessionId) ?? new AgentRosterItemViewModel(s.SessionId, s.SessionId, isSubAgent: false);
                item.Name = s.Title;
                item.Context = s.Context;
                item.Badge = s.ProviderName;
                item.BadgeBrush = badge;
                item.BadgeTextBrush = text;
                item.IsActive = true;
                item.StateText = s.Work.RunningSubAgents > 0
                    ? $"En cours · {s.Work.RunningSubAgents} sous-agent{(s.Work.RunningSubAgents > 1 ? "s" : "")}"
                    : "En cours";
                item.Task = Shorten(s.Prompt);
                item.CurrentTodo = s.Work.CurrentTodo?.Title;
                item.RecentActions = s.Actions;
                item.LastAction = s.Actions.Count > 0 ? s.Actions[^1] : null;
                next.Add(item);
            }
            foreach (var sub in s.Work.SubAgents)
            {
                // Les sous-agents d'une conversation terminée ne sont plus montrés : ils ne travaillent plus.
                if (!s.IsRunning && !sub.IsActive) continue;
                var id = s.SessionId + "/" + sub.Id;
                var item = Find(id) ?? new AgentRosterItemViewModel(id, s.SessionId, isSubAgent: true);
                item.Name = sub.Title;
                item.Context = $"↳ {s.Title}";
                item.Badge = sub.Detail ?? "Sous-agent";
                item.BadgeBrush = badge;
                item.BadgeTextBrush = text;
                item.IsActive = sub.IsActive;
                item.StateText = AgentWork.StateLabel(sub) + (sub.Actions > 0 ? $" · {sub.Actions} action{(sub.Actions > 1 ? "s" : "")}" : string.Empty);
                item.Task = Shorten(sub.Prompt);
                item.CurrentTodo = null;
                item.RecentActions = sub.RecentActions;
                item.LastAction = sub.IsActive ? sub.LastAction : null;
                next.Add(item);
            }
        }

        // Synchronisation sans recréer les lignes (la sélection et le défilement sont conservés).
        for (var i = 0; i < next.Count; i++)
        {
            var at = Items.IndexOf(next[i]);
            if (at < 0) Items.Insert(i, next[i]);
            else if (at != i) Items.Move(at, i);
        }
        while (Items.Count > next.Count) Items.RemoveAt(Items.Count - 1);
        if (Selected is not null && !Items.Contains(Selected)) Selected = null;

        var active = Items.Count(i => i.IsActive);
        Header = active == 0 ? "Agents" : $"Agents · {active} en cours";
        if (active == 0)
        {
            IsVisible = false;
            _dismissedAt = -1;
        }
        else if (active >= 2 && active > _dismissedAt)
        {
            IsVisible = true;
            _dismissedAt = -1;
        }
    }

    private AgentRosterItemViewModel? Find(string id) => Items.FirstOrDefault(i => i.Id == id);

    partial void OnSelectedChanged(AgentRosterItemViewModel? oldValue, AgentRosterItemViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
    }

    [RelayCommand]
    private void Select(AgentRosterItemViewModel? item)
    {
        if (item is { IsSubAgent: true })
        {
            Selected = null;
            OpenSubAgent?.Invoke(item.SessionId, item.Id[(item.SessionId.Length + 1)..]);
            return;
        }
        Selected = ReferenceEquals(item, Selected) ? null : item;
    }

    /// <summary>Ferme le volet ; il revient seul si un agent de plus se met à travailler.</summary>
    [RelayCommand]
    private void Close()
    {
        _dismissedAt = Items.Count(i => i.IsActive);
        IsVisible = false;
    }

    [RelayCommand]
    private void Open(AgentRosterItemViewModel? item)
    {
        if ((item ?? Selected) is { } target) OpenSession?.Invoke(target.SessionId);
    }

    private static string? Shorten(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        return text.Length <= MaxTaskLength ? text : text[..MaxTaskLength].TrimEnd() + "…";
    }

    private static (IBrush Badge, IBrush Text) ChipBrushes(string color) =>
        (new ImmutableSolidColorBrush(Color.Parse(color)),
         new ImmutableSolidColorBrush(Color.Parse(Cubane.Core.Settings.AgentSettingsRules.LabelTextColor(color))));
}
