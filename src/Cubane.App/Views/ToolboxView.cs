using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Cubane.App.ViewModels;
using Cubane.Core.Design;

namespace Cubane.App.Views;

public sealed class ToolboxView : UserControl
{
    private ToolboxViewModel? _vm;
    private readonly StackPanel _body = new() { Spacing = 10, Margin = new Thickness(12) };
    private readonly WrapPanel _header = new() { Margin = new Thickness(12, 8, 8, 0) };
    private readonly ContentControl _previewHost = new();
    private readonly DesignPreviewView _preview = new();
    private readonly ComboBox _technology = new() { ItemsSource = Enum.GetValues<UiTechnology>(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private Window? _floating;
    private bool _refreshing;
    private int _selected;
    public ToolboxView()
    {
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,4,*") };
        layout.Children.Add(_header);
        var inspector = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(inspector, 1);
        layout.Children.Add(inspector);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetRow(splitter, 2);
        layout.Children.Add(splitter);
        var previewArea = new DockPanel();
        var note = Label("Aperçu schématique — styles et interactions du framework non exécutés. Cliquez pour sélectionner.");
        note.Margin = new Thickness(12, 8);
        DockPanel.SetDock(note, Dock.Top);
        previewArea.Children.Add(note);
        previewArea.Children.Add(_previewHost);
        Grid.SetRow(previewArea, 3);
        layout.Children.Add(previewArea);
        Content = layout;
        _preview.ComponentSelected += i => { _selected = i; Refresh(); };
        AutomationProperties.SetName(_technology, "Technologie du nouveau composant");
    }
    public event Action? CloseRequested;
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.Changed -= Refresh;
        _vm = DataContext as ToolboxViewModel;
        _preview.DataContext = _vm;
        if (_vm is not null) _vm.Changed += Refresh;
        Refresh();
    }

    private static Button ActionButton(string text, Action action)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 4, 4) };
        button.Click += (_, _) => action();
        return button;
    }
    private static TextBlock Label(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
    private void Refresh()
    {
        if (_vm is null) return;
        _refreshing = true;
        try
        {
            _body.Children.Clear();
            _previewHost.Content = _floating is null ? _preview : Label("L’aperçu est détaché. Fermez sa fenêtre pour le rattacher.");
            _header.Children.Clear();
            _header.Children.Add(new TextBlock { Text = "BOÎTE À OUTILS", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 4), FontWeight = FontWeight.SemiBold });
            _header.Children.Add(ActionButton("Détacher l’aperçu", Detach));
            _header.Children.Add(ActionButton("Fermer", () => CloseRequested?.Invoke()));
            _body.Children.Add(Label(_vm.FileLabel));
            _body.Children.Add(Label(_vm.Message));
            _body.Children.Add(Label("Technologie du nouveau composant"));
            _body.Children.Add(_technology);
            _body.Children.Add(ActionButton("Nouveau composant…", () => _vm.Create((UiTechnology)_technology.SelectedItem!)));
            _body.Children.Add(Label("Crée un nouvel onglet sans remplacer le fichier actif. Enregistrez-le dans votre projet avec l’extension adaptée."));
            if (!_vm.CanEdit) return;
            _body.Children.Add(Label($"Format : {UiDesignCode.Extension(_vm.Design.Technology)} · disposition"));
            var orientation = new ComboBox { ItemsSource = new[] { "Verticale", "Horizontale" }, SelectedIndex = _vm.Design.Horizontal ? 1 : 0 };
            orientation.SelectionChanged += (_, _) => { if (!_refreshing) _vm.Update(orientation.SelectedIndex == 1, _vm.Design.Components); };
            _body.Children.Add(orientation);
            var palette = new WrapPanel();
            foreach (var (kind, title) in new[] { (UiComponentKind.Text, "Texte"), (UiComponentKind.Button, "Bouton"), (UiComponentKind.Input, "Champ"), (UiComponentKind.CheckBox, "Case à cocher") })
                palette.Children.Add(ActionButton("+ " + title, () =>
                {
                    if (_vm.Design.Components.Count >= 200) return;
                    _selected = _vm.Design.Components.Count;
                    _vm.Update(_vm.Design.Horizontal, [.. _vm.Design.Components, new(kind, title)]);
                }));
            _body.Children.Add(palette);
            var items = _vm.Design.Components;
            _selected = Math.Clamp(_selected, 0, Math.Max(0, items.Count - 1));
            var list = new ListBox { ItemsSource = items.Select((c, i) => $"{i + 1}. {ComponentLabel(c.Kind)} · {c.Text}").ToArray(), SelectedIndex = items.Count == 0 ? -1 : _selected, MaxHeight = 130 };
            AutomationProperties.SetName(list, "Composants de l’interface");
            list.SelectionChanged += (_, _) => { if (!_refreshing && list.SelectedIndex >= 0) { _selected = list.SelectedIndex; Refresh(); } };
            _body.Children.Add(list);
            if (items.Count > 0) BuildInspector(items);
        }
        finally { _refreshing = false; }
    }

    private static string ComponentLabel(UiComponentKind kind) => kind switch
    {
        UiComponentKind.Text => "Texte", UiComponentKind.Button => "Bouton",
        UiComponentKind.Input => "Champ", _ => "Case à cocher"
    };

    private void BuildInspector(IReadOnlyList<UiComponent> items)
    {
        var current = items[_selected];
        var text = new TextBox { Text = current.Text, MaxLength = 4000, AcceptsReturn = true, MinHeight = 40 };
        var width = new NumericUpDown { Minimum = 24, Maximum = 2000, Value = current.Width, FormatString = "0" };
        var height = new NumericUpDown { Minimum = 24, Maximum = 2000, Value = current.Height, FormatString = "0" };
        _body.Children.Add(Label("Texte"));
        _body.Children.Add(text);
        _body.Children.Add(Label("Largeur / hauteur (unités du framework)"));
        _body.Children.Add(width);
        _body.Children.Add(height);
        var actions = new WrapPanel();
        actions.Children.Add(ActionButton("Appliquer", () =>
        {
            if (width.Value is null || height.Value is null) return;
            var updated = items.ToArray();
            updated[_selected] = current with { Text = text.Text ?? "", Width = (int)width.Value.Value, Height = (int)height.Value.Value };
            _vm!.Update(_vm.Design.Horizontal, updated);
        }));
        void Move(int direction)
        {
            var target = _selected + direction;
            if (target < 0 || target >= items.Count) return;
            var updated = items.ToArray();
            (updated[_selected], updated[target]) = (updated[target], updated[_selected]);
            _selected = target;
            _vm!.Update(_vm.Design.Horizontal, updated);
        }
        actions.Children.Add(ActionButton("Monter", () => Move(-1)));
        actions.Children.Add(ActionButton("Descendre", () => Move(1)));
        actions.Children.Add(ActionButton("Retirer", () => _vm!.Update(_vm.Design.Horizontal, items.Where((_, i) => i != _selected).ToArray())));
        _body.Children.Add(actions);
    }

    private void Detach()
    {
        if (_floating is not null) { _floating.Activate(); return; }
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var preview = new DesignPreviewView { DataContext = _vm };
        preview.ComponentSelected += i => { _selected = i; Refresh(); };
        _floating = new Window { Title = "Cubane · Aperçu schématique", Width = 480, Height = 640, MinWidth = 240, MinHeight = 200, Content = preview };
        _floating.Closed += (_, _) => { preview.DataContext = null; _floating = null; Refresh(); };
        _floating.Show(owner);
        Refresh();
    }
}
