using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit.CodeCompletion;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views.Editor;
using Cubane.Core.Lsp;

namespace Cubane.App.Views;

/// <summary>Services de langage dans l'éditeur (ADR 0004) : diagnostics, complétion, définition, formatage et survol.</summary>
public partial class EditorView
{
    private DiagnosticRenderer? _diagnosticRenderer;
    private LanguageService? _language;
    private CompletionWindow? _completionWindow;
    private CancellationTokenSource? _requestCts;
    private DispatcherTimer? _hoverTimer;
    private Point _hoverPoint;
    private int _hoverOffset = -1;

    private void InitializeLanguageFeatures()
    {
        _diagnosticRenderer = new DiagnosticRenderer(BrushFor);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_diagnosticRenderer);
        Editor.TextArea.TextView.BackgroundRenderers.Add(new DebugLineRenderer(() => _current));
        Editor.TextArea.AddHandler(KeyDownEvent, OnEditorKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Editor.TextArea.TextEntered += OnTextEntered;

        var textView = Editor.TextArea.TextView;
        _hoverTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(550) };
        _hoverTimer.Tick += (_, _) => _ = ShowHoverAsync();
        // L'éditeur marque les mouvements du pointeur comme traités : on les reçoit quand même.
        textView.AddHandler(PointerMovedEvent, OnTextViewPointerMoved, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        textView.PointerExited += (_, _) => HideHover();
        textView.PointerPressed += (_, _) => HideHover();
        Editor.TextArea.KeyDown += (_, _) => HideHover();
    }

    /// <summary>Rattache les services de langage du document affiché.</summary>
    private void AttachLanguage(DocumentViewModel? doc)
    {
        if (_language is not null)
            _language.DiagnosticsChanged -= OnDiagnosticsChanged;
        _language = doc?.Language;
        if (_language is not null)
            _language.DiagnosticsChanged += OnDiagnosticsChanged;
        RefreshDiagnostics();
    }

    private void DetachLanguage()
    {
        if (_language is not null)
            _language.DiagnosticsChanged -= OnDiagnosticsChanged;
        _language = null;
        _requestCts?.Cancel();
        _completionWindow?.Close();
        HideHover();
    }

