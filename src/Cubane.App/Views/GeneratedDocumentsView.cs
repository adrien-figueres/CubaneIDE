using Avalonia;
using AvaloniaEdit.TextMate;
using TextMateSharp.Grammars;
using Cubane.Core.Text.Syntax;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.Core.Files;

namespace Cubane.App.Views;

/// <summary>Consultation des documents disque de la conversation, sans modifier les fichiers.</summary>
public sealed class GeneratedDocumentsView : UserControl
{
    private readonly ListBox _files = new() { Background = Avalonia.Media.Brushes.Transparent };
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(14, 0, 14, 6) };
    private readonly TextBlock _count = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly StackPanel _empty = new() { Spacing = 6, Margin = new Thickness(24, 40), MaxWidth = 340, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid _viewer = new() { RowDefinitions = new RowDefinitions("Auto,*") };
    private readonly MarkdownView _markdown = new() { Margin = new Thickness(24), MaxWidth = 800 };
    private readonly ScrollViewer _markdownScroll;
    private readonly AvaloniaEdit.TextEditor _source = new()
    {
        IsReadOnly = true, ShowLineNumbers = true, WordWrap = true, FontSize = 14
    };
    private static readonly Lazy<SyntaxRegistry> Syntax = new(() => new());
    private TextMate.Installation? _coloring;
    private readonly Panel _host = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly ToggleButton _focus = new() { Content = "Lecture", Name = "ReadingMode", Padding = new Thickness(10, 3), MinHeight = 0, Margin = new Thickness(0, 0, 6, 0) };
    private readonly ToggleButton _showSource = new() { Content = "Source", Padding = new Thickness(10, 3), MinHeight = 0 };
    private readonly TextBox _search = new() { Name = "DocumentSearch", Text = "", PlaceholderText = "Rechercher un document…", FontSize = 12 };
    private readonly TextBlock _fileTitle = new() { Name = "SelectedDocumentTitle", FontSize = 17, FontWeight = Avalonia.Media.FontWeight.SemiBold, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
    private readonly TextBlock _fileLocation = new() { Name = "SelectedDocumentPath", FontSize = 12, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
    private readonly TextBlock _listEmpty = new() { Text = "Aucun fichier ne correspond à la recherche.", TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(8) };
    private readonly Grid _documentBody = new() { ColumnDefinitions = new("260,12,*"), RowDefinitions = new("*") };
    private readonly Border _catalog = new() { Padding = new Thickness(8), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) };
    private readonly Border _preview = new() { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true };
    private NativeWebView? _web;
    private string? _htmlAddress;
    private bool _busy;
    private string? _selectedPath;
    private string? _text;
    private string _rootsKey = "";
    private long _generation;
    private GeneratedDocument[] _documents = [];
    private string[] _labels = [];
    private MainWindowViewModel? _vm;

    /// <summary>Demande de retour à la conversation (bouton « ← Conversation »).</summary>
    public event Action? BackRequested;
    /// <summary>Nombre de documents trouvés, pour le bouton de l'en-tête de conversation.</summary>
    public event Action<int>? CountChanged;
    public int Count => _documents.Length;

    public GeneratedDocumentsView()
    {
        _markdownScroll = new ScrollViewer { Content = _markdown };
        _fileLocation.Classes.Add("muted"); _listEmpty.Classes.Add("muted");
        _source.FontFamily = new Avalonia.Media.FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");
        _source.Padding = new Thickness(16);
        AutomationProperties.SetName(_source, "Source du document");
        _source.AttachedToVisualTree += (_, _) =>
        {
            ThemeManager.ThemeApplied += ApplySourceTheme;
            ApplySourceTheme(null, EventArgs.Empty);
        };
        _source.DetachedFromVisualTree += (_, _) =>
        {
            ThemeManager.ThemeApplied -= ApplySourceTheme;
            _coloring?.Dispose();
            _coloring = null;
        };
        _search.TextChanged += (_, _) => { UpdateItems(); UpdateEmptyState(); };
        AutomationProperties.SetName(_files, "Documents de la conversation");
        _files.Classes.Add("documentlist");
        _count.Classes.Add("muted");
        _status.Classes.Add("muted");
        _status.IsVisible = false;
        _status.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) _status.IsVisible = !string.IsNullOrEmpty(_status.Text);
        };

        var back = new Button { Content = VectorIcon.Label("←", "Conversation"), Padding = new Thickness(10, 4), MinHeight = 0 };
        Avalonia.Automation.AutomationProperties.SetName(back, "Revenir à la conversation");
        back.Classes.Add("chip");
        ToolTip.SetTip(back, "Revenir à la conversation");
        back.Click += (_, _) => BackRequested?.Invoke();
        var title = new TextBlock { Text = "Documents", FontSize = 15, FontWeight = Avalonia.Media.FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var header = new WrapPanel { Margin = new Thickness(10, 10, 10, 8) };
        header.Children.Add(back);
        header.Children.Add(title);
        header.Children.Add(_count);
        ToolTip.SetTip(header, "Documents des dossiers de la conversation, mis à jour automatiquement");

        var emptyTitle = new TextBlock { Text = "Aucun document pour l'instant", FontWeight = Avalonia.Media.FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
        var emptyText = new TextBlock
        {
            Text = "Les documents Markdown, HTML, texte, CSV et TSV créés dans les dossiers de cette conversation, par vous ou par un agent, apparaîtront ici automatiquement.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap, TextAlignment = Avalonia.Media.TextAlignment.Center, FontSize = 12,
        };
        emptyText.Classes.Add("muted");
        _empty.Children.Add(emptyTitle);
        _empty.Children.Add(emptyText);

        var open = new Button { Content = "Ouvrir dans l'éditeur", Padding = new Thickness(10, 3), MinHeight = 0 };
        ToolTip.SetTip(open, "Modifier ce fichier dans l'éditeur de code");
        open.Click += async (_, _) =>
        {
            if (_selectedPath is { } path && DataContext is MainWindowViewModel vm)
            {
                await vm.OpenFileAsync(path);
                vm.IsCodeExpanded = true;
                vm.IsSidePanelVisible = false;
            }
        };
        ToolTip.SetTip(_showSource, "Afficher la source avec les numéros de ligne");
        ToolTip.SetTip(_focus, "Masquer ou afficher la liste des documents");
        AutomationProperties.SetName(_focus, "Lecture sans la liste des documents");
        _focus.IsCheckedChanged += (_, _) =>
        {
            _focus.Content = _focus.IsChecked == true ? "Liste" : "Lecture";
            UpdateDocumentLayout();
        };
        var toolbar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10, 6) };
        _showSource.Margin = new Thickness(0, 0, 6, 0);
        toolbar.Children.Add(_focus);
        toolbar.Children.Add(_showSource);
        toolbar.Children.Add(open);
        var documentHeader = new StackPanel { Spacing = 5, Margin = new Thickness(16, 12, 16, 8) };
        documentHeader.Children.Add(_fileTitle); documentHeader.Children.Add(_fileLocation); documentHeader.Children.Add(toolbar);
        var toolbarBorder = new Border { Child = documentHeader, BorderThickness = new Thickness(0, 0, 0, 1) };
        toolbarBorder.Bind(Border.BorderBrushProperty, this.GetResourceObservable("CubaneSeparatorBrush"));
        _viewer.Children.Add(toolbarBorder);
        Grid.SetRow(_host, 1);
        _viewer.Children.Add(_host);

        var catalogLayout = new Grid { RowDefinitions = new("Auto,Auto,*") };
        catalogLayout.Children.Add(new TextBlock { Text = "Choisir un document", FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Thickness(4, 4, 4, 10) });
        Grid.SetRow(_search, 1); catalogLayout.Children.Add(_search);
        var fileArea = new Panel(); fileArea.Children.Add(_files); fileArea.Children.Add(_listEmpty);
        Grid.SetRow(fileArea, 2); catalogLayout.Children.Add(fileArea);
        _files.Margin = new Thickness(0, 8, 0, 0);
        _catalog.Child = catalogLayout;
        _catalog.Bind(Border.BackgroundProperty, this.GetResourceObservable("CubanePanelBrush"));
        _catalog.Bind(Border.BorderBrushProperty, this.GetResourceObservable("CubaneSeparatorBrush"));
        _preview.Bind(Border.BorderBrushProperty, this.GetResourceObservable("CubaneSeparatorBrush"));
        _preview.Bind(Border.BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));
        var previewArea = new Panel(); previewArea.Children.Add(_empty); previewArea.Children.Add(_viewer); _preview.Child = previewArea;
        _documentBody.Children.Add(_catalog); Grid.SetColumn(_preview, 2); _documentBody.Children.Add(_preview);
        var layout = new Grid { RowDefinitions = new("Auto,Auto,*"), Margin = new Thickness(12) };
        layout.Children.Add(header); Grid.SetRow(_status, 1); layout.Children.Add(_status);
        Grid.SetRow(_documentBody, 2); layout.Children.Add(_documentBody);
        Content = layout;
        SizeChanged += (_, _) => UpdateDocumentLayout();
        UpdateDocumentLayout();
        UpdateEmptyState();
        _files.SelectionChanged += async (_, _) =>
        {
            var path = (_files.SelectedItem as ListBoxItem)?.Tag as string;
            if (path == _selectedPath) return;
            _selectedPath = path;
            _text = null;
            _generation++;
            UpdateHeader();
            UpdateEmptyState();
            await LoadAsync();
        };
        _showSource.IsCheckedChanged += (_, _) => Render();
        _timer.Tick += async (_, _) => await RefreshAsync();
        AttachedToVisualTree += async (_, _) =>
        {
            _vm = DataContext as MainWindowViewModel;
            if (_vm is not null)
            {
                _vm.Agents.PropertyChanged += OnConversationChanged;
                _vm.Agents.Folders.CollectionChanged += OnFoldersChanged;
            }
            IncognitoMode.Current.PropertyChanged += OnPrivacyChanged;
            _timer.Start();
            await RefreshAsync();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _timer.Stop(); _generation++;
            if (_vm is not null)
            {
                _vm.Agents.PropertyChanged -= OnConversationChanged;
                _vm.Agents.Folders.CollectionChanged -= OnFoldersChanged;
            }
            IncognitoMode.Current.PropertyChanged -= OnPrivacyChanged;
            _vm = null;
        };
    }

    private void UpdateDocumentLayout()
    {
        bool focus = _focus.IsChecked == true;
        _catalog.IsVisible = !focus;
        if (focus)
        {
            _documentBody.ColumnDefinitions = new("*");
            _documentBody.RowDefinitions = new("*");
            Grid.SetColumn(_preview, 0);
            Grid.SetRow(_preview, 0);
            return;
        }
        var narrow = Bounds.Width < 850;
        _documentBody.ColumnDefinitions = new(narrow ? "*" : "260,12,*");
        _documentBody.RowDefinitions = new(narrow ? "210,12,*" : "*");
        Grid.SetColumn(_preview, narrow ? 0 : 2); Grid.SetRow(_preview, narrow ? 2 : 0);
    }

    private void OnPrivacyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => UpdateItems();
    private void OnConversationChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AgentPanelViewModel.WorkingDirectory)) InvalidateContext();
    }
    private void OnFoldersChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => InvalidateContext();
    private void InvalidateContext()
    {
        _generation++;
        _selectedPath = null;
        _text = null;
        _documents = [];
        _files.ItemsSource = null;
        _host.Children.Clear();
        UpdateHeader();
        UpdateEmptyState();
        Dispatcher.UIThread.Post(async () => await RefreshAsync());
    }

    private static string[] Roots(MainWindowViewModel vm) => new[] { vm.Agents.WorkingDirectory ?? vm.RootFolder }
        .Concat(vm.Agents.Folders.Select(f => f.Path)).OfType<string>().Distinct().ToArray();

    public async Task RefreshAsync()
    {
        if (_busy || DataContext is not MainWindowViewModel vm) return;
        _busy = true;
        try
        {
            var roots = Roots(vm);
            var key = string.Join('\n', roots);
            if (key != _rootsKey)
            {
                _rootsKey = key;
                _generation++;
                _selectedPath = null;
                _text = null;
                _host.Children.Clear();
            }
            var scan = await Task.Run(() => GeneratedDocuments.Scan(roots));
            // Une conversation peut changer pendant la lecture du disque.
            if (!roots.SequenceEqual(Roots(vm))) return;
            _documents = scan.Documents.OrderByDescending(d =>
                new[] { "CLAUDE.md", "AGENTS.md", "GEMINI.md", "agent.md" }.Contains(Path.GetFileName(d.RelativePath), StringComparer.OrdinalIgnoreCase)).ToArray();
            UpdateItems();
            _status.Text = scan.IsPartial ? "Liste partielle : limite atteinte ou dossier inaccessible." : "";
            UpdateEmptyState();
            await LoadAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _status.Text = "Lecture des documents impossible ; nouvelle tentative dans quelques secondes."; }
        finally { _busy = false; }
    }

    private static string Label(GeneratedDocument d) => IncognitoMode.Current.IsEnabled
        ? IncognitoMode.Current.Masker.MaskPath(d.RelativePath) : d.RelativePath;

    private void UpdateItems()
    {
        var selected = _selectedPath;
        var now = DateTime.UtcNow;
        var visible = _documents.Where(d => string.IsNullOrWhiteSpace(_search.Text) || Label(d).Contains(_search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToArray();
        var labels = visible.Select(d => Label(d) + "\n" + GeneratedDocuments.DescribeAge(d.ModifiedUtc, now)).ToArray();
        // Ne pas reconstruire la liste pendant chaque actualisation inchangée.
        if (_files.ItemsSource is ListBoxItem[] old && old.Length == visible.Length &&
            old.Select(i => (string?)i.Tag).SequenceEqual(visible.Select(d => d.Path)) &&
            _labels.SequenceEqual(labels)) { UpdateHeader(); return; }
        _labels = labels;
        var items = visible.Select((d, i) => new ListBoxItem
        {
            Tag = d.Path,
            Padding = new Thickness(14, 5),
            Content = Row(d, now),
        }).ToArray();
        _files.ItemsSource = items;
        _files.SelectedItem = items.FirstOrDefault(i => (string?)i.Tag == selected) ?? items.FirstOrDefault();
        _listEmpty.IsVisible = items.Length == 0;
        UpdateHeader();
    }

    private static Control Row(GeneratedDocument d, DateTime now)
    {
        var label = Label(d);
        var name = Path.GetFileName(label);
        var folder = Path.GetDirectoryName(label);
        if (string.IsNullOrEmpty(folder)) folder = IncognitoMode.Current.Display(Path.GetFileName(Path.GetDirectoryName(d.Path)));
        var detail = (string.IsNullOrEmpty(folder) ? "" : folder + " · ") + GeneratedDocuments.DescribeAge(d.ModifiedUtc, now);
        var panel = new StackPanel { Spacing = 1 };
        panel.Children.Add(new TextBlock { Text = name, FontSize = 13, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
        var sub = new TextBlock { Text = detail, FontSize = 11, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
        sub.Classes.Add("muted");
        panel.Children.Add(sub);
        ToolTip.SetTip(panel, label);
        AutomationProperties.SetName(panel, name);
        return panel;
    }

    private void UpdateHeader()
    {
        _count.Text = _documents.Length switch { 0 => "", 1 => "1 fichier", var n => $"{n} fichiers" };
        _fileTitle.Text = _selectedPath is null ? "Aucun document sélectionné" : IncognitoMode.Current.Display(Path.GetFileName(_selectedPath));
        _fileLocation.Text = _selectedPath is null ? "Choisissez un fichier dans la liste." : IncognitoMode.Current.IsEnabled ? IncognitoMode.Current.Masker.MaskPath(_selectedPath) : _selectedPath;
        ToolTip.SetTip(_fileLocation, _fileLocation.Text);
        _showSource.IsVisible = _selectedPath is not null && !GeneratedDocuments.IsTextDocument(_selectedPath);
        if (_selectedPath is null) _focus.IsChecked = false;
        CountChanged?.Invoke(_documents.Length);
    }

    private void UpdateEmptyState()
    {
        var any = _selectedPath is not null;
        _empty.IsVisible = !any;
        _listEmpty.IsVisible = _files.ItemCount == 0;
        _listEmpty.Text = _documents.Length == 0 ? "Les documents de ces dossiers apparaîtront ici." : "Aucun fichier ne correspond à la recherche.";
        if (_empty.Children.OfType<TextBlock>().FirstOrDefault() is { } title)
            title.Text = _documents.Length > 0 ? "Choisissez un document à lire" : "Aucun document pour l’instant";
        _files.IsVisible = _documents.Length > 0;
        _viewer.IsVisible = any;
    }

    private async Task LoadAsync()
    {
        var path = _selectedPath;
        var generation = _generation;
        if (path is null) { _host.Children.Clear(); return; }
        try
        {
            var text = await GeneratedDocuments.ReadAsync(path);
            if (generation != _generation || path != _selectedPath ||
                DataContext is not MainWindowViewModel vm || _rootsKey != string.Join('\n', Roots(vm))) return;
            if (_text == text) return;
            _text = text;
            Render();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (generation != _generation) return;
            _text = null;
            _host.Children.Clear();
            _status.Text = "Document indisponible : " + (ex is FileNotFoundException ? "fichier supprimé ou déplacé." :
                ex.Message.Contains("512 Kio") ? "512 Kio maximum pour l’aperçu." : "lecture impossible ; une nouvelle tentative sera effectuée.");
        }
    }

    private void ApplySourceTheme(object? sender, EventArgs args)
    {
        try
        {
            _coloring ??= _source.InstallTextMate(Syntax.Value);
            bool light = ThemeManager.Active?.Base == Cubane.Core.Appearance.ThemeBase.Light;
            _coloring.SetTheme(Syntax.Value.LoadTheme(light ? ThemeName.LightPlus : ThemeName.DarkPlus));
            _coloring.SetGrammar(Syntax.Value.ForFile(_selectedPath)?.ScopeName);
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Coloration de la source indisponible : {ex.Message}"); }
    }

    private void Render()
    {
        if (_text is null) { _host.Children.Clear(); return; }
        if (_showSource.IsChecked == true || (_selectedPath is not null && GeneratedDocuments.IsTextDocument(_selectedPath)))
        {
            _source.Text = _text;
            if (_coloring is not null) ApplySourceTheme(null, EventArgs.Empty);
            Show(_source);
        }
        else if (Path.GetExtension(_selectedPath)?.ToLowerInvariant() is ".md" or ".markdown")
        {
            _markdown.Markdown = _text;
            Show(_markdownScroll);
        }
        else
        {
            try
            {
                if (_web is null)
                {
                    _web = new NativeWebView();
                    _web.AdapterCreated += (_, _) => Dispatcher.UIThread.Post(NavigateHtml);
                    _web.NavigationStarted += (_, e) =>
                    {
                        if (e.Request is { } uri && uri.AbsoluteUri != "about:blank" && uri.AbsoluteUri != "about:srcdoc" &&
                            uri.AbsoluteUri != _htmlAddress) e.Cancel = true;
                    };
                    _web.NewWindowRequested += (_, e) => e.Handled = true;
                }
                Show(_web);
                if (_web.AdapterInfo is not null) NavigateHtml();
            }
            catch (Exception)
            {
                _source.Text = _text;
                Show(_source);
                _status.Text = "Moteur HTML indisponible (WebView2 sous Windows, WebKitGTK 4.1 sous Linux). Source affichée.";
            }
        }
    }

    private void Show(Control control)
    {
        if (_host.Children.Count == 1 && ReferenceEquals(_host.Children[0], control)) return;
        _host.Children.Clear();
        _host.Children.Add(control);
    }

    private void NavigateHtml()
    {
        if (_web is not null && _text is not null && _showSource.IsChecked != true &&
            Path.GetExtension(_selectedPath)?.ToLowerInvariant() is ".html" or ".htm" or ".xhtml")
        {
            var html = GeneratedDocuments.IsolatedHtml(_text);
            // WebView2 transporte NavigateToString via cette URI data précise. Ne pas autoriser les autres URI data.
            _htmlAddress = "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(html));
            _web.NavigateToString(html);
        }
    }
}
