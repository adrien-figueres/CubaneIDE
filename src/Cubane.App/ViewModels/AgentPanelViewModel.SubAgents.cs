using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.Core.Agents;

namespace Cubane.App.ViewModels;

public partial class AgentPanelViewModel
{
    private readonly ObservableCollection<AgentMessageViewModel> _childMessages = [];
    private readonly Dictionary<string, AgentMessageViewModel> _childTools = new();
    private SubAgentThread? _childThread;
    private AgentMessageViewModel? _childStream;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewingSubAgent))]
    [NotifyPropertyChangedFor(nameof(DisplayedMessages))]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    private AgentWorkItemViewModel? _viewedSubAgent;

    public bool IsViewingSubAgent => ViewedSubAgent is not null;
    public ObservableCollection<AgentMessageViewModel> DisplayedMessages => IsViewingSubAgent ? _childMessages : Messages;
    public event Action? SubAgentOpened;

    private readonly Dictionary<(string Session, string Agent), string> _childDrafts = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendSubAgentCommand))]
    private string _subAgentPrompt = "";
    public bool CanWriteToSubAgent => ViewedSubAgent?.Item.IsActive == true &&
        CurrentSession is { IsBusy: true, SupportsSubAgentInput: true };
    public bool ShowSubAgentComposer => CanWriteToSubAgent || IsViewingSubAgent && SubAgentPrompt.Length > 0;
    public string SubAgentStatus => CanWriteToSubAgent ? "Transmission au prochain outil ou avant la fin de l’étape."
        : "Envoi indisponible. Vous pouvez copier votre brouillon.";

    private void RefreshSubAgentComposer()
    {
        OnPropertyChanged(nameof(CanWriteToSubAgent));
        OnPropertyChanged(nameof(ShowSubAgentComposer));
        OnPropertyChanged(nameof(SubAgentStatus));
        SendSubAgentCommand.NotifyCanExecuteChanged();
    }

    private bool CanSendSubAgent() => CanWriteToSubAgent && !string.IsNullOrWhiteSpace(SubAgentPrompt);

    [RelayCommand(CanExecute = nameof(CanSendSubAgent))]
    private void SendSubAgent()
    {
        if (!CanSendSubAgent() || ViewedSubAgent is not { } target || CurrentSession is not { } session) return;
        if (session.SendToSubAgent(target.Item.Id, SubAgentPrompt))
        {
            SubAgentPrompt = "";
            MessagesAppended?.Invoke(true);
        }
        RefreshSubAgentComposer();
    }

    [RelayCommand]
    private void OpenSubAgent(AgentWorkItemViewModel item)
    {
        var source = WorkSessions.FirstOrDefault(s => s.Work.SubAgents.Contains(item));
        if (source is null && Work.SubAgents.Contains(item))
            source = WorkSessions.FirstOrDefault(s => s.SessionId == CurrentSessionId);
        if (source is null) return;
        OpenSubAgentThread(source.SessionId, item.Item.Id);
    }

    private void OpenSubAgentThread(string sessionId, string id)
    {
        if (!_live.TryGetValue(sessionId, out var session)) return;
        if (session != CurrentSession) AttachSession(session);
        var item = WorkSessions.FirstOrDefault(s => s.SessionId == sessionId)?.Work.SubAgents
            .FirstOrDefault(a => a.Item.Id == id);
        if (item is null) return;
        ReturnToParent();
        _childThread = new SubAgentThread(id, item.Item.Prompt);
        _childMessages.Add(new AgentMessageViewModel(AgentMessageKind.User, "Agent principal",
            item.Item.Prompt ?? item.Title, item.Item.Started ?? DateTimeOffset.Now));
        foreach (var e in _childThread.Replay(session.Record.Events)) AppendChildMessage(e);
        if (session.SubAgentPartialText(id) is { Length: > 0 } partial)
            AppendChildMessage(new AssistantTextDeltaEvent(partial));
        ViewedSubAgent = item;
        SubAgentPrompt = _childDrafts.Remove((sessionId, id), out var draft) ? draft : "";
        RefreshSubAgentComposer();
        item.IsViewed = true;
        SubAgentOpened?.Invoke();
        MessagesAppended?.Invoke(true);
    }

    [RelayCommand]
    private void ReturnToParent()
    {
        if (ViewedSubAgent is null) return;
        if (CurrentSessionId is { } session && SubAgentPrompt.Length > 0)
            _childDrafts[(session, ViewedSubAgent.Item.Id)] = SubAgentPrompt;
        SubAgentPrompt = "";
        ViewedSubAgent.IsViewed = false;
        ViewedSubAgent = null;
        RefreshSubAgentComposer();
        _childThread = null;
        _childStream = null;
        _childMessages.Clear();
        _childTools.Clear();
        MessagesAppended?.Invoke(true);
    }

    private void AppendChildMessage(AgentEvent e)
    {
        if (e is SubAgentInputEvent input)
        {
            var bubble = _childMessages.LastOrDefault(m => m.SubAgentMessageId == input.MessageId);
            if (bubble is null)
            {
                bubble = new AgentMessageViewModel(AgentMessageKind.User, "Vous", input.Text, input.Time)
                    { SubAgentMessageId = input.MessageId };
                _childMessages.Add(bubble);
            }
            bubble.Delivery = input.Sent switch
            {
                true => "Transmis à Claude Code",
                false => "Non transmis",
                null when CurrentSession?.IsBusy == true => "En attente",
                _ => "Envoi non confirmé"
            };
            return;
        }
        if (e is UserPromptEvent request)
        {
            _childMessages.Add(new AgentMessageViewModel(AgentMessageKind.User, "Agent principal", request.Text, e.Time));
            return;
        }
        if (e is AssistantTextDeltaEvent)
        {
            if (_childStream is null)
            {
                _childStream = new AgentMessageViewModel(AgentMessageKind.Assistant, "Sous-agent", "", e.Time);
                _childMessages.Add(_childStream);
            }
            if (!_childFlushPosted)
            {
                _childFlushPosted = true;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    _childFlushPosted = false;
                    if (_childStream is not null && ViewedSubAgent is { } agent &&
                        CurrentSession?.SubAgentPartialText(agent.Item.Id) is { } text)
                        _childStream.Body = text;
                }, Avalonia.Threading.DispatcherPriority.Background);
            }
            return;
        }
        if (e is AssistantTextEvent full && _childStream is not null)
        {
            _childStream.Body = full.Text;
            _childStream = null;
            return;
        }
        if (e is ToolResultEvent result && _childTools.TryGetValue(result.ToolCallId, out var call))
        {
            call.Detail = result.Content;
            call.DetailIsError = result.IsError;
            return;
        }
        if (AgentMessageViewModel.From(e, "Sous-agent") is not { } message) return;
        if (message.ToolCallId is { } key) _childTools[key] = message;
        _childMessages.Add(message);
    }

    private bool _childFlushPosted;
}
