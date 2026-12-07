using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using Cubane.Core.Files;

namespace Cubane.App.ViewModels;

public enum DiskState
{
    InSync,
    ChangedOnDisk,
    DeletedOnDisk,
}

/// <summary>Onglet ouvert : un fichier texte éditable, ou un fichier non pris en charge (binaire, trop volumineux).</summary>
public partial class DocumentViewModel : ObservableObject
{
    private static int _untitledCounter;
    private bool _formatDirty;

    [ObservableProperty] private string? _filePath;
    [ObservableProperty] private TextFileFormat _format = TextFileFormat.Default;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private DiskState _diskState;
    [ObservableProperty] private int _caretLine = 1;
    [ObservableProperty] private int _caretColumn = 1;
    [ObservableProperty] private string _languageName = "Texte brut";
    [ObservableProperty] private int? _debugLine;
    [ObservableProperty] private IReadOnlyList<int> _breakpointLines = [];

    private DocumentViewModel(EditorOptions options, string? path, string? unsupportedMessage)
    {
        Options = options;
        _filePath = path;
        UnsupportedMessage = unsupportedMessage;
        UntitledName = path is null ? $"Sans titre-{Interlocked.Increment(ref _untitledCounter)}" : string.Empty;
        Document.UndoStack.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UndoStack.IsOriginalFile))
                UpdateDirty();
        };
    }

    public EditorOptions Options { get; }
    public TextDocument Document { get; } = new();

    /// <summary>Services de langage (LSP) rattachés à ce document, ou null.</summary>
    public Services.LanguageService? Language { get; set; }

    /// <summary>Le document vient d'être enregistré sur le disque.</summary>
    public event Action? Saved;

    /// <summary>Demande à l'éditeur affichant ce document de placer le curseur à cette position et de la rendre visible.</summary>
    public event Action<int>? RevealRequested;

    public void Reveal(int line, int column)
    {
        if (!IsEditable)
            return;
        line = Math.Clamp(line, 1, Document.LineCount);
        var docLine = Document.GetLineByNumber(line);
        CaretOffset = docLine.Offset + Math.Clamp(column - 1, 0, docLine.Length);
        RevealRequested?.Invoke(CaretOffset);
    }
    public FileStamp Stamp { get; private set; }
    public string UntitledName { get; }
    /// <summary>Nom suggéré à l'enregistrement d'un composant créé visuellement.</summary>
    public string? SuggestedFileName { get; set; }

    /// <summary>Position du curseur conservée entre deux changements d'onglet.</summary>
    public int CaretOffset { get; set; }

    /// <summary>Non null si le fichier n'est pas éditable comme texte.</summary>
    public string? UnsupportedMessage { get; }
    public bool IsEditable => UnsupportedMessage is null;

    public string Name => FilePath is null ? UntitledName : Path.GetFileName(FilePath);
    public string Title => IsDirty ? $"● {Name}" : Name;
    public string ToolTip => FilePath ?? "Fichier non enregistré";
    /// <summary>Icône de l'onglet selon le langage ou le type du fichier (thème Material Icon Theme).</summary>
    public Avalonia.Media.IImage? FileIcon => Services.FileIconImages.ForFile(FilePath);

    /// <summary>Le thème a changé : certaines icônes ont une variante pour les thèmes clairs.</summary>
    public void NotifyIconThemeChanged() => OnPropertyChanged(nameof(FileIcon));

    /// <summary>Nom lu par les lecteurs d'écran pour l'onglet (sinon le nom du type).</summary>
    public override string ToString() => Name;

    public bool HasDiskWarning => DiskState != DiskState.InSync;
    public string DiskWarning => DiskState switch
    {
        DiskState.ChangedOnDisk => "Ce fichier a été modifié en dehors de Cubane alors que vous aviez des modifications non enregistrées.",
        DiskState.DeletedOnDisk => "Ce fichier a été supprimé ou déplacé sur le disque. Enregistrez pour le recréer.",
        _ => string.Empty,
    };

    public static DocumentViewModel CreateUntitled(EditorOptions options)
    {
        var doc = new DocumentViewModel(options, null, null);
        doc.Document.UndoStack.MarkAsOriginalFile();
        return doc;
    }

    public static async Task<DocumentViewModel> OpenAsync(string path, EditorOptions options)
    {
        var result = await TextFileService.LoadAsync(path);
        switch (result)
        {
            case FileLoadResult.Text text:
                var doc = new DocumentViewModel(options, path, null);
                doc.ApplyLoaded(text);
                return doc;
            case FileLoadResult.Binary binary:
                return new DocumentViewModel(options, path,
                    $"Ce fichier semble binaire ({FormatSize(binary.Length)}). Il n'est pas ouvert en édition texte afin de ne pas l'altérer. " +
                    "Les aperçus et éditeurs spécialisés seront fournis par des extensions.");
            case FileLoadResult.TooLarge large:
                return new DocumentViewModel(options, path,
                    $"Ce fichier ({FormatSize(large.Length)}) dépasse la limite actuelle de l'éditeur texte ({FormatSize(large.Limit)}).");
            default:
                throw new InvalidOperationException();
        }
    }

    private void ApplyLoaded(FileLoadResult.Text text)
    {
        Document.Text = text.Content;
        Document.UndoStack.ClearAll();
        Document.UndoStack.MarkAsOriginalFile();
        Format = text.Format;
        Stamp = text.Stamp;
        _formatDirty = false;
        DiskState = DiskState.InSync;
        UpdateDirty();
    }

    /// <summary>Enregistre à l'emplacement courant ou à <paramref name="path"/> (« Enregistrer sous »).</summary>
    public async Task SaveAsync(string? path = null)
    {
        if (!IsEditable)
            return;
        var target = path ?? FilePath ?? throw new InvalidOperationException("Aucun chemin d'enregistrement.");
        Stamp = await TextFileService.SaveAsync(target, Document.Text, Format);
        FilePath = target;
        Document.UndoStack.MarkAsOriginalFile();
        _formatDirty = false;
        DiskState = DiskState.InSync;
        UpdateDirty();
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(ToolTip));
        Saved?.Invoke();
    }

    /// <summary>Vrai si le fichier a changé sur le disque depuis le dernier chargement ou enregistrement.</summary>
    public bool HasChangedOnDisk() =>
        FilePath is not null && File.Exists(FilePath) && FileStamp.Of(FilePath) != Stamp;

    /// <summary>
    /// Compare le fichier disque à la version connue. Sans modification locale, le document est rechargé
    /// automatiquement ; sinon un avertissement laisse le choix à l'utilisateur.
    /// </summary>
    public async Task CheckDiskAsync()
    {
        if (FilePath is null || !IsEditable)
            return;

        if (!File.Exists(FilePath))
        {
            DiskState = DiskState.DeletedOnDisk;
            UpdateDirty();
            return;
        }

        if (FileStamp.Of(FilePath) == Stamp)
        {
            if (DiskState == DiskState.DeletedOnDisk)
            {
                DiskState = DiskState.InSync;
                UpdateDirty();
            }
            return;
        }

        if (IsDirty)
            DiskState = DiskState.ChangedOnDisk;
        else
            await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        if (FilePath is null || !File.Exists(FilePath))
            return;
        if (await TextFileService.LoadAsync(FilePath) is FileLoadResult.Text text)
        {
            var caret = CaretOffset;
            ApplyLoaded(text);
            CaretOffset = Math.Min(caret, Document.TextLength);
        }
    }

    /// <summary>L'utilisateur garde sa version : le prochain enregistrement écrasera la version disque.</summary>
    public void KeepLocalVersion()
    {
        if (FilePath is not null && File.Exists(FilePath))
            Stamp = FileStamp.Of(FilePath);
        DiskState = DiskState.InSync;
        UpdateDirty();
    }

    public void SetLineEnding(LineEnding lineEnding)
    {
        if (Format.LineEnding == lineEnding && !Format.HasMixedLineEndings)
            return;
        Format = Format with { LineEnding = lineEnding, HasMixedLineEndings = false };
        _formatDirty = true;
        UpdateDirty();
    }

    public void SetEncoding(TextEncodingKind encoding)
    {
        if (Format.Encoding == encoding)
            return;
        Format = Format with { Encoding = encoding };
        _formatDirty = true;
        UpdateDirty();
    }

    private void UpdateDirty() =>
        IsDirty = IsEditable && (!Document.UndoStack.IsOriginalFile || _formatDirty || DiskState == DiskState.DeletedOnDisk
                                 || (FilePath is null && Document.TextLength > 0));

    partial void OnIsDirtyChanged(bool value) => OnPropertyChanged(nameof(Title));

    partial void OnFilePathChanged(string? value)
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(FileIcon));
    }

    partial void OnDiskStateChanged(DiskState value)
    {
        OnPropertyChanged(nameof(HasDiskWarning));
        OnPropertyChanged(nameof(DiskWarning));
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} o",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} Ko",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} Mo",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.#} Go",
    };
}
