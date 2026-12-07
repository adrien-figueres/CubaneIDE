using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Cubane.Core.Agents;
using Cubane.Core.Workspace;
using System.Security.Cryptography;

namespace Cubane.App.Views;

/// <summary>Relecture et restauration contrôlée des relevés d'un tour.</summary>
public sealed class ChangesWindow : Window
{
    private readonly TreeView _files = new() { Name = "ChangedFiles" };
    private readonly TextBox _filter = new() { Name = "ChangedFileFilter", PlaceholderText = "Rechercher un fichier…" };
    private readonly ComboBox _kindFilter = new() { Name = "ChangedFileKind", ItemsSource = new[] { "Tous les fichiers", "Modifiés", "Créés", "Supprimés" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock _fileCount = new() { FontSize = 12 };
    private readonly TextBlock _filePath = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _emptyFiles = new() { Text = "Aucun fichier ne correspond aux filtres.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12), IsVisible = false };
    private readonly IReadOnlyList<FileChange> _allFiles;
    private FileChange? SelectedFile => (_files.SelectedItem as ChangeFileTree)?.File;
    private readonly CodeDiffView _diffView = new();
    private ListBox _lines => _diffView.Lines;
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _navigationStatus = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _open = new() { Content = "Ouvrir la ligne dans le code", IsEnabled = false };
    private readonly AvaloniaEdit.TextEditor _before = Editor("État avant le tour");
    private readonly AvaloniaEdit.TextEditor _after = Editor("État après le tour");
    private readonly string? _root;
    private readonly Func<string, int, Task>? _navigate;
    private IReadOnlyList<ComparisonLine> _comparison = [];
    private readonly ChangeRestoreStore? _restoreStore;
    private readonly Func<string, string?>? _restoreGuard;
    private readonly Func<Task>? _restored;
    private readonly Button _restoreFile = new() { Content = "Restaurer le fichier…", Name = "RestoreFile" };
    private readonly Button _restoreBlock = new() { Content = "Restaurer le bloc…", Name = "RestoreBlock" };
    private readonly Button _keep = new() { Content = "Conserver ces modifications", Name = "KeepChanges" };
    private readonly Button _recover = new() { Content = "Annuler une restauration…", Name = "UndoRestoration" };
    private readonly ComboBox _blocks = new() { Name = "RestoreBlocks", MinWidth = 220, MaxWidth = 480 };
    private readonly TextBlock _restoreStatus = new() { TextWrapping = TextWrapping.Wrap };
    private bool _restoring;

    public ChangesWindow(FilesChangedEvent changes, string? root, Func<string, int, Task>? navigate,
        ChangeRestoreStore? restoreStore = null, Func<string, string?>? restoreGuard = null, Func<Task>? restored = null, Action? verify = null)
    {
        _root = root;
        _allFiles = changes.Changes;
        _navigate = navigate;
        _restoreStore = restoreStore;
        _restoreGuard = restoreGuard;
        _restored = restored;
        Title = "Modifications — Cubane";
        Width = 1280; Height = 840; MinWidth = 620; MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));

        var warning = new TextBlock
        {
            Text = $"{changes.Changes.Count} fichier(s) · Relevés avant/après le tour du {changes.Time.ToLocalTime():dd/MM/yyyy à HH:mm:ss}. " +
                "Les changements peuvent aussi provenir de vous ou d’un autre outil." +
                (changes.Truncated ? " Relevé partiel : certains fichiers n’ont pas pu être suivis." : "") +
                (changes.ConcurrentSessions.Count > 0 ? " Attribution incertaine : autres sessions actives : " + string.Join(", ", changes.ConcurrentSessions) + "." : ""),
            TextWrapping = TextWrapping.Wrap,
        };
        var expanded = new Style(x => x.OfType<TreeViewItem>());
        expanded.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty, true));
        expanded.Setters.Add(new Setter(TreeViewItem.MinHeightProperty, 32d));
        _files.Styles.Add(expanded);
        _files.ItemTemplate = new FuncTreeDataTemplate<ChangeFileTree>((node, _) =>
        {
            if (node is null) return new TextBlock();
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,Auto"), Margin = new Thickness(0, 3) };
            row.Children.Add(new Image { Width = 16, Height = 16, Source = node.IsDirectory ? Services.FileIconImages.ForFolder(node.RelativePath, true) : Services.FileIconImages.ForFile(node.RelativePath), VerticalAlignment = VerticalAlignment.Center });
            var label = new TextBlock { Text = node.Name, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = node.IsDirectory ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(label, 1); row.Children.Add(label);
            var status = new TextBlock { Text = node.IsDirectory ? node.FileCount.ToString() : node.File!.Kind switch { FileChangeKind.Created => "Créé", FileChangeKind.Deleted => "Supprimé", _ => "Modifié" }, FontSize = 11, Margin = new Thickness(12, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            status.Bind(TextBlock.ForegroundProperty, status.GetResourceObservable(node.File?.Kind == FileChangeKind.Created ? "CubaneDiffAddedBrush" : node.File?.Kind == FileChangeKind.Deleted ? "CubaneErrorBrush" : "CubaneMutedBrush"));
            Grid.SetColumn(status, 2); row.Children.Add(status);
            ToolTip.SetTip(row, node.RelativePath);
            AutomationProperties.SetName(row, node.IsDirectory ? $"Dossier {node.RelativePath}, {node.FileCount} fichiers" : $"{Kind(node.File!.Kind)} : {node.RelativePath}");
            return row;
        }, node => node.Children);
        AutomationProperties.SetName(_files, "Fichiers créés, modifiés et supprimés pendant le tour");
        var tabs = new TabControl
        {
            Items =
            {
                new TabItem { Header = "Différences", Content = _diffView },
                new TabItem { Header = "Avant", Content = _before },
                new TabItem { Header = "Après", Content = _after },
            },
        };
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, Children = { _open } };
        var restoreActions = new WrapPanel { Children = { _restoreFile, _blocks, _restoreBlock, _keep, _recover } };
        var verification = new Button { Content = "Vérifications…", IsVisible = verify is not null };
        verification.Click += (_, _) => verify?.Invoke();
        restoreActions.Children.Add(verification);
        foreach (var child in restoreActions.Children) child.Margin = new Thickness(0, 3, 8, 3);
        var restorePanel = new Expander { Header = "Conserver ou restaurer…", Name = "RestorationActions", HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Children = { restoreActions, _restoreStatus }, Spacing = 4 } };
        var details = new Expander { Header = "À propos de ce relevé", Content = warning, HorizontalAlignment = HorizontalAlignment.Stretch };
        _summary.FontSize = 19; _summary.FontWeight = FontWeight.SemiBold;
        _summary.TextWrapping = TextWrapping.NoWrap; _summary.TextTrimming = TextTrimming.CharacterEllipsis;
        _filePath.Bind(TextBlock.ForegroundProperty, _filePath.GetResourceObservable("CubaneMutedBrush"));
        _notice.FontSize = 12;
        var reader = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,Auto") };
        void Add(Control control, int row) { Grid.SetRow(control, row); control.Margin = new Thickness(0, 4, 0, 4); reader.Children.Add(control); }
        var selectedHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        selectedHeader.Children.Add(new StackPanel { Spacing = 3, Children = { _summary, _filePath } });
        Grid.SetColumn(actions, 1); selectedHeader.Children.Add(actions);
        Add(selectedHeader, 0); Add(_notice, 1); Add(new Border { Height = 1 }, 2); Add(tabs, 3); Add(restorePanel, 4); Add(_navigationStatus, 5);
        _navigationStatus.FontSize = 11;
        _navigationStatus.TextWrapping = TextWrapping.NoWrap; _navigationStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        _navigationStatus.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) ToolTip.SetTip(_navigationStatus, _navigationStatus.Text); };
        var filePanel = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), Margin = new Thickness(0, 0, 12, 0) };
        var fileHeader = new StackPanel { Spacing = 4, Margin = new Thickness(8, 8, 8, 12), Children = { new TextBlock { Text = "Fichiers du tour", FontSize = 16, FontWeight = FontWeight.SemiBold }, _fileCount } };
        filePanel.Children.Add(fileHeader);
        Grid.SetRow(_filter, 1); _filter.Margin = new Thickness(4, 0, 4, 8); filePanel.Children.Add(_filter);
        Grid.SetRow(_kindFilter, 2); _kindFilter.Margin = new Thickness(4, 0, 4, 8); filePanel.Children.Add(_kindFilter);
        var fileBody = new Grid { Children = { _files, _emptyFiles } };
        Grid.SetRow(fileBody, 3); filePanel.Children.Add(fileBody);
        var workspace = new Grid(); workspace.Children.Add(filePanel); workspace.Children.Add(reader);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, HorizontalAlignment = HorizontalAlignment.Stretch };
        Grid.SetColumn(splitter, 1); workspace.Children.Add(splitter);
        void Adapt(double width)
        {
            var wide = width >= 980;
            workspace.ColumnDefinitions = new ColumnDefinitions(wide ? "300,5,*" : "*");
            workspace.RowDefinitions = new RowDefinitions(wide ? "*" : "220,*");
            Grid.SetColumn(reader, wide ? 2 : 0); Grid.SetRow(reader, wide ? 0 : 1);
            splitter.IsVisible = wide;
            workspace.ColumnDefinitions[0].MinWidth = wide ? 220 : 0;
            if (wide) workspace.ColumnDefinitions[2].MinWidth = 400;
            selectedHeader.ColumnDefinitions = new ColumnDefinitions(wide ? "*,Auto" : "*");
            selectedHeader.RowDefinitions = new RowDefinitions(wide ? "Auto" : "Auto,Auto");
            Grid.SetColumn(actions, wide ? 1 : 0); Grid.SetRow(actions, wide ? 0 : 1);
            filePanel.ColumnDefinitions = new ColumnDefinitions(wide ? "*" : "*,180");
            filePanel.RowDefinitions = new RowDefinitions(wide ? "Auto,Auto,Auto,*" : "Auto,Auto,*");
            fileHeader.Orientation = wide ? Orientation.Vertical : Orientation.Horizontal;
            fileHeader.Spacing = wide ? 4 : 12;
            Grid.SetColumnSpan(fileHeader, wide ? 1 : 2);
            Grid.SetRow(_kindFilter, wide ? 2 : 1); Grid.SetColumn(_kindFilter, wide ? 0 : 1);
            Grid.SetRow(fileBody, wide ? 3 : 2); Grid.SetColumnSpan(fileBody, wide ? 1 : 2);
            filePanel.Margin = wide ? new Thickness(0, 0, 12, 0) : new Thickness(0, 0, 0, 8);
        }
        Adapt(Width); SizeChanged += (_, _) => Adapt(Bounds.Width);
        var body = new Grid { Margin = new Thickness(16, 8), RowDefinitions = new RowDefinitions("Auto,*"), Children = { details } };
        Grid.SetRow(workspace, 1); body.Children.Add(workspace);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(new CubaneTitleBar());
        Grid.SetRow(body, 1); layout.Children.Add(body); Content = layout;
        _files.SelectionChanged += (_, _) => { if (!_restoring) SelectFile(); };
        _filter.TextChanged += (_, _) => FilterFiles();
        _notice.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) _notice.IsVisible = !string.IsNullOrWhiteSpace(_notice.Text); };
        _kindFilter.SelectionChanged += (_, _) => FilterFiles();
        AutomationProperties.SetName(_filter, "Rechercher parmi les fichiers du tour");
        AutomationProperties.SetName(_kindFilter, "Filtrer par type de modification");
        _blocks.SelectionChanged += (_, _) => _restoreBlock.IsEnabled = !_restoring && _blocks.SelectedItem is RestoreBlock;
        _restoreFile.Click += async (_, _) => await RestoreAsync(false);
        _restoreBlock.Click += async (_, _) => await RestoreAsync(true);
        _keep.Click += async (_, _) => await KeepAsync();
        _recover.Click += async (_, _) => await RecoverAsync();
        _open.Click += async (_, _) => await NavigateAsync();
        _diffView.OpenRequested += async () => await NavigateAsync();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        FilterFiles();
        if (changes.Changes.Count == 0) _notice.Text = "Aucun changement constaté dans les fichiers suivis.";
    }

    private static AvaloniaEdit.TextEditor Editor(string name)
    {
        var editor = new AvaloniaEdit.TextEditor { IsReadOnly = true, ShowLineNumbers = true,
            FontFamily = new FontFamily(OperatingSystem.IsWindows() ? "Consolas" : "DejaVu Sans Mono"), FontSize = 14 };
        editor.Bind(BackgroundProperty, editor.GetResourceObservable("CubaneEditorBrush"));
        editor.Bind(ForegroundProperty, editor.GetResourceObservable("CubaneTextBrush"));
        AutomationProperties.SetName(editor, name);
        return editor;
    }

    private static string Kind(FileChangeKind kind) => kind switch
    { FileChangeKind.Created => "Créé (+)", FileChangeKind.Deleted => "Supprimé (−)", _ => "Modifié (~)" };

    private void FilterFiles()
    {
        var previous = SelectedFile;
        var kind = _kindFilter.SelectedIndex switch { 1 => FileChangeKind.Modified, 2 => FileChangeKind.Created, 3 => FileChangeKind.Deleted, _ => (FileChangeKind?)null };
        var tree = ChangeFileTree.Build(_allFiles, _filter.Text, kind);
        _files.ItemsSource = tree;
        IEnumerable<ChangeFileTree> Leaves(IEnumerable<ChangeFileTree> nodes) => nodes.SelectMany(n => n.IsDirectory ? Leaves(n.Children) : new[] { n });
        var leaves = Leaves(tree).ToList();
        _fileCount.Text = $"{leaves.Count} / {_allFiles.Count} fichiers · {_allFiles.Count(f => f.Kind == FileChangeKind.Created)} créés · {_allFiles.Count(f => f.Kind == FileChangeKind.Deleted)} supprimés";
        _emptyFiles.IsVisible = leaves.Count == 0;
        _files.SelectedItem = leaves.FirstOrDefault(n => n.File == previous) ?? leaves.FirstOrDefault();
        if (leaves.Count == 0)
        {
            _summary.Text = "Aucun fichier sélectionné"; _filePath.Text = "Modifiez la recherche ou le type de modification.";
            _notice.Text = ""; _navigationStatus.Text = ""; _before.Text = _after.Text = "";
            _comparison = []; DisplayLines(); _open.IsEnabled = false;
            _restoreFile.IsEnabled = _restoreBlock.IsEnabled = _keep.IsEnabled = _recover.IsEnabled = false;
            _blocks.ItemsSource = null; _restoreStatus.Text = "Sélectionnez un fichier pour consulter les actions disponibles.";
        }
    }

    private void SelectFile()
    {
        if (SelectedFile is not { } file)
        {
            _summary.Text = (_files.SelectedItem as ChangeFileTree)?.Name ?? "Aucun fichier sélectionné";
            _filePath.Text = (_files.SelectedItem as ChangeFileTree)?.RelativePath ?? "";
            _notice.Text = "Sélectionnez un fichier pour afficher ses différences.";
            _before.Text = _after.Text = ""; _comparison = []; DisplayLines();
            _open.IsEnabled = _restoreFile.IsEnabled = _restoreBlock.IsEnabled = _keep.IsEnabled = _recover.IsEnabled = false;
            _blocks.ItemsSource = null; _restoreStatus.Text = ""; _navigationStatus.Text = "";
            return;
        }
        _comparison = file.BeforeText is { } before && file.AfterText is { } after ? LineComparison.Compare(before, after) : [];
        _before.Text = file.BeforeText ?? "Contenu avant indisponible.";
        _after.Text = file.AfterText ?? "Contenu après indisponible.";
        _summary.Text = file.RelativePath.Replace('\\', '/').Split('/')[^1] + (_comparison.Count > 0
            ? $" · +{_comparison.Count(l => l.Kind == ComparisonLineKind.Added)} / −{_comparison.Count(l => l.Kind == ComparisonLineKind.Removed)} ligne(s)" : "");
        _filePath.Text = $"{Kind(file.Kind)} · {file.RelativePath}"; ToolTip.SetTip(_filePath, file.RelativePath);
        ToolTip.SetTip(_summary, _summary.Text);
        _notice.Text = file.ComparisonNote;
        if (file.BeforeText is null || file.AfterText is null)
            _notice.Text = string.IsNullOrEmpty(file.ComparisonNote) ? "Comparaison indisponible : ce tour ne contient pas les états avant/après (ancien historique ou contenu non capturé)." : file.ComparisonNote;
        else if (_comparison.All(l => l.Kind == ComparisonLineKind.Unchanged))
            _notice.Text += " Aucun changement textuel visible : métadonnées, encodage ou contenu masqué peuvent avoir changé.";
        _navigationStatus.Text = "Sélectionnez une ligne puis ouvrez-la dans le code (Entrée ou double-clic). Les numéros correspondent aux relevés du tour.";
        _open.IsEnabled = file.Kind != FileChangeKind.Deleted && _navigate is not null;
        DisplayLines();
        RefreshRestoration(file);
    }

    private void RefreshRestoration(FileChange file)
    {
        _restoreFile.IsEnabled = _restoreBlock.IsEnabled = _keep.IsEnabled = _recover.IsEnabled = false;
        _blocks.ItemsSource = null;
        _restoreStatus.Text = file.RestorationNote ?? "Ce tour ne contient pas de point de restauration exact (ancien historique ou contenu non capturé).";
        if (_restoreStore is null || file.RestorePointId is null) return;
        try
        {
            var point = _restoreStore.Load(file.RestorePointId);
            _blocks.ItemsSource = ChangeRestoreStore.Blocks(point);
            _blocks.SelectedIndex = _blocks.ItemCount > 0 ? 0 : -1;
            _restoreFile.IsEnabled = _keep.IsEnabled = true;
            _restoreFile.Content = file.Kind == FileChangeKind.Created ? "Supprimer le fichier créé…" :
                file.Kind == FileChangeKind.Deleted ? "Recréer le fichier supprimé…" : "Restaurer le fichier…";
            _recover.IsEnabled = _restoreStore.Recoveries(point.Id).Count > 0;
            _restoreStatus.Text = (point.KeptAt is { } kept ? $"Modifications relues et conservées le {kept.ToLocalTime():dd/MM/yyyy à HH:mm:ss}. " : "Point de restauration exact disponible. ") +
                (_restoreStore.IsPersistent ? "Conservé avec l’historique de la conversation." : "En mémoire uniquement : historique désactivé.");
        }
        catch (Exception ex) when (IsRestoreError(ex)) { _restoreStatus.Text = "Retour arrière indisponible : " + ex.Message; }
    }

    private async Task KeepAsync()
    {
        if (_restoring || _restoreStore is null || SelectedFile is not { RestorePointId: { } id } file) return;
        try { await _restoreStore.MarkKeptAsync(id); RefreshRestoration(file); }
        catch (Exception ex) when (IsRestoreError(ex)) { _restoreStatus.Text = ex.Message; }
    }

    private async Task RestoreAsync(bool block)
    {
        if (_restoring || _restoreStore is null || SelectedFile is not { RestorePointId: { } id } file) return;
        if (block && _blocks.SelectedItem is not RestoreBlock) return;
        await ExecuteRestorationAsync(file, id, block ? (_blocks.SelectedItem as RestoreBlock)?.Index : null);
    }

    private async Task RecoverAsync()
    {
        if (_restoring || _restoreStore is null || SelectedFile is not { RestorePointId: { } id } file) return;
        try
        {
            var recoveries = _restoreStore.Recoveries(id);
            var index = await DialogWindow.ShowListAsync(this, "Annuler une restauration", "Choisissez la copie de secours à restaurer. Le contenu actuel sera vérifié avant toute écriture.",
                recoveries.Select(p => $"{p.Created.ToLocalTime():dd/MM/yyyy HH:mm:ss.fff} · {(p.Before is null ? "fichier absent" : "état avant le retour arrière")}{(!p.Completed ? " · opération interrompue ou non validée" : "")}").ToArray(), "Prévisualiser");
            if (index >= 0 && index < recoveries.Count) await ExecuteRestorationAsync(file, recoveries[index].Id, null);
        }
        catch (Exception ex) when (IsRestoreError(ex)) { _restoreStatus.Text = ex.Message; }
    }

    private async Task ExecuteRestorationAsync(FileChange file, string id, int? block)
    {
        if (_restoreStore is null) return;
        _restoring = true;
        _files.IsEnabled = false;
        _filter.IsEnabled = _kindFilter.IsEnabled = false;
        _restoreFile.IsEnabled = _restoreBlock.IsEnabled = _keep.IsEnabled = _recover.IsEnabled = false;
        string? status = null;
        try
        {
            var path = _restoreStore.Load(id).Path;
            if (_restoreGuard?.Invoke(path) is { } warning) throw new IOException(warning);
            var plan = await _restoreStore.PrepareAsync(id, block);
            if (!await new RestorePreviewWindow(plan).ShowDialog<bool>(this)) { status = "Restauration annulée. Aucun fichier modifié."; return; }
            if (_restoreGuard?.Invoke(path) is { } changed) throw new IOException(changed);
            await _restoreStore.ApplyAsync(plan);
            status = "Retour arrière effectué. La copie de secours est accessible dans « Annuler une restauration… ». Les comparaisons du tour restent inchangées.";
            if (_restored is not null) await _restored();
        }
        catch (Exception ex) when (IsRestoreError(ex)) { status = "Restauration refusée : " + ex.Message; }
        finally
        {
            _restoring = false; _files.IsEnabled = true;
            _filter.IsEnabled = _kindFilter.IsEnabled = true;
            RefreshRestoration(file);
            if (status is not null) _restoreStatus.Text = status;
        }
    }

    private static bool IsRestoreError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException;

    private void DisplayLines()
    {
        _diffView.SetComparison(_comparison);
    }

    private async Task NavigateAsync()
    {
        if (SelectedFile is not { } file || file.Kind == FileChangeKind.Deleted || _navigate is null) return;
        try
        {
            var path = file.FullPath ?? (_root is null ? null : Path.GetFullPath(Path.Combine(_root, file.RelativePath)));
            if (path is null || !File.Exists(path)) { _navigationStatus.Text = "Fichier introuvable sur disque. Les états capturés restent consultables."; return; }
            if (file.AfterHash is not null)
            {
                using var stream = File.OpenRead(path);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
                if (hash != file.AfterHash) { _navigationStatus.Text = "Le fichier a changé depuis ce tour : les numéros de ligne peuvent être décalés. Consultez le fichier depuis l’explorateur."; return; }
            }
            var row = _diffView.SelectedLine;
            var line = row?.AfterLine ?? (row is null ? 1 : _comparison.SkipWhile(l => l != row).FirstOrDefault(l => l.AfterLine.HasValue)?.AfterLine
                ?? _comparison.LastOrDefault(l => l.AfterLine.HasValue)?.AfterLine ?? 1);
            await _navigate(path, line);
            Owner?.Activate();
            _navigationStatus.Text = $"Ouvert dans le code à la ligne {line}. Un éventuel tampon non enregistré reste préservé.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { _navigationStatus.Text = "Ouverture impossible : " + ex.Message; }
    }
}
