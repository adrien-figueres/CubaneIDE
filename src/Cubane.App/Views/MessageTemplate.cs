using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Cubane.App.ViewModels;

namespace Cubane.App.Views;

/// <summary>Ne matérialise que le contenu utile de chaque ligne du fil virtualisé.</summary>
public sealed class MessageTemplate : IDataTemplate
{
    public IDataTemplate Activity { get; set; } = null!;
    public IDataTemplate Request { get; set; } = null!;
    public IDataTemplate Response { get; set; } = null!;
    public IDataTemplate Summary { get; set; } = null!;
    public IDataTemplate Detail { get; set; } = null!;

    public bool Match(object? data) => data is AgentMessageViewModel;

    public Control? Build(object? data) => data is AgentMessageViewModel message
        ? (message.IsActivity ? Activity : message.IsUser ? Request : message.IsAssistant ? Response
            : message.IsQuietSummary ? Summary : Detail).Build(data)
        : null;
}
