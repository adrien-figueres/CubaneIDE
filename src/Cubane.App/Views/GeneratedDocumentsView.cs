using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.Core.Files;

namespace Cubane.App.Views;

/// <summary>Consultation des documents disque de la conversation, sans modifier les fichiers.</summary>
public sealed class GeneratedDocumentsView : UserControl
{
    private readonly ComboBox _files = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _status = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = 12 };
    private readonly MarkdownView _markdown = new() { Margin = new Thickness(12) };
    private readonly ScrollViewer _markdownScroll;
    private readonly TextBox _source = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly Panel _host = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly CheckBox _showSource = new() { Content = "Source" };
    private NativeWebView? _web;
    private string? _htmlAddress;
    private bool _busy;
    private string? _selectedPath;
    private string? _text;
    private string _rootsKey = "";
    private long _generation;
    private GeneratedDocument[] _documents = [];
    private MainWindowViewModel? _vm;

    public GeneratedDocumentsView()
    {
        _markdownScroll = new ScrollViewer { Content = _markdown };
        AutomationProperties.SetName(_files, "Documents de la conversation");
        var refresh = new Button { Content = "Actualiser" };
        refresh.Click += async (_, _) => await RefreshAsync();
        var open = new Button { Content = "Ouvrir le fichier" };
        open.Click += async (_, _) =>
        {
            if (_selectedPath is { } path && DataContext is MainWindowViewModel vm) await vm.OpenFileAsync(path);
        };
        var actions = new WrapPanel();
        actions.Children.Add(refresh);
        actions.Children.Add(open);
        actions.Children.Add(_showSource);
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(10) };
        top.Children.Add(new TextBlock { Text = "Documents · Markdown et HTML", TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontWeight = Avalonia.Media.FontWeight.SemiBold });
        top.Children.Add(_files);
        top.Children.Add(actions);
        top.Children.Add(_status);
        var layout = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(_host);
        Content = layout;
        _files.SelectionChanged += async (_, _) =>
        {
            var path = (_files.SelectedItem as ComboBoxItem)?.Tag as string;
            if (path == _selectedPath) return;
            _selectedPath = path;
            _text = null;
            _generation++;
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
            _documents = scan.Documents.ToArray();
            UpdateItems();
            _status.Text = _documents.Length == 0 ? "Aucun document trouvé dans les dossiers de la conversation. Actualisation automatique toutes les 3 secondes."
                : $"{_documents.Length} document(s) · actualisation automatique (3 s).";
            if (scan.IsPartial) _status.Text += " Liste partielle : limite atteinte ou dossier inaccessible.";
            await LoadAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _status.Text = "Lecture des documents impossible. Réessayez avec Actualiser."; }
        finally { _busy = false; }
    }

    private void UpdateItems()
    {
        var selected = _selectedPath;
        // Ne pas reconstruire le sélecteur pendant chaque actualisation inchangée.
        var labels = _documents.Select(d => IncognitoMode.Current.IsEnabled
            ? IncognitoMode.Current.Masker.MaskPath(d.RelativePath) : d.RelativePath).ToArray();
        if (_files.ItemsSource is ComboBoxItem[] old && old.Length == _documents.Length &&
            old.Select(i => (string?)i.Tag).SequenceEqual(_documents.Select(d => d.Path)) &&
            old.Select(i => i.Content as string).SequenceEqual(labels)) return;
        var items = _documents.Select((d, i) => new ComboBoxItem { Content = labels[i], Tag = d.Path }).ToArray();
        _files.ItemsSource = items;
        _files.SelectedItem = items.FirstOrDefault(i => (string?)i.Tag == selected) ?? items.FirstOrDefault();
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

    private void Render()
    {
        if (_text is null) { _host.Children.Clear(); return; }
        if (_showSource.IsChecked == true)
        {
            _source.Text = _text;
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
                _status.Text += " HTML isolé : scripts et ressources externes désactivés.";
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
