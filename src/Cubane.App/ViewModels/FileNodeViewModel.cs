using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Cubane.Core.Projects;

namespace Cubane.App.ViewModels;

/// <summary>Nœud de l'explorateur. Les dossiers chargent leurs enfants à la première ouverture.</summary>
public partial class FileNodeViewModel : ObservableObject
{
    private static readonly FileNodeViewModel PlaceholderNode = new();
    private bool _loaded;
    private Task? _loadTask;
    private bool _refreshPending;
    private readonly LoadingViewModel? _loading;
    private readonly AndroidTreeEntry? _androidEntry;

    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHtml))]
    [NotifyPropertyChangedFor(nameof(FileIcon))]
    private string _path = string.Empty;
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isSelected;

    private FileNodeViewModel()
    {
        IsPlaceholder = true;
        Name = "…";
    }

    public FileNodeViewModel(string path, bool isDirectory, FileNodeViewModel? parent, LoadingViewModel? loading = null)
    {
        _loading = loading ?? parent?._loading;
        _path = path;
        _name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path));
        if (string.IsNullOrEmpty(_name))
            _name = path;
        IsDirectory = isDirectory;
        Parent = parent;
        if (isDirectory)
            Children.Add(PlaceholderNode);
    }

    public bool IsDirectory { get; }
    public bool IsVirtual => _androidEntry?.IsVirtual == true;
    public bool CanMutate => !IsVirtual && !IsPlaceholder && Parent is not null;
    public bool CanCreate => !IsVirtual && !IsPlaceholder;
    public string Identity => Path + "|" + _androidEntry?.Kind;

    public FileNodeViewModel(AndroidTreeEntry entry, FileNodeViewModel? parent, LoadingViewModel? loading = null)
        : this(entry.Path, entry.IsDirectory, parent, loading)
    {
        _androidEntry = entry;
        Name = entry.Name;
    }
    public bool IsPlaceholder { get; }
    public FileNodeViewModel? Parent { get; private set; }
    public ObservableCollection<FileNodeViewModel> Children { get; } = [];
    public bool IsLoaded => _loaded;

    /// <summary>Fichier HTML : seul type proposé à l'aperçu web depuis l'explorateur.</summary>
    public bool IsHtml => !IsDirectory && !IsPlaceholder && Cubane.Core.Projects.PreviewAddress.IsHtmlFile(Path);

    /// <summary>Glyphe simple, sans dépendance à une police d'icônes.</summary>
    public string Glyph => IsPlaceholder ? string.Empty : IsDirectory ? (IsExpanded ? "▾" : "▸") : "·";

    /// <summary>
    /// Icône du nœud (thème Material Icon Theme) : dossier selon son nom, ouvert ou fermé, et dossier du projet à la
    /// racine ; fichier selon son langage ou son type, comme son onglet dans l'éditeur.
    /// </summary>
    public Avalonia.Media.IImage? FileIcon => IsPlaceholder ? null
        : IsDirectory ? Services.FileIconImages.ForFolder(Path, IsExpanded, isRoot: Parent is null)
        : Services.FileIconImages.ForFile(Path);

    /// <summary>Le thème a changé : rafraîchit l'icône de ce nœud et de ses enfants chargés.</summary>
    public void NotifyIconThemeChanged()
    {
        OnPropertyChanged(nameof(FileIcon));
        foreach (var child in Children)
            if (!child.IsPlaceholder)
                child.NotifyIconThemeChanged();
    }

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(Glyph));
        OnPropertyChanged(nameof(FileIcon));
        if (value && !_loaded)
            _ = LoadAsync();
    }

    /// <summary>Message d'erreur si le dossier n'a pas pu être lu.</summary>
    public string? LoadError { get; private set; }

    public async Task LoadAsync()
    {
        if (!IsDirectory) return;
        if (_loadTask is not null) { await _loadTask; return; }
        try { _loadTask = LoadCoreAsync(); await _loadTask; }
        finally { _loadTask = null; }
        if (_refreshPending) { _refreshPending = false; await LoadAsync(); }
    }

    private async Task LoadCoreAsync()
    {
        using var operation = _loading?.Begin("Lecture de l’explorateur…");
        LoadError = null;
        try
        {
            var entries = await Task.Run(() => _androidEntry is not null
                ? AndroidProjectTree.Children(_androidEntry).ToList()
                : Directory.GetDirectories(Path).Order(StringComparer.OrdinalIgnoreCase)
                    .Select(p => new AndroidTreeEntry(System.IO.Path.GetFileName(p), p, AndroidTreeKind.Directory))
                    .Concat(Directory.GetFiles(Path).Order(StringComparer.OrdinalIgnoreCase)
                        .Select(p => new AndroidTreeEntry(System.IO.Path.GetFileName(p), p, AndroidTreeKind.File))).ToList());
            // Réutiliser les nœuds évite de reconstruire les branches ouvertes et leurs contrôles.
            var existing = Children.Where(c => !c.IsPlaceholder).ToDictionary(c => c.Identity, StringComparer.Ordinal);
            var next = entries.Select(entry =>
            {
                var node = _androidEntry is null ? new FileNodeViewModel(entry.Path, entry.IsDirectory, this)
                    : new FileNodeViewModel(entry, this);
                return existing.GetValueOrDefault(node.Identity) ?? node;
            }).ToList();
            for (var i = 0; i < next.Count; i++)
            {
                if (i < Children.Count && ReferenceEquals(Children[i], next[i])) continue;
                var oldIndex = Children.IndexOf(next[i]);
                if (oldIndex >= 0) Children.Move(oldIndex, i);
                else Children.Insert(i, next[i]);
            }
            while (Children.Count > next.Count) Children.RemoveAt(Children.Count - 1);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            LoadError = ex.Message;
            if (!_loaded) Children.Clear();
        }
        _loaded = true;
        OnPropertyChanged(nameof(LoadError));
    }

    /// <summary>Recharge sans relire les sous-arbres lors d'un signal disque local.</summary>
    public void Refresh(bool recursive = true)
    {
        if (!IsDirectory || (!_loaded && _loadTask is null)) return;
        if (_loadTask is not null) _refreshPending = true;
        else _ = LoadAsync();
        if (recursive)
            foreach (var child in Children.Where(c => c.IsDirectory && c.IsExpanded).ToList())
                child.Refresh();
    }

    /// <summary>Recherche un nœud déjà chargé correspondant à <paramref name="path"/>.</summary>
    public FileNodeViewModel? FindLoaded(string path)
    {
        if (string.Equals(Path, path, StringComparison.Ordinal))
            return this;
        if (!_loaded)
            return null;
        foreach (var child in Children)
        {
            if (child.IsPlaceholder)
                continue;
            if (path.StartsWith(child.Path, StringComparison.Ordinal))
            {
                var found = child.FindLoaded(path);
                if (found is not null)
                    return found;
            }
        }
        return null;
    }
}
