using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Cubane.App.ViewModels;
using Cubane.Core.Files;
using Cubane.Core.Lsp;
using Cubane.Core.Workspace;

namespace Cubane.App.Views;

public sealed record PreparedBufferEdit(string Path, string Before, string After, DocumentViewModel? Document);
public sealed class WorkspaceEditPreviewWindow : Window
{
    public WorkspaceEditPreviewWindow(IReadOnlyList<PreparedBufferEdit> edits)
    {
        Title = "Prévisualiser la modification — Cubane"; Width = 1000; Height = 720; MinWidth = 620; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));
        var files = new ListBox { ItemsSource = edits.Select(e => e.Path).ToList(), Height = 100 };
        var before = new AvaloniaEdit.TextEditor { IsReadOnly = true, ShowLineNumbers = true };
        var after = new AvaloniaEdit.TextEditor { IsReadOnly = true, ShowLineNumbers = true };
        var diff = new CodeDiffView();
        foreach (var editor in new[] { before, after })
        {
            editor.Bind(BackgroundProperty, editor.GetResourceObservable("CubaneEditorBrush")); editor.Bind(ForegroundProperty, editor.GetResourceObservable("CubaneTextBrush"));
        }
        files.SelectionChanged += (_, _) => { if (files.SelectedIndex is var i && i >= 0) { before.Text = edits[i].Before; after.Text = edits[i].After; diff.SetComparison(LineComparison.Compare(edits[i].Before, edits[i].After)); } };
        var confirm = new Button { Content = "Appliquer aux tampons", Name = "ApplyWorkspaceEdit" };
        var cancel = new Button { Content = "Annuler" }; confirm.Click += (_, _) => Close(true); cancel.Click += (_, _) => Close(false);
        var root = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        root.Children.Add(new TextBlock { Text = $"{edits.Count} fichier(s). Vérifiez les états avant/après. Les modifications resteront non enregistrées et annulables dans l’éditeur.", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        Grid.SetRow(files, 1); root.Children.Add(files);
        var tabs = new TabControl { Items = { new TabItem { Header = "Différences", Content = diff }, new TabItem { Header = "Avant", Content = before }, new TabItem { Header = "Après", Content = after } }, SelectedIndex = 0 };
        Grid.SetRow(tabs, 2); root.Children.Add(tabs);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, confirm } };
        Grid.SetRow(buttons, 3); root.Children.Add(buttons);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { new CubaneTitleBar() } }; Grid.SetRow(root, 1); layout.Children.Add(root); Content = layout;
        files.SelectedIndex = 0;
    }

    public static async Task ApplyAsync(Window owner, MainWindowViewModel vm, LanguageClient client, IReadOnlyList<LspFileEdits> files)
    {
        if (vm.RootFolder is not { } root) throw new IOException("Ouvrez un dossier de projet.");
        var prepared = new List<PreparedBufferEdit>();
        long previewCharacters = 0;
        foreach (var file in files)
        {
            if (!FileSystemOperations.IsSameOrChild(file.Path, root)) throw new IOException("La modification vise un fichier hors du projet ouvert.");
            if (prepared.Any(p => string.Equals(p.Path, file.Path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
                throw new IOException("Le serveur propose plusieurs ensembles pour le même fichier ; relancez l’action.");
            if (file.Version is { } version && client.VersionOf(file.Path) != version) throw new IOException("La version du fichier a changé côté serveur.");
            var doc = vm.Documents.FirstOrDefault(d => string.Equals(d.FilePath, file.Path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
            var text = doc?.Document.Text;
            if (text is null)
            {
                if (await TextFileService.LoadAsync(file.Path, 512 * 1024) is not FileLoadResult.Text loaded) throw new IOException("Fichier non textuel ou supérieur à 512 Kio.");
                text = loaded.Content;
            }
            if (text.Length > 512 * 1024 || text.Length + file.Edits.Sum(e => (long)e.NewText.Length) > 2_000_000)
                throw new IOException("Prévisualisation limitée : document ou modification trop volumineux.");
            var updated = LspEditing.ApplyChecked(text, file.Edits);
            previewCharacters += text.Length + updated.Length;
            if (previewCharacters > 2_000_000) throw new IOException("Prévisualisation limitée à deux millions de caractères avant/après au total.");
            if (text != updated) prepared.Add(new(file.Path, text, updated, doc));
        }
        if (prepared.Count == 0) { vm.StatusMessage = "Aucune modification textuelle proposée."; return; }
        if (!await new WorkspaceEditPreviewWindow(prepared).ShowDialog<bool>(owner)) return;
        // Tout vérifier avant de toucher un tampon. L'ouverture de nouveaux fichiers n'écrit rien sur disque.
        foreach (var edit in prepared)
        {
            if (edit.Document is not null)
            { if (!vm.Documents.Contains(edit.Document) || edit.Document.Document.Text != edit.Before) throw new IOException("Un tampon a changé pendant la prévisualisation."); }
            else if (await TextFileService.LoadAsync(edit.Path, 512 * 1024) is not FileLoadResult.Text loaded || loaded.Content != edit.Before)
                throw new IOException("Un fichier a changé pendant la prévisualisation.");
        }
        foreach (var edit in prepared.Where(e => e.Document is null)) await vm.OpenFileAsync(edit.Path, activate: false);
        var documents = prepared.Select(e => (Edit: e, Doc: vm.Documents.FirstOrDefault(d => string.Equals(d.FilePath, e.Path, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))).ToList();
        if (documents.Any(p => p.Doc is not { IsEditable: true } || p.Doc.Document.Text != p.Edit.Before)) throw new IOException("Un fichier n’est plus disponible dans l’état prévisualisé.");
        foreach (var (edit, document) in documents)
        {
            document!.Document.UndoStack.StartUndoGroup();
            try { document.Document.Text = edit.After; } finally { document.Document.UndoStack.EndUndoGroup(); }
        }
        vm.StatusMessage = $"{prepared.Count} fichier(s) modifié(s) dans les tampons. Enregistrez pour appliquer au disque.";
    }
}
