using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cubane.App.ViewModels;

public partial class MainWindowViewModel
{
    private readonly HashSet<string> _selectedConversationIds = new(StringComparer.Ordinal);
    private string? _conversationSelectionAnchor;

    [ObservableProperty] private bool _isConversationSelectionMode;

    public bool HasSelectedConversations => _selectedConversationIds.Count > 0;
    public string ConversationSelectionLabel => _selectedConversationIds.Count switch
    {
        0 => "Aucune sélection",
        1 => "1 conversation sélectionnée",
        var count => $"{count} conversations sélectionnées",
    };

    [RelayCommand]
    private void StartConversationSelection()
    {
        IsConversationSelectionMode = true;
        UpdateConversationSelection();
    }

    [RelayCommand]
    private void CancelConversationSelection()
    {
        IsConversationSelectionMode = false;
        _selectedConversationIds.Clear();
        _conversationSelectionAnchor = null;
        UpdateConversationSelection();
    }

    [RelayCommand]
    private Task ActivateConversationRow(ProjectSessionItemViewModel item)
    {
        if (IsConversationSelectionMode)
        {
            ToggleConversationSelection(item);
            return Task.CompletedTask;
        }
        return OpenProjectSessionCommand.ExecuteAsync(item);
    }

    [RelayCommand]
    private void ToggleConversationSelection(ProjectSessionItemViewModel item)
    {
        _conversationSelectionAnchor = item.Id;
        if (!_selectedConversationIds.Remove(item.Id))
            _selectedConversationIds.Add(item.Id);
        UpdateConversationSelection();
    }

    public void SelectConversationRange(ProjectSessionItemViewModel item)
    {
        var visible = Projects.Where(p => p.MatchesSearch && p.ShowSessions)
            .SelectMany(p => p.VisibleRows.OfType<ProjectSessionItemViewModel>())
            .Select(s => s.Id).ToList();
        var target = visible.IndexOf(item.Id);
        if (target < 0)
            return;
        var anchor = visible.IndexOf(_conversationSelectionAnchor ?? string.Empty);
        if (anchor < 0)
        {
            anchor = target;
            _conversationSelectionAnchor = item.Id;
        }
        IsConversationSelectionMode = true;
        for (var i = Math.Min(anchor, target); i <= Math.Max(anchor, target); i++)
            _selectedConversationIds.Add(visible[i]);
        UpdateConversationSelection();
    }

    [RelayCommand]
    private void ToggleProjectConversationSelection(ProjectItemViewModel project)
    {
        var ids = project.Sessions.Select(s => s.Id);
        if (project.ConversationSelectionState == true)
            _selectedConversationIds.ExceptWith(ids);
        else
            _selectedConversationIds.UnionWith(ids);
        UpdateConversationSelection();
    }

    private void UpdateConversationSelection()
    {
        foreach (var project in Projects)
        {
            var selected = 0;
            foreach (var session in project.Sessions)
            {
                session.IsSelectedForDeletion = _selectedConversationIds.Contains(session.Id);
                if (session.IsSelectedForDeletion)
                    selected++;
            }
            project.ConversationSelectionState = selected == 0 ? false : selected == project.Sessions.Count ? true : null;
        }
        OnPropertyChanged(nameof(HasSelectedConversations));
        OnPropertyChanged(nameof(ConversationSelectionLabel));
    }

    [RelayCommand]
    private async Task DeleteSelectedConversations()
    {
        if (_selectedConversationIds.Count == 0)
            return;
        var requested = _selectedConversationIds.ToArray();
        var deleted = await Agents.DeleteSelectedSessionsAsync(requested);
        if (deleted.Count == 0)
            return;
        _selectedConversationIds.ExceptWith(deleted);
        if (_selectedConversationIds.Count == 0)
            CancelConversationSelection();
        else
            UpdateConversationSelection();
        StatusMessage = deleted.Count == 1
            ? "1 conversation supprimée"
            : $"{deleted.Count} conversations supprimées";
    }
}
