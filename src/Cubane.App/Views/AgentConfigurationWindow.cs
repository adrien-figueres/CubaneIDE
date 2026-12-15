using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Cubane.App.Services;
using Cubane.Core.Agents.Configuration;

namespace Cubane.App.Views;

/// <summary>Éditeur des fichiers natifs des CLI ; ne lance aucun agent.</summary>
public sealed class AgentConfigurationWindow : Window
{
    private sealed class Draft(AgentConfigurationSnapshot snapshot)
    {
        public AgentConfigurationSnapshot Snapshot { get; set; } = snapshot;
        public string Text { get; set; } = snapshot.Content;
        public bool IsDirty => Text != Snapshot.Content;
    }

    private static readonly string[] ProviderIds = ["claude-code", "codex", "gemini"];
    private readonly Dictionary<string, Draft> _drafts = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly DialogService _dialogs;
    private readonly Func<AgentConfigurationFile, string, string?>? _writeGuard;
    private readonly AgentConfigurationFile? _projectFile;
    private readonly ComboBox _provider = new() { ItemsSource = new[] { "Claude Code", "Codex", "Gemini CLI" }, MinWidth = 140 };
    private readonly ComboBox _file = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _folder = new() { IsReadOnly = true };
    private readonly SelectableTextBlock _path = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock _guide = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBox _editor = new() { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace"), FontSize = 14, IsReadOnly = true };
    private readonly MarkdownView _markdown = new() { Margin = new Thickness(24), MaxWidth = 900 };
    private readonly ScrollViewer _markdownScroll = new() { IsVisible = false };
    private readonly Button _readMarkdown = new() { Content = "Lire le Markdown", IsVisible = false };
    private readonly Button _save = new() { Content = "Enregistrer ce fichier…", IsEnabled = false };
    private readonly Button _choose = new() { Content = "Choisir un dossier…" };
    private readonly Button _reload = new() { Content = "Recharger" };
    private readonly Button _template = new() { Content = "Insérer un modèle" };
    private readonly Button _claudeDirectory = new() { Name = "BrowseClaudeProject", Content = "Dossier .claude du projet…" };
    private readonly Expander _wizard = new() { Header = "Rédiger des consignes guidées", IsVisible = false };
    private string? _projectDirectory;
    private Draft? _active;
    private bool _busy, _loading, _allowClose, _confirmingClose;

    public AgentConfigurationWindow(string? projectDirectory, string? providerId = null,
        Func<AgentConfigurationFile, string, string?>? writeGuard = null, AgentConfigurationFile? projectFile = null)
    {
        _provider.Name = "AgentFileProvider"; _file.Name = "AgentFileChoice"; _editor.Name = "AgentFileEditor"; _status.Name = "AgentFileStatus";
        _save.Name = "SaveAgentFile"; _reload.Name = "ReloadAgentFile"; _template.Name = "AgentFileTemplate";
        _projectDirectory = projectDirectory;
        _writeGuard = writeGuard;
        _projectFile = projectFile;
        _dialogs = new(this);
        Title = "Fichiers des agents — Cubane";
        Width = 1040; Height = 820; MinWidth = 640; MinHeight = 520;
        ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));
        _file.ItemTemplate = new FuncDataTemplate<AgentConfigurationFile>((item, _) => new TextBlock { Text = item?.Label, TextWrapping = TextWrapping.Wrap });
        var top = new StackPanel { Spacing = 8 };
        top.Children.Add(new TextBlock { Text = "Instructions et configuration des agents", FontSize = 18, FontWeight = FontWeight.SemiBold });
        var selectors = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8 };
        selectors.Children.Add(_provider); Grid.SetColumn(_file, 1); selectors.Children.Add(_file); top.Children.Add(selectors);
        var folders = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 8 };
        folders.Children.Add(new TextBlock { Text = "Dossier du projet", VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_folder, 1); folders.Children.Add(_folder); Grid.SetColumn(_choose, 2); folders.Children.Add(_choose); top.Children.Add(folders);
        top.Children.Add(_path); top.Children.Add(_guide);
        var docs = new Button { Content = VectorIcon.Label("↗", "Documentation officielle") };
        docs.Click += async (_, _) =>
        {
            if (_file.SelectedItem is not AgentConfigurationFile definition) return;
            try { await Launcher.LaunchUriAsync(new Uri(definition.DocumentationUrl)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { await _dialogs.ShowMessageAsync("Documentation indisponible", ex.Message); }
        };
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { _readMarkdown, docs, _reload, _template, _claudeDirectory }) { button.Margin = new(0,0,8,4); actions.Children.Add(button); }
        top.Children.Add(actions);
        top.Children.Add(BuildWizard());
        top.Children.Add(new TextBlock { Text = "Documentation vérifiée le 04/12/2026. Chemins du profil natif de Cubane (profils WSL distincts). Pour vérifier la prise en compte, ouvrez une nouvelle conversation après l’enregistrement. Les options de modèle et d’autorisation envoyées par Cubane peuvent être prioritaires sur ces fichiers.", TextWrapping = TextWrapping.Wrap, FontSize = 12 });
        var topScroll = new ScrollViewer { Content = top, MaxHeight = 330, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        SizeChanged += (_, _) => topScroll.MaxHeight = Math.Clamp(Bounds.Height * 0.43, 190, 350);
        var body = new Grid { Margin = new(16), RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 10 };
        body.Children.Add(topScroll);
        _markdownScroll.Content = _markdown;
        var editing = new Panel(); editing.Children.Add(_editor); editing.Children.Add(_markdownScroll);
        Grid.SetRow(editing, 1); body.Children.Add(editing);
        _readMarkdown.Click += (_, _) =>
        {
            _markdownScroll.IsVisible = !_markdownScroll.IsVisible;
            _markdown.Markdown = _editor.Text ?? "";
            _readMarkdown.Content = _markdownScroll.IsVisible ? "Modifier le Markdown" : "Lire le Markdown";
            _editor.IsVisible = !_markdownScroll.IsVisible;
        };
        Grid.SetRow(_status, 2); body.Children.Add(_status);
        var close = new Button { Content = "Fermer" };
        close.Click += (_, _) => Close();
        _save.Classes.Add("accent");
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { close, _save } };
        Grid.SetRow(footer, 3); body.Children.Add(footer);
        var layout = new Grid { RowDefinitions = new("Auto,*"), Children = { new CubaneTitleBar { ShowMinimizeButton = false } } };
        Grid.SetRow(body, 1); layout.Children.Add(body); Content = layout;
        AutomationPropertiesHelper.SetName(_provider, "Agent à configurer");
        AutomationPropertiesHelper.SetName(_file, "Fichier et portée");
        AutomationPropertiesHelper.SetName(_folder, "Dossier du projet à configurer");
        AutomationPropertiesHelper.SetName(_editor, "Contenu du fichier de l’agent");
        ScrollViewer.SetVerticalScrollBarVisibility(_editor, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_editor, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        _editor.TextChanged += (_, _) => { if (_markdownScroll.IsVisible) _markdown.Markdown = _editor.Text ?? ""; if (!_loading && _active is not null) { _active.Text = _editor.Text ?? ""; UpdateStatus(); } };
        _provider.SelectionChanged += (_, _) => SelectProvider();
        _file.SelectionChanged += async (_, _) => { if (!_loading) await LoadSelectedAsync(); };
        _choose.Click += async (_, _) =>
        {
            var folder = await _dialogs.PickFolderAsync("Choisir le projet ou sous-dossier à configurer");
            if (folder is null) return;
            _projectDirectory = folder;
            await LoadSelectedAsync();
        };
        _reload.Click += async (_, _) =>
        {
            CaptureDraft();
            if (_active is { IsDirty: true } && !await _dialogs.ConfirmAsync("Recharger le fichier", "Abandonner le brouillon affiché et relire le disque ?", "Recharger")) return;
            if (_active is not null) _drafts.Remove(_active.Snapshot.Path);
            await LoadSelectedAsync();
        };
        _template.Click += async (_, _) =>
        {
            if (_active is null) return;
            if (!string.IsNullOrWhiteSpace(_editor.Text) && !await _dialogs.ConfirmAsync("Insérer un modèle", "Remplacer le brouillon affiché par le modèle ? Le fichier sur disque ne sera écrit qu’après l’enregistrement.", "Remplacer le brouillon")) return;
            _editor.Text = _active.Snapshot.Definition.Template;
        };
        _save.Click += async (_, _) => await SaveAsync();
        _claudeDirectory.Click += async (_, _) =>
        {
            if (_busy || _projectDirectory is null) return;
            CaptureDraft();
            try
            {
                await new ClaudeProjectDirectoryWindow(_projectDirectory, _writeGuard).ShowDialog(this);
                // Un fichier peut avoir été changé dans l'explorateur : ne recharger que le brouillon intact.
                if (_active is { IsDirty: false }) _drafts.Remove(_active.Snapshot.Path);
                await LoadSelectedAsync();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            { await _dialogs.ShowMessageAsync("Dossier .claude indisponible", ex.Message); }
        };
        Closing += async (_, e) =>
        {
            if (_allowClose) return;
            if (_busy) { e.Cancel = true; return; }
            CaptureDraft();
            if (!_drafts.Values.Any(d => d.IsDirty)) return;
            e.Cancel = true;
            if (_confirmingClose) return;
            _confirmingClose = true;
            try
            {
                if (await _dialogs.ConfirmAsync("Brouillons non enregistrés", "Fermer et abandonner les brouillons non enregistrés des fichiers des agents ?", "Abandonner les brouillons"))
                { _allowClose = true; Close(); }
            }
            finally { _confirmingClose = false; }
        };
        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { e.Handled = true; if (!_busy) await SaveAsync(); }
        };
        Opened += (_, _) => _provider.SelectedIndex = Math.Max(0, Array.IndexOf(ProviderIds, providerId));
    }

    private Expander BuildWizard()
    {
        var fields = new[] { ("Contexte et objectif", "Décrivez le projet"), ("Conventions", "Style et règles de code"),
            ("Compilation", "Commandes vérifiées"), ("Tests", "Commandes et prérequis"), ("Contraintes", "Fichiers à préserver, autorisations…") };
        var panel = new StackPanel { Spacing = 6 };
        var inputs = new List<(string Title, TextBox Input)>();
        foreach (var (title, placeholder) in fields)
        {
            panel.Children.Add(new TextBlock { Text = title, FontSize = 12 });
            var input = new TextBox { PlaceholderText = placeholder, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 100 };
            AutomationPropertiesHelper.SetName(input, title); inputs.Add((title, input)); panel.Children.Add(input);
        }
        var insert = new Button { Content = "Ajouter ces consignes au brouillon" };
        insert.Click += (_, _) =>
        {
            if (_active?.Snapshot.Definition.Kind != AgentFileKind.Instructions) return;
            var added = AgentConfigurationEditor.BuildInstructions(inputs.Select(f => (f.Title, f.Input.Text)));
            if (added.Length > 0) _editor.Text = (_editor.Text ?? "").TrimEnd() + "\n\n" + added;
        };
        panel.Children.Add(insert); _wizard.Content = panel; return _wizard;
    }

    private void SelectProvider()
    {
        if (_provider.SelectedIndex < 0) return;
        _loading = true;
        _file.ItemsSource = _projectFile is not null ? new[] { _projectFile }
            : AgentConfigurationCatalog.Files.Where(f => f.ProviderId == ProviderIds[_provider.SelectedIndex]).ToArray();
        _file.SelectedIndex = 0;
        _loading = false;
        _ = LoadSelectedAsync();
    }

    private async Task LoadSelectedAsync()
    {
        if (_busy || _file.SelectedItem is not AgentConfigurationFile definition) return;
        CaptureDraft();
        SetBusy(true);
        _folder.Text = _projectDirectory ?? "Choisissez un dossier pour les fichiers du projet";
        _active = null; _loading = true; _editor.Text = ""; _editor.IsReadOnly = true;
        _markdownScroll.IsVisible = false;
        _editor.IsVisible = true;
        _readMarkdown.Content = "Lire le Markdown";
        _readMarkdown.IsVisible = Path.GetExtension(definition.RelativePath).Equals(".md", StringComparison.OrdinalIgnoreCase);
        _wizard.IsVisible = definition.Kind == AgentFileKind.Instructions;
        _template.IsVisible = definition.Kind != AgentFileKind.Text;
        _claudeDirectory.IsVisible = _projectFile is null && definition.ProviderId == "claude-code";
        _guide.Text = definition.Purpose + "\n" + AgentConfigurationCatalog.Guidance(definition.ProviderId);
        _path.Text = "";
        try
        {
            var path = definition.ResolvePath(_projectDirectory, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            _path.Text = path;
            if (!_drafts.TryGetValue(path, out var draft))
            {
                draft = new(await AgentConfigurationEditor.LoadAsync(definition, path));
                _drafts.Add(path, draft);
            }
            _active = draft; _editor.Text = draft.Text; _editor.IsReadOnly = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { _status.Text = ex.Message; }
        finally { _loading = false; SetBusy(false); if (_active is not null) UpdateStatus(); }
    }

    private void UpdateStatus()
    {
        if (_active is null) { _save.IsEnabled = false; return; }
        var validation = AgentConfigurationEditor.Validate(_active.Snapshot.Definition, _active.Text);
        _status.Text = validation ?? (_active.IsDirty ? "Brouillon modifié — aucun changement écrit sur disque." : _active.Snapshot.Exists ? "Fichier existant chargé." : "Fichier absent. Rédigez son contenu ou insérez un modèle pour le créer.");
        if (_active.Snapshot.Definition.Kind == AgentFileKind.Toml)
            _status.Text += " La syntaxe TOML et les clés sont à vérifier dans la documentation de Codex.";
        if (_active.Snapshot.Definition.Kind == AgentFileKind.Json)
            _status.Text += " Contrôle de syntaxe JSON uniquement ; les clés dépendent de la version de la CLI.";
        _save.IsEnabled = !_busy && _active.IsDirty && validation is null;
    }

    private void CaptureDraft()
    {
        if (!_loading && _active is not null) _active.Text = _editor.Text ?? "";
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (var control in new Control[] { _provider, _file, _choose, _reload, _template, _editor, _wizard, _claudeDirectory }) control.IsEnabled = !busy;
        _provider.IsEnabled = !busy && _projectFile is null;
        _choose.IsEnabled = !busy && _projectFile is null;
        _claudeDirectory.IsEnabled = !busy && _projectDirectory is not null;
        _save.IsEnabled = !busy && _active is { IsDirty: true };
    }

    private async Task SaveAsync()
    {
        CaptureDraft();
        if (_busy || _active is not { IsDirty: true } draft) return;
        if (AgentConfigurationEditor.Validate(draft.Snapshot.Definition, draft.Text) is { } error)
        { await _dialogs.ShowMessageAsync("Fichier invalide", error); return; }
        SetBusy(true);
        try
        {
            var path = draft.Snapshot.Path;
            if (_writeGuard?.Invoke(draft.Snapshot.Definition, path) is { } blocked)
            { await _dialogs.ShowMessageAsync("Enregistrement impossible", blocked); return; }
            var warning = draft.Snapshot.Format.HasMixedLineEndings ? "\nLes fins de ligne mixtes seront uniformisées selon le format dominant." : "";
            var scope = draft.Snapshot.Definition.Scope == AgentFileScope.User ? "Ce fichier concerne tous les projets de ce profil utilisateur." : "Ce fichier concerne le dossier de projet choisi.";
            if (!await _dialogs.ConfirmAsync("Enregistrer le fichier de l’agent",
                $"{(draft.Snapshot.Exists ? "Remplacer le contenu du fichier existant" : "Créer le fichier")} :\n{path}\n\n{scope}{warning}\n\nEnregistrer le brouillon affiché ?", "Enregistrer")) return;
            if (_writeGuard?.Invoke(draft.Snapshot.Definition, path) is { } changedGuard)
            { await _dialogs.ShowMessageAsync("Enregistrement impossible", changedGuard); return; }
            draft.Snapshot = await AgentConfigurationEditor.SaveAsync(draft.Snapshot, draft.Text, overwriteConfirmed: true);
            draft.Text = draft.Snapshot.Content;
            _loading = true; _editor.Text = draft.Text; _loading = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { await _dialogs.ShowMessageAsync("Fichier non enregistré", ex.Message); }
        finally { SetBusy(false); UpdateStatus(); }
    }
}
