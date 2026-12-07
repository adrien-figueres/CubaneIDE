using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Cubane.App.Views;

public partial class UsageView : UserControl
{
    public UsageView() => InitializeComponent();

    /// <summary>Une conversation a été choisie : la fenêtre ferme le panneau.</summary>
    public event Action? SessionChosen;

    private void OnSessionClick(object? sender, RoutedEventArgs e) => SessionChosen?.Invoke();
}
