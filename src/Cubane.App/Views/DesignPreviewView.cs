using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Cubane.App.ViewModels;
using Cubane.Core.Design;

namespace Cubane.App.Views;

/// <summary>Rendu statique portable ; ne charge aucune classe ni événement du projet.</summary>
public sealed class DesignPreviewView : UserControl
{
    private ToolboxViewModel? _vm;
    public event Action<int>? ComponentSelected;
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.Changed -= Render;
        _vm = DataContext as ToolboxViewModel;
        if (_vm is not null) _vm.Changed += Render;
        Render();
    }

    private void Render()
    {
        if (_vm?.CanEdit != true)
        {
            Content = new TextBlock { Text = "Aucun aperçu disponible", Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
            return;
        }
        var panel = new StackPanel { Orientation = _vm.Design.Horizontal ? Orientation.Horizontal : Orientation.Vertical, Spacing = 8, Margin = new Thickness(16) };
        for (var i = 0; i < _vm.Design.Components.Count; i++)
        {
            var c = _vm.Design.Components[i];
            Control visual = c.Kind switch
            {
                UiComponentKind.Text => new TextBlock { Text = c.Text, TextWrapping = TextWrapping.Wrap },
                UiComponentKind.Button => new Button { Content = c.Text },
                UiComponentKind.Input => new TextBox { Text = c.Text, IsReadOnly = true },
                _ => new CheckBox { Content = c.Text }
            };
            visual.Width = c.Width;
            visual.Height = c.Height;
            var index = i;
            var wrapper = new Border { Child = visual, Background = Brushes.Transparent };
            wrapper.AddHandler(PointerPressedEvent, (_, _) => ComponentSelected?.Invoke(index), Avalonia.Interactivity.RoutingStrategies.Tunnel);
            ToolTip.SetTip(wrapper, "Cliquer pour sélectionner ce composant");
            panel.Children.Add(wrapper);
        }
        Content = new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    }
}
