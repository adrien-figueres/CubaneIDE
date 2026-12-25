using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Cubane.App.ViewModels;

namespace Cubane.App.Views;

public partial class AgentPanelView : UserControl
{
    private AgentPanelViewModel? _vm;
    public void SetAmbientVisible(bool visible) => AmbientBackdrop.IsVisible = visible;

    public AgentPanelView()
    {
        InitializeComponent();
        SuggestionsGrid.SizeChanged += (_, e) => SuggestionsGrid.Columns = e.NewSize.Width switch
        {
            >= 680 => 4,
            >= 340 => 2,
            _ => 1,
        };
        SizeChanged += (_, e) => WelcomeTitle.FontSize = e.NewSize.Width < 460 ? 23 : 29;
        // Garder le titre et la commande d’envoi accessibles dans les fenêtres basses.
        WelcomeScroll.SizeChanged += (_, e) =>
        {
            WelcomeCube.IsVisible = e.NewSize.Height >= 120;
            WelcomeCube.Height = Math.Clamp(e.NewSize.Height - 84, 36, 84);
        };
        ConversationGrid.SizeChanged += (_, e) => PromptBox.MaxHeight = Math.Clamp(e.NewSize.Height / 3, 64, 260);
        AddHandler(PointerMovedEvent, (_, e) => AmbientBackdrop.FollowPointer(e.GetPosition(AmbientBackdrop)),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        PointerExited += (_, _) => AmbientBackdrop.FollowPointer(null);
        // Phase « tunnel » : la zone de saisie multiligne traiterait sinon Ctrl+Entrée comme un retour à la ligne.
        PromptBox.AddHandler(KeyDownEvent, OnPromptKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        SubAgentPromptBox.AddHandler(KeyDownEvent, OnPromptKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // Images jointes (ADR 0017) : collage d'une capture ou de fichiers, glisser-déposer sur la saisie.
        PromptBox.PastingFromClipboard += OnPromptPasting;
        // Aussi quand la zone de texte a déjà traité l'événement (elle accepte le texte glissé, pas les fichiers).
        ComposerBorder.AddHandler(DragDrop.DragOverEvent, OnComposerDragOver, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        ComposerBorder.AddHandler(DragDrop.DropEvent, OnComposerDrop, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);

        // Suit le bas du fil tant que l'utilisateur n'est pas remonté lire un message plus ancien.
        MessagesScroll.ScrollChanged += (_, e) =>
        {
            // Ajustement de mise en page : on reste en bas si on y était ; déplacement de l'utilisateur : on le respecte.
            if (_follow.OnScrollChanged(MessagesScroll.Offset.Y, MessagesScroll.Viewport.Height, MessagesScroll.Extent.Height,
                    e.OffsetDelta.Y, e.ViewportDelta.Y, e.ExtentDelta.Y))
                MessagesScroll.ScrollToEnd();
            UpdateJumpButton();        };
    }

    private readonly Cubane.Core.Agents.ThreadFollow _follow = new();
    private void OnVerifyTurnClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AgentMessageViewModel { TurnId: { } turnId } } && _vm?.CurrentSession is { } session &&
            TopLevel.GetTopLevel(this) is Window owner) OpenVerification(owner, session, turnId);
    }

    private void OpenVerification(Window owner, Cubane.Core.Agents.AgentSession session, string turnId)
    {
        if (owner.DataContext is not MainWindowViewModel vm) return;
        var panel = _vm;
        string? Guard(string root)
        {
            if (panel?.Activity.Overlapping(root).Count > 0) return "Un agent travaille dans ce dossier. Attendez la fin de son tour.";
            if (vm.Documents.Any(d => d.IsDirty && d.FilePath is { } path && Cubane.Core.Files.FileSystemOperations.IsSameOrChild(path, root)))
                return "Des fichiers ont des modifications non enregistrées. Enregistrez-les avant de vérifier le disque.";
            return null;
        }
        IReadOnlyList<Cubane.Core.Projects.VerificationDiagnostic> Diagnostics(string root) => vm.Languages.Problems
            .Where(p => Cubane.Core.Files.FileSystemOperations.IsSameOrChild(p.Path, root))
            .Select(p => new Cubane.Core.Projects.VerificationDiagnostic(p.Path, p.Line, p.Column, p.IsError ? "error" : p.IsWarning ? "warning" : "information", p.Message)).ToList();
        new VerificationWindow(session, turnId, Guard, Diagnostics, vm.GoToAsync).Show(owner);
    }
    private async void OnOpenCodeActionClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: CodeActivityRowViewModel { FullPath: { } path } row } &&
            TopLevel.GetTopLevel(this)?.DataContext is MainWindowViewModel vm)
            await vm.GoToAsync(path, row.Line, 1);
    }
    private void OnShowChangesClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AgentMessageViewModel { FileChanges: { } changes } message } &&
            TopLevel.GetTopLevel(this) is Window owner)
        {
            var root = _vm?.WorkingDirectory;
            Func<string, int, Task>? navigate = owner.DataContext is MainWindowViewModel main
                ? (path, line) =>
                {
                    if (main.Documents.Any(d => d.IsDirty && string.Equals(d.FilePath, path,
                            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
                        throw new IOException("Un tampon non enregistré est ouvert pour ce fichier. Enregistrez-le ou examinez-le avant de naviguer vers les lignes du relevé.");
                    return main.GoToAsync(path, line, 1);
                } : null;
            var panel = _vm;
            string? RestoreGuard(string path)
            {
                if (owner.DataContext is MainWindowViewModel vm && vm.Documents.Any(d => d.IsDirty && string.Equals(d.FilePath, path,
                        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
                    return "Un tampon non enregistré est ouvert pour ce fichier. Enregistrez-le ou examinez-le avant le retour arrière.";
                if (panel?.Activity.Overlapping(path).Count > 0)
                    return "Un agent travaille encore dans ce dossier. Attendez la fin de son tour avant de restaurer un fichier.";
                return null;
            }
            Func<Task>? restored = owner.DataContext is MainWindowViewModel mainVm ? mainVm.CheckDocumentsOnDiskAsync : null;
            var sourceSession = panel?.CurrentSession;
            Action? verify = sourceSession is not null && message.TurnId is { } turnId ? () => OpenVerification(owner, sourceSession, turnId) : null;
            var window = new ChangesWindow(changes, root, navigate, sourceSession?.RestorePoints, RestoreGuard, restored, verify);
            var lease = sourceSession?.Retain();
            window.Closed += (_, _) => lease?.Dispose();
            window.Show(owner);
        }
    }
    private int _knownMessages;

    private void OnAgentSettingsClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is MainWindow window)
            _ = window.OpenAgentSettingsAsync();
    }

    /// <summary>Clic sur « Documents » : la fenêtre affiche les documents à la place de la conversation.</summary>
    public event Action? DocumentsRequested;

    private void OnDocumentsClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => DocumentsRequested?.Invoke();

    /// <summary>Le bouton « Documents » n'apparaît que lorsqu'il y a quelque chose à consulter.</summary>
    public void SetDocumentCount(int count)
    {
        DocumentsButton.IsVisible = count > 0;
        DocumentsLabel.Text = count > 1 ? $"Documents ({count})" : "Document";
    }

    public void FocusPrompt() => Dispatcher.UIThread.Post(() => PromptBox.Focus(), DispatcherPriority.Input);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.MessagesAppended -= OnMessagesAppended;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }
        _vm = DataContext as AgentPanelViewModel;
        if (_vm is not null)
        {
            _vm.MessagesAppended += OnMessagesAppended;
            _vm.PropertyChanged += OnVmPropertyChanged;
        }
        _knownMessages = _vm?.DisplayedMessages.Count ?? 0;
        _follow.JumpToLatest();
        UpdateLayoutForMessages();
        UpdateJumpButton();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AgentPanelViewModel.HasNoMessages))
            UpdateLayoutForMessages();
        else if (e.PropertyName == nameof(AgentPanelViewModel.Prompt) && _vm?.PromptFocusRequested == true)
        {
            _vm.PromptFocusRequested = false;
            Dispatcher.UIThread.Post(() =>
            {
                if (_vm != sender || !_vm.HasNoMessages) return;
                PromptBox.Focus();
                PromptBox.CaretIndex = PromptBox.Text?.Length ?? 0;
            }, DispatcherPriority.Input);
        }
    }

    /// <summary>
    /// Session vide : titre au-dessus de la saisie centrée, raccourcis en dessous.
    /// Dès le premier message, le fil occupe l'espace et la saisie descend en bas.
    /// </summary>
    private void UpdateLayoutForMessages()
    {
        var empty = _vm?.HasNoMessages ?? true;
        ConversationGrid.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
        ConversationGrid.RowDefinitions[2].Height = empty ? new Avalonia.Controls.GridLength(1, Avalonia.Controls.GridUnitType.Star) : new Avalonia.Controls.GridLength(0);
    }

    private void OnMessagesAppended(bool force)
    {
        var count = _vm?.DisplayedMessages.Count ?? 0;
        var added = Math.Max(0, count - _knownMessages);
        _knownMessages = count;
        if (_follow.OnAppended(added, force))
            Dispatcher.UIThread.Post(() => MessagesScroll.ScrollToEnd(), DispatcherPriority.Background);
        UpdateJumpButton();
    }

    /// <summary>Retour aux messages récents : bas du fil, puis suivi automatique à nouveau.</summary>
    private void OnJumpToLatestClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        _follow.JumpToLatest();
        MessagesScroll.ScrollToEnd();
        UpdateJumpButton();
    }

    private void UpdateJumpButton()
    {
        var show = _follow.ShowJump && _vm is { HasNoMessages: false };
        JumpButton.IsVisible = show;
        JumpText.Text = _follow.JumpText;
        Avalonia.Automation.AutomationProperties.SetName(JumpButton, "Revenir aux messages récents" + (_follow.NewMessages > 0 ? " — " + _follow.JumpText : string.Empty));
    }

    private async void OnCopyMessageClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AgentMessageViewModel message } button && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, message.Body);
            button.Content = VectorIcon.Label("✓", "Copié");
            await Task.Delay(1500);
            button.Content = "Copier";
        }
    }

    /// <summary>
    /// Collage dans la saisie : le texte est collé normalement par la zone de texte. Si le presse-papiers ne contient pas
    /// de texte mais une image (capture d'écran) ou des fichiers, ils sont joints au message.
    /// </summary>
    private async void OnPromptPasting(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_vm is null || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            return;
        try
        {
            if (!string.IsNullOrEmpty(await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(clipboard)))
                return;
            var files = await Avalonia.Input.Platform.ClipboardExtensions.TryGetFilesAsync(clipboard);
            var paths = LocalFilePaths(files);
            if (paths.Count > 0)
            {
                await _vm.AddFilesAsync(paths);
                return;
            }
            if (await Avalonia.Input.Platform.ClipboardExtensions.TryGetBitmapAsync(clipboard) is { } bitmap)
            {
                using (bitmap)
                    await _vm.AddImageAsync(bitmap);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Presse-papiers occupé ou format illisible : rien n'est joint, le collage de texte n'est pas gêné.
            System.Diagnostics.Debug.WriteLine($"Collage d'image impossible : {ex.Message}");
        }
    }

    private static List<string> LocalFilePaths(IEnumerable<Avalonia.Platform.Storage.IStorageItem>? items) =>
        (items ?? [])
            .Select(Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath)
            .OfType<string>()
            .Where(System.IO.File.Exists)
            .ToList();

    private void OnComposerDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = LocalFilePaths(e.DataTransfer.TryGetFiles()).Count > 0 && _vm?.CurrentSession is not null
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnComposerDrop(object? sender, DragEventArgs e)
    {
        var paths = LocalFilePaths(e.DataTransfer.TryGetFiles());
        e.Handled = true;
        if (_vm is not null && paths.Count > 0)
            await _vm.AddFilesAsync(paths);
    }

    private void OnPromptKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (sender == SubAgentPromptBox) _vm?.SendSubAgentCommand.Execute(null);
            else _vm?.SendCommand.Execute(null);
            e.Handled = true;
        }
    }
}