    private void OnDiagnosticsChanged(string path)
    {
        if (_current?.FilePath is { } current && string.Equals(Path.GetFullPath(current), path,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            RefreshDiagnostics();
    }

    private void RefreshDiagnostics()
    {
        if (_diagnosticRenderer is null)
            return;
        _diagnosticRenderer.SetDiagnostics(_language?.GetDiagnostics(_current?.FilePath) ?? []);
        Editor.TextArea.TextView.InvalidateLayer(_diagnosticRenderer.Layer);
    }

    private IBrush BrushFor(DiagnosticSeverity severity)
    {
        var key = severity switch
        {
            DiagnosticSeverity.Error => "CubaneErrorBrush",
            DiagnosticSeverity.Warning => "CubaneWarningTextBrush",
            _ => "CubaneAccentBrush",
        };
        if (this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush)
            return brush;
        return severity switch
        {
            DiagnosticSeverity.Error => Brushes.Red,
            DiagnosticSeverity.Warning => Brushes.Goldenrod,
            _ => Brushes.CornflowerBlue,
        };
    }

    // ───────────── Clavier ─────────────

    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (ctrl && e.Key == Key.Space)
        {
            TriggerCompletion();
            e.Handled = true;
        }
        else if (e.Key == Key.F12 && e.KeyModifiers == KeyModifiers.None)
        {
            GoToDefinition();
            e.Handled = true;
        }
        else if (e.Key == Key.F12 && e.KeyModifiers == KeyModifiers.Shift) { FindReferences(); e.Handled = true; }
        else if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None) { RenameSymbol(); e.Handled = true; }
        else if (e.Key == Key.O && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Alt)) { FindSymbols(); e.Handled = true; }
        else if (e.Key == Key.OemPeriod && e.KeyModifiers == KeyModifiers.Control) { CorrectCode(); e.Handled = true; }
        else if (e.Key == Key.F && e.KeyModifiers == (KeyModifiers.Shift | KeyModifiers.Alt))
        {
            FormatDocument();
            e.Handled = true;
        }
    }

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text) || _completionWindow is not null || _current is null || _language is null)
            return;
        _ = TriggerOnCharacterAsync(e.Text);
    }

    private async Task TriggerOnCharacterAsync(string typed)
    {
        if (_current is null || _language is null)
            return;
        var client = await _language.GetClientAsync(_current);
        if (client?.Capabilities is { Completion: true } capabilities && capabilities.CompletionTriggers.Contains(typed))
            await CompleteAsync(explicitRequest: false);
    }

    // ───────────── Commandes (aussi appelées par les menus) ─────────────

    public void TriggerCompletion()
    {
        // Depuis le menu Édition, le focus est encore sur le menu : la fenêtre de complétion se fermerait aussitôt.
        Editor.TextArea.Focus();
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = CompleteAsync(explicitRequest: true), Avalonia.Threading.DispatcherPriority.Input);
    }

    public void GoToDefinition() => _ = GoToDefinitionAsync();

    public void FormatDocument() => _ = FormatAsync();

    /// <summary>Client du document affiché, ou null avec un message dans la barre d'état.</summary>
    private async Task<(DocumentViewModel Doc, LanguageService Language, LanguageClient Client, string Path)?> ReadyAsync(bool report)
    {
        if (_current is not { IsEditable: true } doc || _language is not { } language)
            return null;
        var client = await language.GetClientAsync(doc);
        if (client is null || language.PathOf(doc) is not { } path || !ReferenceEquals(doc, _current))
        {
            if (report)
                language.ReportStatus(language.NoServerMessage(doc));
            return null;
        }
        return (doc, language, client, path);
    }

    private CancellationToken NewRequest()
    {
        _requestCts?.Cancel();
        _requestCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        return _requestCts.Token;
    }

    private async Task CompleteAsync(bool explicitRequest)
    {
        if (await ReadyAsync(explicitRequest) is not { } ready)
            return;
        if (!ready.Client.Capabilities.Completion)
        {
            if (explicitRequest)
                ready.Language.ReportStatus("Le serveur de langage ne propose pas de complétion");
            return;
        }
        var document = ready.Doc.Document;
        var caret = Editor.TextArea.Caret.Offset;
        var wordStart = Core.Lsp.LspEditing.WordStart(document.Text, caret);
        IReadOnlyList<LspCompletionItem> items;
        try
        {
            items = await ready.Client.CompletionAsync(ready.Path, LanguageService.ToLsp(document, caret), NewRequest());
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or JsonRpcException)
        {
            return;
        }
        // Le curseur ne doit pas avoir quitté le mot pendant la requête.
        var now = Editor.TextArea.Caret.Offset;
        if (!ReferenceEquals(ready.Doc, _current) || _completionWindow is not null || now < wordStart
            || Core.Lsp.LspEditing.WordStart(document.Text, now) != wordStart)
            return;
        if (items.Count == 0)
        {
            if (explicitRequest)
                ready.Language.ReportStatus("Aucune proposition de complétion");
            return;
        }

        var window = new CompletionWindow(Editor.TextArea) { StartOffset = wordStart, CloseWhenCaretAtBeginning = explicitRequest };
        foreach (var item in items.OrderBy(i => i.SortText ?? i.Label, StringComparer.Ordinal))
            window.CompletionList.CompletionData.Add(new LspCompletionData(item));
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_completionWindow, window))
                _completionWindow = null;
        };
        _completionWindow = window;
        window.Show();
        if (now > wordStart)
            window.CompletionList.SelectItem(document.GetText(wordStart, now - wordStart));
        else
            window.CompletionList.SelectedItem = window.CompletionList.CompletionData[0]; // Entrée insère la première proposition
    }

    private async Task GoToDefinitionAsync()
    {
        if (await ReadyAsync(report: true) is not { } ready)
            return;
        if (!ready.Client.Capabilities.Definition)
        {
            ready.Language.ReportStatus("Le serveur de langage ne gère pas « Aller à la définition »");
            return;
        }
        var position = LanguageService.ToLsp(ready.Doc.Document, Editor.TextArea.Caret.Offset);
        IReadOnlyList<LspLocation> locations;
        try
        {
            locations = await ready.Client.DefinitionAsync(ready.Path, position, NewRequest());
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or JsonRpcException)
        {
            ready.Language.ReportStatus($"Définition introuvable : {ex.Message}");
            return;
        }
        if (locations.Count == 0)
        {
            ready.Language.ReportStatus("Aucune définition trouvée");
            return;
        }
        var target = locations[0];
        ready.Language.RequestNavigate(target.Path, target.Range.Start.Line + 1, target.Range.Start.Character + 1);
        if (locations.Count > 1)
            ready.Language.ReportStatus($"{locations.Count} définitions trouvées ; la première est affichée");
    }

    private async Task FormatAsync()
    {
        if (await ReadyAsync(report: true) is not { } ready)
            return;
        if (!ready.Client.Capabilities.Formatting)
        {
            ready.Language.ReportStatus("Le serveur de langage ne gère pas le formatage");
            return;
        }
        var document = ready.Doc.Document;
        var version = document.Version;
        IReadOnlyList<LspTextEdit> edits;
        try
        {
            edits = await ready.Client.FormatAsync(ready.Path, Editor.Options.IndentationSize, Editor.Options.ConvertTabsToSpaces, NewRequest());
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or JsonRpcException)
        {
            ready.Language.ReportStatus($"Formatage impossible : {ex.Message}");
            return;
        }
        if (!ReferenceEquals(ready.Doc, _current) || !Equals(document.Version, version))
        {
            ready.Language.ReportStatus("Le document a changé pendant le formatage ; relancez Maj+Alt+F");
            return;
        }
        if (edits.Count == 0)
        {
            ready.Language.ReportStatus("Document déjà formaté");
            return;
        }
        // Une seule étape d'annulation ; de la fin vers le début pour garder les positions valides.
        document.BeginUpdate();
        try
        {
            foreach (var edit in Core.Lsp.LspEditing.SortForApplication(edits))
            {
                var start = LanguageService.ToOffset(document, edit.Range.Start);
                var end = Math.Max(start, LanguageService.ToOffset(document, edit.Range.End));
                document.Replace(start, end - start, edit.NewText);
            }
        }
        finally
        {
            document.EndUpdate();
        }
        ready.Language.ReportStatus($"Document formaté ({edits.Count} modification{(edits.Count > 1 ? "s" : "")})");
    }

    // ───────────── Survol ─────────────

    private void OnTextViewPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_language is null || _current is null)
            return;
        var point = e.GetPosition(Editor);
        var offset = OffsetAt(point);
        if (offset == _hoverOffset && ToolTip.GetIsOpen(Editor.TextArea.TextView))
            return;
        HideHover();
        _hoverPoint = point;
        _hoverOffset = offset;
        if (offset >= 0)
            _hoverTimer?.Start();
    }

    private int OffsetAt(Point pointInEditor)
    {
        if (Editor.GetPositionFromPoint(pointInEditor) is not { } position || Editor.Document is null)
            return -1;
        var line = Editor.Document.GetLineByNumber(Math.Clamp(position.Line, 1, Editor.Document.LineCount));
        // Au-delà de la fin de ligne, il n'y a rien à expliquer.
        if (position.Column - 1 > line.Length)
            return -1;
        return line.Offset + Math.Clamp(position.Column - 1, 0, line.Length);
    }

    private void HideHover()
    {
        _hoverTimer?.Stop();
        _hoverOffset = -1;
        var textView = Editor.TextArea.TextView;
        if (ToolTip.GetIsOpen(textView))
            ToolTip.SetIsOpen(textView, false);
    }

    private async Task ShowHoverAsync()
    {
        _hoverTimer?.Stop();
        var offset = _hoverOffset;
        if (offset < 0 || _current is not { } doc || _language is not { } language)
            return;

        var parts = new List<string>();
        foreach (var diagnostic in language.GetDiagnostics(doc.FilePath))
        {
            if (DiagnosticRenderer.SegmentOf(doc.Document, diagnostic) is { } segment && offset >= segment.StartOffset && offset <= segment.EndOffset)
            {
                var label = diagnostic.Severity switch
                {
                    DiagnosticSeverity.Error => "Erreur",
                    DiagnosticSeverity.Warning => "Avertissement",
                    DiagnosticSeverity.Information => "Information",
                    _ => "Suggestion",
                };
                var source = diagnostic.Source is { Length: > 0 } s ? $" ({s}{(diagnostic.Code is { Length: > 0 } c ? " " + c : "")})" : "";
                parts.Add($"{label}{source} : {diagnostic.Message}");
            }
        }

        if (await ReadyAsync(report: false) is { Client.Capabilities.Hover: true } ready)
        {
            try
            {
                var text = await ready.Client.HoverAsync(ready.Path, LanguageService.ToLsp(doc.Document, offset), NewRequest());
                if (!string.IsNullOrWhiteSpace(text))
                    parts.Add(text.Trim());
            }
            catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or JsonRpcException)
            {
            }
        }

        if (parts.Count == 0 || offset != _hoverOffset || !ReferenceEquals(doc, _current))
            return;
        var textView = Editor.TextArea.TextView;
        ToolTip.SetTip(textView, new TextBlock
        {
            Text = string.Join("\n\n", parts),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 560,
            FontFamily = Editor.FontFamily,
            FontSize = Math.Max(11, Editor.FontSize - 1),
        });
        ToolTip.SetPlacement(textView, PlacementMode.Pointer);
        ToolTip.SetIsOpen(textView, true);
    }
}
