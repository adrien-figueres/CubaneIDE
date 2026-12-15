using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using AvaloniaEdit.TextMate;
using Cubane.App.ViewModels;
using Cubane.Core.Text.Syntax;
using TextMateSharp.Grammars;

namespace Cubane.App.Views;

/// <summary>Éditeur d'un document. Le contrôle peut être réutilisé d'un onglet à l'autre : son DataContext change alors.</summary>
public partial class EditorView : UserControl
{
    // Le chargement des grammaires est coûteux : une seule instance pour toute l'application.
    private static readonly Lazy<SyntaxRegistry> Registry = new(() => new SyntaxRegistry(ThemeName.DarkPlus));

    private TextMate.Installation? _textMate;
    private DocumentViewModel? _current;
    private bool _isDarkTheme = true;

    public EditorView()
    {
        InitializeComponent();
        Editor.TextArea.Caret.PositionChanged += (_, _) => UpdateCaret();
        Editor.TextChanged += (_, _) =>
        {
            if (MarkdownPreview.IsVisible) MarkdownContent.Markdown = Editor.Document?.Text ?? "";
        };
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        InitializeLanguageFeatures();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Application.Current is { } app)
            app.ActualThemeVariantChanged += OnThemeChanged;
        ApplyDocument();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Application.Current is { } app)
            app.ActualThemeVariantChanged -= OnThemeChanged;
        SaveCaret();
        DisposeTextMate();
        if (_current is not null)
            _current.RevealRequested -= OnRevealRequested;
        DetachLanguage();
        _current = null;
    }

    /// <summary>
    /// TextMate s'attache au document présent lors de l'installation : on le réinstalle quand le document change,
    /// sinon seules les premières lignes seraient colorées.
    /// </summary>
    private void EnsureTextMate()
    {
        if (_textMate is not null && ReferenceEquals(_textMateDocument, Editor.Document))
            return;
        DisposeTextMate();
        try
        {
            _textMate = Editor.InstallTextMate(Registry.Value);
            _textMateDocument = Editor.Document;
            _themeApplied = false;
            ApplyTheme();
        }
        catch (Exception ex)
        {
            // La coloration est un confort : l'éditeur reste utilisable sans elle.
            System.Diagnostics.Trace.WriteLine($"TextMate indisponible : {ex}");
        }
    }

    private void DisposeTextMate()
    {
        _textMate?.Dispose();
        _textMate = null;
        _textMateDocument = null;
    }

    private AvaloniaEdit.Document.TextDocument? _textMateDocument;

    protected override void OnDataContextChanged(EventArgs e)
    {
        SaveCaret();
        base.OnDataContextChanged(e);
        if (MarkdownMode is not null)
        {
            var extension = System.IO.Path.GetExtension((DataContext as DocumentViewModel)?.FilePath);
            MarkdownMode.IsVisible = extension?.Equals(".md", StringComparison.OrdinalIgnoreCase) == true || extension?.Equals(".markdown", StringComparison.OrdinalIgnoreCase) == true;
            MarkdownPreview.IsVisible = false;
            Editor.IsEnabled = true;
            MarkdownMode.Content = "Lire le Markdown";
        }
        // Le document est lié par binding : on attend qu'il soit appliqué avant de restaurer le curseur.
        Dispatcher.UIThread.Post(ApplyDocument, DispatcherPriority.Loaded);
    }

    private void OnMarkdownModeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DocumentViewModel document) return;
        MarkdownPreview.IsVisible = !MarkdownPreview.IsVisible;
        MarkdownContent.Markdown = document.Document.Text;
        MarkdownPreview.ZIndex = 10;
        Editor.IsEnabled = !MarkdownPreview.IsVisible;
        MarkdownMode.Content = MarkdownPreview.IsVisible ? "Modifier le Markdown" : "Lire le Markdown";
    }

    public void FocusEditor()
    {
        if (_current?.IsEditable == true)
            Editor.TextArea.Focus();
    }

    public void OpenSearch(bool replace)
    {
        if (_current?.IsEditable != true)
            return;
        Editor.TextArea.Focus();
        var panel = Editor.SearchPanel;
        if (panel is null)
            return;
        panel.IsReplaceMode = replace;
        panel.Open();
        if (!Editor.TextArea.Selection.IsEmpty && !Editor.TextArea.Selection.IsMultiline)
            panel.SearchPattern = Editor.TextArea.Selection.GetText();
        panel.Reactivate();
    }

    private void ApplyDocument()
    {
        if (DataContext is not DocumentViewModel doc || !ReferenceEquals(Editor.Document, doc.Document))
            return;
        if (_current is not null && _current != doc)
        {
            _current.RevealRequested -= OnRevealRequested;
        }
        if (_current != doc)
        {
            doc.RevealRequested += OnRevealRequested;
        }
        _current = doc;
        AttachLanguage(doc);
        if (!doc.IsEditable)
            return;

        EnsureTextMate();
        UpdateGrammar(doc);
        var offset = Math.Clamp(doc.CaretOffset, 0, doc.Document.TextLength);
        Editor.TextArea.Caret.Offset = offset;
        Editor.TextArea.Caret.BringCaretToView();
        UpdateCaret();
        Editor.TextArea.Focus();
    }

    /// <summary>Place le curseur demandé (problème, définition) et le rend visible.</summary>
    private void OnRevealRequested(int offset)
    {
        if (_current is null || !ReferenceEquals(Editor.Document, _current.Document))
            return;
        Editor.TextArea.Caret.Offset = Math.Clamp(offset, 0, Editor.Document.TextLength);
        Editor.TextArea.Caret.BringCaretToView();
        Editor.TextArea.Focus();
    }

    private void SaveCaret()
    {
        if (_current is not null && ReferenceEquals(Editor.Document, _current.Document))
            _current.CaretOffset = Editor.TextArea.Caret.Offset;
    }

    private void UpdateCaret()
    {
        if (_current is null || !ReferenceEquals(Editor.Document, _current.Document))
            return;
        var position = Editor.TextArea.Caret.Position;
        _current.CaretLine = position.Line;
        _current.CaretColumn = position.Column;
        _current.CaretOffset = Editor.TextArea.Caret.Offset;
    }

    private void UpdateGrammar(DocumentViewModel doc)
    {
        if (_textMate is null)
            return;
        SyntaxLanguage? language = null;
        try
        {
            language = Registry.Value.ForFile(doc.FilePath);
            _textMate.SetGrammar(language?.ScopeName);
        }
        catch (Exception ex)
        {
            // Grammaire illisible : le document reste affiché en texte brut.
            System.Diagnostics.Trace.WriteLine($"Coloration indisponible pour {doc.FilePath} : {ex.Message}");
            language = null;
            _textMate.SetGrammar(null);
        }
        doc.LanguageName = language?.DisplayName ?? "Texte brut";
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyTheme();

    private void ApplyTheme()
    {
        var dark = Application.Current?.ActualThemeVariant != ThemeVariant.Light;
        if (_textMate is null || dark == _isDarkTheme && _themeApplied)
            return;
        _isDarkTheme = dark;
        _themeApplied = true;
        _textMate.SetTheme(Registry.Value.LoadTheme(dark ? ThemeName.DarkPlus : ThemeName.LightPlus));
        // TextMate impose le fond de son thème (Dark+ / Light+) : on rétablit celui du thème Cubane, qui suit les changements à chaud.
        Editor.Bind(AvaloniaEdit.TextEditor.BackgroundProperty, Editor.GetResourceObservable("CubaneEditorBrush"));
    }

    private bool _themeApplied;

    private async void OnReloadClick(object? sender, RoutedEventArgs e)
    {
        if (_current is not null)
            await _current.ReloadAsync();
    }

    private void OnKeepClick(object? sender, RoutedEventArgs e) => _current?.KeepLocalVersion();
}
