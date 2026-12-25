using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Cubane.Core.Agents.ClaudeCode;
using Cubane.Core.Agents.Configuration;
using Cubane.Core.Files;

namespace Cubane.App.Views;

public sealed class ClaudeLibraryWindow : ClaudeWindow
{
    private readonly ClaudeLibrary _library = new();
    private readonly bool _skills;
    private readonly Func<AgentConfigurationFile, string, string?>? _guard;
    private readonly ListBox _list = Choices<ClaudeResource>("Résultats", r => r.Name, r => r.Online && r.Summary != "" ? r.Summary : r.Source);
    private readonly TextBox _search = Named(new TextBox { PlaceholderText = "Rechercher par nom ou chemin" }, "Rechercher");
    private readonly TextBlock _folder = Hint("");
    private readonly TextBlock _title = Heading("", 16);
    private readonly TextBlock _source = Hint("");
    private readonly SelectableTextBlock _preview = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly ScrollViewer _scroll = new();
    private readonly Button _install;
    private readonly Button _open;
    private readonly Button _files;
    private readonly CancellationTokenSource _stop = new();
    private ClaudeSearchResult _results = new([], false);
    private string? _project;
    private ClaudePackage? _package;
    private int _version;
    private bool _saving;
    public string? OpenPath { get; private set; }

