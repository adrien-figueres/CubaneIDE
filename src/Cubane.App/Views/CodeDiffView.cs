using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Cubane.Core.Workspace;

namespace Cubane.App.Views;

/// <summary>Comparaison en lecture seule : gouttières séparées, lignes alignées et navigation par bloc.</summary>
public sealed class CodeDiffView : UserControl
{
    public ListBox Lines { get; } = new() { Name = "ComparisonLines" };
    private readonly ListBox _split = new() { Name = "SideBySideLines" };
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "Vue unifiée", "Côte à côte" }, SelectedIndex = 0, MinWidth = 140, Name = "DiffViewMode" };
    private readonly CheckBox _context = new() { Content = "Tout le contexte", Name = "DiffFullContext" };
    private readonly TextBlock _position = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _heading = new() { Margin = new Thickness(0, 6, 0, 0) };
    private IReadOnlyList<ComparisonLine> _source = [];
    private List<ComparisonLine> _visible = [];
    private List<ComparisonLine> _starts = [];
    private int _block = -1;
    private double _font = 14;
    private sealed record Pair(ComparisonLine? Before, ComparisonLine? After);
    public event Action? OpenRequested;
    public ComparisonLine? SelectedLine => _mode.SelectedIndex == 1 && _split.SelectedItem is Pair pair ? pair.After ?? pair.Before : Lines.SelectedItem as ComparisonLine;

    public CodeDiffView()
    {
        foreach (var list in new[] { Lines, _split })
        {
            list.Padding = new Thickness(0); list.BorderThickness = new Thickness(0);
            list.Bind(BackgroundProperty, list.GetResourceObservable("CubaneEditorBrush"));
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto);
            var style = new Style(x => x.OfType<ListBoxItem>());
            style.Setters.Add(new Setter(PaddingProperty, new Thickness(0)));
            style.Setters.Add(new Setter(MarginProperty, new Thickness(0)));
            style.Setters.Add(new Setter(MinHeightProperty, 0d));
            style.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            list.Styles.Add(style);
            list.DoubleTapped += (_, _) => OpenRequested?.Invoke();
            list.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; OpenRequested?.Invoke(); } };
        }
        AutomationProperties.SetName(Lines, "Différences : ancienne ligne, nouvelle ligne, opération et contenu");
        AutomationProperties.SetName(_split, "Différences côte à côte : avant à gauche, après à droite");
        Lines.ItemTemplate = new FuncDataTemplate<ComparisonLine>((line, _) => Unified(line!));
        _split.ItemTemplate = new FuncDataTemplate<Pair>((pair, _) => Split(pair!));
        var previous = Action("↑", "Changement précédent", () => Move(-1)); previous.Name = "PreviousDiffBlock";
        var next = Action("↓", "Changement suivant", () => Move(1)); next.Name = "NextDiffBlock";
        var minus = Action("A−", "Réduire la police", () => Zoom(-1));
        var plus = Action("A+", "Agrandir la police", () => Zoom(1)); plus.Name = "IncreaseDiffFont";
        var tools = new WrapPanel { Children = { _mode, previous, _position, next, _context, minus, plus } };
        foreach (var item in tools.Children) item.Margin = new Thickness(0, 3, 8, 3);
        var content = new Grid { Children = { Lines, _split } };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Children = { tools } };
        Grid.SetRow(_heading, 1); layout.Children.Add(_heading); Grid.SetRow(content, 2); layout.Children.Add(content);
        Content = layout;
        _mode.SelectionChanged += (_, _) => UpdateMode();
        _context.IsCheckedChanged += (_, _) => Rebuild();
        UpdateMode();
    }

    private static Button Action(string text, string hint, System.Action action)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 5) };
        ToolTip.SetTip(button, hint); AutomationProperties.SetName(button, hint); button.Click += (_, _) => action(); return button;
    }
    public void SetComparison(IReadOnlyList<ComparisonLine> source)
    {
        _source = source; _block = -1; Rebuild();
    }
    public void SetPatch(string patch)
    {
        SetComparison(UnifiedDiff.Parse(patch));
    }
    private void Rebuild()
    {
        _starts = _source.Where((l, i) => l.Kind != ComparisonLineKind.Unchanged && (i == 0 || _source[i - 1].Kind == ComparisonLineKind.Unchanged)).ToList();
        _visible = [];
        for (var i = 0; i < _source.Count; i++)
        {
            var show = _starts.Count == 0 || _context.IsChecked == true || (_source[i].BeforeLine is null && _source[i].AfterLine is null) || Enumerable.Range(Math.Max(0, i - 3), Math.Min(_source.Count - 1, i + 3) - Math.Max(0, i - 3) + 1).Any(j => _source[j].Kind != ComparisonLineKind.Unchanged);
            if (show) _visible.Add(_source[i]);
            else if (_visible.Count == 0 || _visible[^1].BeforeLine is not null || _visible[^1].AfterLine is not null)
                _visible.Add(new(ComparisonLineKind.Unchanged, null, null, "⋯ lignes inchangées ⋯"));
        }
        Lines.ItemsSource = _visible;
        var pairs = new List<Pair>();
        for (var i = 0; i < _visible.Count;)
        {
            if (_visible[i].Kind == ComparisonLineKind.Unchanged) { pairs.Add(new(_visible[i], _visible[i])); i++; continue; }
            var removed = new List<ComparisonLine>(); var added = new List<ComparisonLine>();
            while (i < _visible.Count && _visible[i].Kind != ComparisonLineKind.Unchanged)
            { var line = _visible[i++]; (line.Kind == ComparisonLineKind.Removed ? removed : added).Add(line); }
            for (var n = 0; n < Math.Max(removed.Count, added.Count); n++) pairs.Add(new(removed.ElementAtOrDefault(n), added.ElementAtOrDefault(n)));
        }
        _split.ItemsSource = pairs;
        _block = Math.Clamp(_block, -1, _starts.Count - 1); Move(_block < 0 ? 1 : 0);
    }
    private void Move(int direction)
    {
        if (_starts.Count == 0) { _position.Text = _source.Count == 0 ? "Aucune différence" : "Aucun bloc +/−"; return; }
        _block = (_block + direction + _starts.Count) % _starts.Count;
        var line = _starts[_block]; Lines.SelectedItem = line;
        var at = _visible.IndexOf(line); Lines.ScrollIntoView(_visible[Math.Min(_visible.Count - 1, at + 4)]);
        var pair = (_split.ItemsSource as IEnumerable<Pair>)?.FirstOrDefault(p => p.Before == line || p.After == line);
        if (pair is not null)
        {
            _split.SelectedItem = pair;
            var pairs = ((IEnumerable<Pair>)_split.ItemsSource!).ToList();
            _split.ScrollIntoView(pairs[Math.Min(pairs.Count - 1, pairs.IndexOf(pair) + 3)]);
        }
        _position.Text = $"Bloc {_block + 1} sur {_starts.Count}";
    }
    private void Zoom(int delta)
    {
        _font = Math.Clamp(_font + delta, 11, 22);
        Lines.ItemTemplate = new FuncDataTemplate<ComparisonLine>((line, _) => Unified(line!));
        _split.ItemTemplate = new FuncDataTemplate<Pair>((pair, _) => Split(pair!)); Rebuild();
    }
    private void UpdateMode()
    {
        Lines.IsVisible = _mode.SelectedIndex != 1; _split.IsVisible = !Lines.IsVisible;
        _heading.Children.Clear();
        _heading.ColumnDefinitions = new ColumnDefinitions(Lines.IsVisible ? "52,52,28,*" : "*,*");
        if (Lines.IsVisible)
        {
            Header("Avant", 0); Header("Après", 1); Header("Code · − suppression / + ajout", 3);
        }
        else { Header("AVANT · version d’origine", 0); Header("APRÈS · version modifiée", 1); }
        void Header(string title, int column)
        {
            var label = new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, 8), TextTrimming = TextTrimming.CharacterEllipsis };
            label.Bind(TextBlock.ForegroundProperty, label.GetResourceObservable("CubaneMutedBrush"));
            var border = new Border { Child = label, BorderThickness = new Thickness(0, 1, 1, 1) };
            border.Bind(Border.BackgroundProperty, border.GetResourceObservable("CubanePanelBrush"));
            border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("CubaneBorderBrush"));
            Grid.SetColumn(border, column); _heading.Children.Add(border);
        }
    }
    private TextBlock Text(string text, bool muted = false) 
    {
        var block = new SelectableTextBlock { Text = text, FontSize = _font, FontFamily = new FontFamily(OperatingSystem.IsWindows() ? "Consolas" : "DejaVu Sans Mono"), MinHeight = _font + 10, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 3) };
        block.Bind(TextBlock.ForegroundProperty, block.GetResourceObservable(muted ? "CubaneMutedBrush" : "CubaneTextBrush")); return block;
    }
    private Control Unified(ComparisonLine? line)
    {
        if (line is null) return new Border();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("52,52,28,*"), MinWidth = 380 };
        Add(grid, Gutter(line.BeforeLine), 0);
        Add(grid, Gutter(line.AfterLine), 1);
        Add(grid, Text(line.Kind == ComparisonLineKind.Added ? "+" : line.Kind == ComparisonLineKind.Removed ? "−" : "", true), 2);
        Add(grid, Text(ContentOf(line)), 3);
        var surface = Surface(grid, line.Kind);
        surface.AddHandler(PointerPressedEvent, (_, _) => Lines.SelectedItem = line, RoutingStrategies.Tunnel);
        AutomationProperties.SetName(surface, $"{line.Kind switch { ComparisonLineKind.Added => "Ajoutée", ComparisonLineKind.Removed => "Supprimée", _ => "Contexte" }}, avant {line.BeforeLine}, après {line.AfterLine}, {line.Text}");
        ToolTip.SetTip(surface, line.Text.EndsWith("\r\n") ? "Fin de ligne CRLF" : line.Text.EndsWith('\n') ? "Fin de ligne LF" : line.Text.EndsWith('\r') ? "Fin de ligne CR" : "Sans saut de ligne final");
        return surface;
    }
    private Control Split(Pair? pair)
    {
        if (pair is null) return new Border();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), MinWidth = 520 };
        Add(grid, Cell(pair.Before, false), 0); Add(grid, Cell(pair.After, true), 1);
        grid.AddHandler(PointerPressedEvent, (_, _) => _split.SelectedItem = pair, RoutingStrategies.Tunnel);
        return grid;
    }
    private Control Cell(ComparisonLine? line, bool after)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("52,24,*") };
        if (line is not null)
        {
            Add(grid, Gutter(after ? line.AfterLine : line.BeforeLine), 0);
            Add(grid, Text(line.Kind == ComparisonLineKind.Added ? "+" : line.Kind == ComparisonLineKind.Removed ? "−" : "", true), 1);
            Add(grid, Text(ContentOf(line)), 2);
        }
        else grid.MinHeight = _font + 16;
        var border = Surface(grid, line?.Kind ?? ComparisonLineKind.Unchanged); border.BorderThickness = new Thickness(0, 0, 1, 0);
        border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("CubaneBorderBrush")); return border;
    }
    private static string ContentOf(ComparisonLine line) => line.Text.TrimEnd('\r', '\n').Replace("\t", "    ") +
        (line.Kind != ComparisonLineKind.Unchanged && !line.Text.EndsWith('\n') && !line.Text.EndsWith('\r') ? "  ⏎ absent" : "");
    private Border Gutter(int? number)
    {
        var text = Text(number?.ToString() ?? "", true); text.TextAlignment = TextAlignment.Right;
        var border = new Border { Child = text, Padding = new Thickness(4, 0, 8, 0), BorderThickness = new Thickness(0, 0, 1, 0) };
        border.Bind(Border.BackgroundProperty, border.GetResourceObservable("CubanePanelBrush"));
        border.Bind(Border.BorderBrushProperty, border.GetResourceObservable("CubaneBorderBrush"));
        return border;
    }
    private static void Add(Grid grid, Control control, int column)
    { Grid.SetColumn(control, column); control.Margin = control is Border ? new Thickness(0) : new Thickness(6, 0, 8, 0); grid.Children.Add(control); }
    private static Border Surface(Control content, ComparisonLineKind kind)
    {
        var border = new Border { Child = content, Padding = new Thickness(0, 1) };
        if (kind != ComparisonLineKind.Unchanged)
        {
            border.Bind(Border.BackgroundProperty, border.GetResourceObservable(kind == ComparisonLineKind.Added ? "CubaneDiffAddedBackgroundBrush" : "CubaneErrorBackgroundBrush"));
        }
        return border;
    }
}
