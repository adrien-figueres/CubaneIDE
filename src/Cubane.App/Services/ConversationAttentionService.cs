using Avalonia.Threading;
using Cubane.App.ViewModels;
using Cubane.Core.Agents;

namespace Cubane.App.Services;

/// <summary>Accusés de lecture et rappels internes indépendants de la présentation des conversations.</summary>
public sealed class ConversationAttentionService : IDisposable
{
    private readonly MainWindowViewModel _vm;
    private readonly string _path;
    private readonly ConversationAttention _attention;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool _refreshing, _pending, _disposed, _reminderActive;
    private HashSet<string> _unread = [];
    private readonly HashSet<string> _completed = [];
    public Func<bool>? IsConversationVisible { get; set; }
    public event Action<int, bool, string?>? Changed;
    public int ReminderMinutes => _attention.ReminderMinutes;
    public DateTimeOffset? LastReminder => _attention.LastReminder;

    public ConversationAttentionService(MainWindowViewModel vm)
    {
        _vm = vm;
        _path = Path.Combine(vm.ConfigurationDirectory, "agents", "reading.json");
        _attention = ConversationAttention.Load(_path);
        _timer.Tick += OnTick;
        vm.Agents.TurnFinished += OnFinished;
        vm.Agents.PropertyChanged += OnAgentChanged;
        vm.Projects.CollectionChanged += OnProjectsChanged;
        _timer.Start();
    }
    private void OnTick(object? sender, EventArgs e) => _ = RefreshAsync();
    private void OnFinished(AgentSession session) => _ = RefreshAsync();
    private void OnAgentChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AgentPanelViewModel.CurrentSession) or nameof(AgentPanelViewModel.RunningCount)) _ = RefreshAsync();
    }
    private void OnProjectsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.NewItems is not null)
            foreach (ProjectItemViewModel project in e.NewItems) project.ApplyAttention(_unread, _completed);
    }
    private void ApplyAttention()
    {
        foreach (var project in _vm.Projects) project.ApplyAttention(_unread, _completed);
    }
    public async Task SetReminderMinutesAsync(int minutes)
    {
        _attention.ReminderMinutes = Math.Clamp(minutes, 0, 10080);
        _attention.LastReminder = null;
        _reminderActive = false;
        await RefreshAsync();
    }
    public async Task RefreshAsync()
    {
        if (_disposed) return;
        if (_refreshing) { _pending = true; return; }
        _refreshing = true;
        try
        {
            var summaries = await _vm.Agents.LoadSummariesAsync();
            if (_disposed) return;
            var unread = new List<DateTimeOffset>();
            _unread = [];
            _completed.Clear();
            foreach (var (usage, outcome) in summaries)
            {
                var id = usage.SessionId;
                if (outcome is null || _vm.Agents.IsSessionRunning(id)) continue;
                if (outcome.IsSuccessful) _completed.Add(id);
                if (id == _vm.Agents.CurrentSession?.Record.Id && IsConversationVisible?.Invoke() == true)
                    _attention.MarkRead(id, outcome.Time);
                if (_attention.IsUnread(id, outcome.Time)) { unread.Add(outcome.Time); _unread.Add(id); }
            }
            if (_attention.ReminderDue(unread, DateTimeOffset.Now))
            { _attention.LastReminder = DateTimeOffset.Now; _reminderActive = true; }
            if (unread.Count == 0) _reminderActive = false;
            ApplyAttention();
            await _attention.SaveAsync(_path);
            Changed?.Invoke(unread.Count, _reminderActive, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Changed?.Invoke(_unread.Count, _reminderActive, "Suivi de lecture non enregistré : " + e.Message); }
        finally
        {
            _refreshing = false;
            if (_pending && !_disposed) { _pending = false; _ = RefreshAsync(); }
        }
    }
    public void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        _vm.Agents.TurnFinished -= OnFinished;
        _vm.Agents.PropertyChanged -= OnAgentChanged;
        _vm.Projects.CollectionChanged -= OnProjectsChanged;
    }
}