    public ClaudeLibraryWindow(bool skills, string? project, Func<AgentConfigurationFile, string, string?>? guard = null)
        : base(skills ? "Skills de Claude Code" : "Artefacts")
    {
        _skills = skills;
        _project = project;
        _guard = guard;
        _folder.TextWrapping = TextWrapping.NoWrap;
        _folder.TextTrimming = TextTrimming.CharacterEllipsis;
        if (skills) _search.PlaceholderText = "Rechercher par nom, chemin ou description";
        else _preview.FontFamily = new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");
        Header.Children.Add(Line(_folder, ActionButton("Changer de projet…", async () =>
        {
            if (await Dialogs.PickFolderAsync("Projet de destination") is { } path)
            {
                _project = path;
                await ShowProjectAsync();
            }
        })));
        var local = ActionButton("Parcourir un dossier…", async () =>
        {
            if (await Dialogs.PickFolderAsync(skills ? "Dossier de skills" : "Dossier des artefacts exportés") is { } root)
                await LoadAsync(() => Task.FromResult(ClaudeLibrary.Search(root, skills, "Dossier", _stop.Token)));
        });
        var browse = skills
            ? ActionButton("Catalogue Anthropic", () => LoadAsync(() => _library.BrowseAnthropicAsync(_stop.Token)))
            : ActionButton("Importer un fichier…", PickArtifactAsync);
        if (skills) ToolTip.SetTip(browse, "Télécharger le catalogue depuis GitHub · anthropics/skills");
        Header.Children.Add(_search);
        Header.Children.Add(Actions(ActionButton(skills ? "Mes skills" : "Projet", ShowProjectAsync), local, browse));
        _install = ActionButton("Ajouter au projet…", InstallAsync, true);
        _files = ActionButton("Fichiers inclus", async () =>
        {
            if (_package is not { } package) return;
            var files = package.Paths.Order().ToArray();
            var index = await Dialogs.PickAsync(package.Entry.Name, "Consulter un fichier sans l’exécuter", files, "Lire");
            if (index >= 0) await Dialogs.ShowTextPreviewAsync(files[index], package.ReadSource(files[index]));
        });
        _open = ActionButton(skills ? "Modifier…" : "Ouvrir dans l’éditeur", OpenAsync);
        var detail = new Grid { RowDefinitions = new("*,Auto"), RowSpacing = 10 };
        _scroll.Content = new StackPanel { Spacing = 10, Children = { _title, _source, _preview } };
        Add(detail, _scroll);
        Add(detail, Actions(_install, _files, _open), 1);
        Split(_list, detail);
        _list.SelectionChanged += async (_, _) => await PreviewAsync();
        _search.TextChanged += (_, _) => { if (Header.IsEnabled) Filter(); };
        Opened += async (_, _) => { _search.Focus(); await ShowProjectAsync(); };
        Closing += (_, e) => { if (_saving) e.Cancel = true; };
        Closed += (_, _) => { _version++; _stop.Cancel(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private Task ShowProjectAsync()
    {
        _folder.Text = _project == null ? "Choisissez un projet pour ajouter des fichiers." : "Projet  ·  " + _project;
        ToolTip.SetTip(_folder, _project);
        var project = _project;
        return LoadAsync(() =>
        {
            var root = project == null ? null : _skills ? ClaudeLibrary.Destination(project, true) : project;
            var results = root != null && Directory.Exists(root)
                ? ClaudeLibrary.Search(root, _skills, "Projet", _stop.Token) : new ClaudeSearchResult([], false);
            if (!_skills || !Directory.Exists(ClaudeLibrary.ProfileSkills())) return Task.FromResult(results);
            var user = ClaudeLibrary.Search(ClaudeLibrary.ProfileSkills(), true, "Profil", _stop.Token);
            return Task.FromResult(new ClaudeSearchResult([.. results.Items, .. user.Items], results.Incomplete || user.Incomplete));
        });
    }

    private async Task PickArtifactAsync()
    {
        var paths = await Dialogs.PickFilesAsync("Choisir des sources exportées de Claude");
        if (paths.Count == 0) return;
        await LoadAsync(() => Task.FromResult(new ClaudeSearchResult(paths.Select(path =>
            new ClaudeResource(Path.GetFileName(path), "Import · " + path, path, false)).ToArray(), false)));
    }

    private async Task LoadAsync(Func<Task<ClaudeSearchResult>> load)
    {
        Header.IsEnabled = false;
        _results = new([], false);
        _search.Text = "";
        _list.ItemsSource = null;
        ResetPreview();
        _title.Text = "Chargement…";
        Status.Text = "";
        try
        {
            _results = await Task.Run(load, _stop.Token);
            Filter();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _title.Text = "Chargement impossible";
            _source.Text = ex.Message;
        }
        finally { Header.IsEnabled = true; }
    }

    private void Filter()
    {
        var visible = _results.Items.Where(r => r.Matches(_search.Text)).ToArray();
        Status.Text = (visible.Length > 1 ? $"{visible.Length} résultats" : $"{visible.Length} résultat") +
            (_results.Incomplete ? " · Recherche partielle (limite ou accès refusé)"
                : _skills ? "   ·   Vérifiez les instructions et les fichiers avant l’ajout." : "   ·   Sources locales et exports Claude en UTF-8. Aucun script exécuté.");
        _list.SelectedIndex = -1;
        ResetPreview();
        _list.ItemsSource = visible;
        if (visible.Length > 0) _list.SelectedIndex = 0;
        else
        {
            _title.Text = "Aucun résultat";
            _source.Text = _results.Items.Count != 0 ? "Essayez un autre nom ou chemin." : _skills
                ? "Consultez le catalogue Anthropic ou choisissez un dossier contenant des fichiers SKILL.md."
                : "Choisissez un dossier ou importez une source HTML, SVG, Markdown, Mermaid, JavaScript ou texte.";
        }
    }

    private void ResetPreview()
    {
        _version++;
        _package = null;
        _install.IsVisible = _open.IsVisible = _files.IsVisible = false;
        _title.Text = _preview.Text = _source.Text = "";
        _scroll.ScrollToHome();
    }

    private async Task PreviewAsync()
    {
        ResetPreview();
        if (_list.SelectedItem is not ClaudeResource entry) return;
        var version = _version;
        _title.Text = entry.Name;
        _source.Text = "Lecture…";
        try
        {
            var package = await Task.Run(() => _library.Prepare(entry));
            if (version != _version) return;
            _package = package;
            _preview.Text = package.Preview;
            _source.Text = entry.Online ? entry.Source : entry.Location;
            ToolTip.SetTip(_source, _source.Text);
            _files.IsVisible = _skills;
            var installed = _project != null && !entry.Online && FileSystemOperations.IsSameOrChild(entry.Location, ClaudeLibrary.Destination(_project, _skills));
            _open.IsVisible = _skills ? installed : !entry.Online;
            _install.IsVisible = !installed;
            _install.IsEnabled = _project != null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (version == _version) _source.Text = ex.Message;
        }
    }

    private async Task InstallAsync()
    {
        if (_project == null || _package is not { } package) return;
        var target = package.Target(_project);
        var info = _skills
            ? $"Claude Code pourra utiliser cette compétence et ses scripts. Vérifiez la source et les {package.Paths.Count} fichier(s)."
            : "Une copie locale sera créée sans exécuter son contenu.";
        if (!await Dialogs.ConfirmAsync(Title!, $"{info}\n\n{target}", "Ajouter")) return;
        if (_skills)
        {
            var path = Path.Combine(target, "SKILL.md");
            var file = new ClaudeProjectDirectory(_project).DefinitionFor(path);
            if (_guard?.Invoke(file, path) is { } error) throw new InvalidOperationException(error);
        }
        _saving = true;
        Body.IsEnabled = false;
        try
        {
            await Task.Run(() => package.Install(_project));
            await ShowProjectAsync();
            _list.SelectedItem = _results.Items.FirstOrDefault(e => e.Location == (_skills ? Path.Combine(target, "SKILL.md") : target));
            Status.Text = _skills ? "Skill ajouté. Ouvrez une nouvelle conversation Claude Code pour l’utiliser." : "Artefact ajouté dans .cubane/artifacts.";
        }
        finally { Body.IsEnabled = true; _saving = false; }
    }

    private async Task OpenAsync()
    {
        if (_package == null) return;
        var path = _package.Entry.Location;
        if (!_skills) { OpenPath = path; Close(); return; }
        var file = new ClaudeProjectDirectory(_project!).DefinitionFor(path);
        await new AgentConfigurationWindow(_project, "claude-code", _guard, file).ShowDialog(this);
        await PreviewAsync();
    }
}
