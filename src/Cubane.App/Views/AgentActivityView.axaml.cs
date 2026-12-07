using Avalonia.Controls;
using Avalonia.Interactivity;
using Cubane.App.ViewModels;

namespace Cubane.App.Views;

public partial class AgentActivityView : UserControl
{
    public AgentActivityView() => InitializeComponent();

    public event Action<SessionWorkViewModel>? SessionSelected;

    private void OnSessionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SessionWorkViewModel session })
            SessionSelected?.Invoke(session);
    }
}
