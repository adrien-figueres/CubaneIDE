using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Cubane.Core.Agents;
using Cubane.Core.Files;
using Cubane.Core.Projects;

namespace Cubane.App.Views;

/// <summary>Vérifications datées, explicitement exécutées et attachées à un tour précis.</summary>
public sealed class VerificationWindow : Window
{
    private static readonly ConcurrentDictionary<string, byte> Active = new();
    private readonly AgentSession _session;
    private readonly string _turnId;
    private readonly Func<string, string?> _guard;
    private readonly Func<string, IReadOnlyList<VerificationDiagnostic>> _lsp;
    private readonly Func<string, int, int, Task> _navigate;
    private readonly ComboBox _roots = new() { MinWidth = 240, HorizontalAlignment = HorizontalAlignment.Stretch, Name = "VerificationRoot" };
    private readonly ListBox _commands = new() { Name = "VerificationCommands" };
    private readonly ListBox _results = new() { Name = "VerificationResults" };
    private readonly ListBox _diagnostics = new() { Name = "VerificationDiagnostics" };
    private readonly TextBlock _commandDetail = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock _detail = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Name = "VerificationStatus" };
    private readonly Button _run = new() { Content = "Exécuter la vérification", Name = "RunVerification" };
    private readonly Button _stop = new() { Content = "Arrêter", IsEnabled = false, Name = "StopVerification" };
    private readonly Button _capture = new() { Content = "Capturer les diagnostics LSP", Name = "CaptureVerificationDiagnostics" };
    private readonly Button _refresh = new() { Content = "Actualiser", Name = "RefreshVerifications" };
    private readonly AvaloniaEdit.TextEditor _output = new() { IsReadOnly = true, FontSize = 12, ShowLineNumbers = true,
        FontFamily = new FontFamily("Cascadia Code, Consolas, DejaVu Sans Mono, monospace") };
    private CancellationTokenSource? _cts;
    private bool _closeWhenFinished;
    private string? Root => _roots.SelectedItem as string;

    public VerificationWindow(AgentSession session, string turnId, Func<string, string?> guard,
        Func<string, IReadOnlyList<VerificationDiagnostic>> diagnostics, Func<string, int, int, Task> navigate)
    {
        _session = session; _turnId = turnId; _guard = guard; _lsp = diagnostics; _navigate = navigate;
        var lease = session.Retain();
        Title = "Vérifications du tour — Cubane";
        Width = 1040; Height = 820; MinWidth = 620; MinHeight = 620; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));
        _output.Bind(BackgroundProperty, _output.GetResourceObservable("CubaneEditorBrush"));
        _output.Bind(ForegroundProperty, _output.GetResourceObservable("CubaneTextBrush"));
        var prompt = TurnVerification.Events(session.Record, turnId).OfType<UserPromptEvent>().FirstOrDefault();
        var title = SecretRedactor.Redact(prompt?.Text.ReplaceLineEndings(" ") ?? "Tour introuvable");
        if (title.Length > 180) title = title[..180] + "…";
        var header = new StackPanel { Spacing = 6, Children =
        {
            new TextBlock { Text = "Demande : " + title, TextWrapping = TextWrapping.Wrap },
            new TextBlock { Text = "Choisissez une commande puis exécutez-la. Une sortie réussie ne prouve pas la couverture des tests ni la validité de tout le projet.", TextWrapping = TextWrapping.Wrap, FontSize = 12 },
            _roots,
        } };
        _commands.ItemTemplate = new FuncDataTemplate<ProjectCommand>((command, _) => new TextBlock
            { Text = command is null ? "" : SecretRedactor.Redact($"{(command.Group == CommandGroup.Build ? "Compilation" : "Tests / contrôles")} · {command.Name} · {command.CommandLine}"), TextWrapping = TextWrapping.Wrap });
        _results.ItemTemplate = new FuncDataTemplate<VerificationResult>((result, _) => new TextBlock { Text = result is null ? "" : Summary(result), TextWrapping = TextWrapping.Wrap });
        _diagnostics.ItemTemplate = new FuncDataTemplate<VerificationDiagnostic>((diagnostic, _) =>
        {
            var button = new Button { Content = diagnostic is null ? "" : SecretRedactor.Redact($"{diagnostic.Severity} · {diagnostic.Path}:{diagnostic.Line}:{diagnostic.Column} · {diagnostic.Message}"), HorizontalAlignment = HorizontalAlignment.Stretch };
            button.Click += async (_, _) =>
            {
                if (diagnostic is not null && AllowedPath(diagnostic.Path)) await _navigate(diagnostic.Path, diagnostic.Line, diagnostic.Column);
                else _status.Text = "Ce diagnostic pointe hors des dossiers de la conversation.";
            };
            return button;
        });
        var actions = new WrapPanel { Children = { _run, _stop, _capture, _refresh } };
        foreach (var child in actions.Children) child.Margin = new Thickness(0, 3, 8, 3);
        var tabs = new TabControl { Items =
        {
            new TabItem { Header = "Journal", Content = _output },
            new TabItem { Header = "Diagnostics (clic pour ouvrir)", Content = _diagnostics },
        } };
        var body = new Grid { Margin = new Thickness(16), RowDefinitions = new RowDefinitions("Auto,90,Auto,Auto,Auto,110,Auto,*,Auto") };
        Add(header, 0); Add(_commands, 1); Add(_commandDetail, 2); Add(actions, 3);
        Add(new TextBlock { Text = "Résultats liés à cette demande (Cubane / CLI / LSP)", FontWeight = FontWeight.SemiBold }, 4);
        Add(_results, 5); Add(_detail, 6); Add(tabs, 7); Add(_status, 8);
        void Add(Control control, int row) { Grid.SetRow(control, row); control.Margin = new Thickness(0, 3); body.Children.Add(control); }
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { new CubaneTitleBar() } };
        Grid.SetRow(body, 1); layout.Children.Add(body); Content = layout;
        _roots.SelectionChanged += (_, _) => LoadCommands();
        _commands.SelectionChanged += (_, _) => UpdateCommand();
        _results.SelectionChanged += async (_, _) => await ShowResultAsync();
        _run.Click += async (_, _) => await RunAsync();
        _stop.Click += (_, _) => _cts?.Cancel();
        _capture.Click += async (_, _) => await CaptureDiagnosticsAsync();
        _refresh.Click += async (_, _) => { LoadCommands(); RefreshResults(); await ShowResultAsync(); };
        session.EventAdded += OnEvent;
        Closing += (_, e) => { if (_cts is not null) { e.Cancel = true; _closeWhenFinished = true; _cts.Cancel(); } };
        Closed += (_, _) => { session.EventAdded -= OnEvent; _cts?.Cancel(); lease.Dispose(); };
        _roots.ItemsSource = session.Record.AllDirectories.Distinct().ToList(); _roots.SelectedIndex = 0;
        RefreshResults();
    }

    private bool AllowedPath(string path) => _session.Record.AllDirectories.Any(root => FileSystemOperations.IsSameOrChild(path, root));
    private void OnEvent(AgentEvent e) { if (e is TurnVerificationEvent verification && verification.TurnId == _turnId) RefreshResults(); }
    private void LoadCommands()
    {
        if (Root is null) return;
        try
        {
            var set = ProjectCommands.Load(Root);
            var list = set.Commands.Where(c => c.Group is CommandGroup.Build or CommandGroup.Test).ToList();
            _commands.ItemsSource = list; _commands.SelectedIndex = list.Count > 0 ? 0 : -1;
            _status.Text = set.ConfigError is not null ? "Configuration : " + set.ConfigError : list.Count == 0 ? "Aucune commande de compilation/tests détectée. Définissez-la dans .cubane/commands.json." : "Aucune commande n’est exécutée automatiquement.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
    }
    private void UpdateCommand()
    {
        _run.IsEnabled = _cts is null && _commands.SelectedItem is ProjectCommand;
        try
        {
            _commandDetail.Text = _commands.SelectedItem is ProjectCommand command && Root is { } root
                ? SecretRedactor.Redact($"Commande : {command.CommandLine}\nDossier : {command.ResolveWorkingDirectory(root)} · Source : {command.Source}") : "";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        { _commandDetail.Text = "Dossier d’exécution invalide : " + ex.Message; _run.IsEnabled = false; }
    }
    private void RefreshResults()
    {
        var id = (_results.SelectedItem as VerificationResult)?.Id;
        var results = TurnVerification.Results(_session.Record, _turnId);
        _results.ItemsSource = results;
        _results.SelectedItem = results.FirstOrDefault(r => r.Id == id) ?? results.FirstOrDefault();
        if (results.Count == 0) { _detail.Text = "Aucune vérification disponible pour ce tour."; _output.Text = ""; }
    }
    private static string Summary(VerificationResult result)
    {
        var status = result.Status switch
        {
            VerificationStatus.Running => Active.ContainsKey(result.Id) ? "En cours" : "Fin non confirmée (historique)",
            VerificationStatus.Succeeded => "Commande réussie", VerificationStatus.Failed => "Échec", VerificationStatus.Cancelled => "Arrêtée",
            VerificationStatus.Snapshot => "Instantané partiel", _ => "Résultat non confirmé",
        };
        var source = result.Source switch { VerificationSource.Cli => "CLI · annonce du fournisseur", VerificationSource.LanguageServer => "LSP · documents suivis", _ => "Cubane" };
        return SecretRedactor.Redact($"{result.Started.ToLocalTime():dd/MM HH:mm:ss} · {source} · {status} · {result.Name}");
    }
    private async Task ShowResultAsync()
    {
        if (_results.SelectedItem is not VerificationResult result) return;
        _output.Text = result.Output; _diagnostics.ItemsSource = result.Diagnostics;
        var detail = SecretRedactor.Redact($"{Summary(result)}\n{result.Command}\nDossier : {result.WorkingDirectory} · Code : {result.ExitCode?.ToString() ?? "non fourni"} · Durée : {result.DurationMs / 1000.0:0.0} s · {result.Diagnostics.Count} diagnostic(s).");
        detail += result.Source == VerificationSource.Cli ? "\nAnnonce CLI uniquement ; l’état du projet vérifié n’est pas établi par Cubane." :
            result.Source == VerificationSource.LanguageServer ? "\nDiagnostics disponibles seulement, pouvant concerner des tampons non enregistrés ; aucune analyse globale lancée." :
            result.Relation switch { TurnFileRelation.Matches => "\nLes fichiers capturés du tour correspondaient au disque au lancement.", TurnFileRelation.Different => "\nLes fichiers du tour avaient déjà changé avant ce contrôle.", _ => "\nCorrespondance avec les fichiers du tour non établie." };
        if (result.ChangedDuringRun) detail += " Le projet a changé pendant le contrôle.";
        if (result.Partial) detail += " Périmètre ou empreinte partiels.";
        if (result.OutputTruncated) detail += " Journal tronqué.";
        _detail.Text = detail;
        if (result.WorkspaceDigest is null || result.Status == VerificationStatus.Running) return;
        try
        {
            var current = await VerificationRunner.FingerprintAsync(result.Root);
            if (!ReferenceEquals(_results.SelectedItem, result)) return;
            _detail.Text = detail + (current.Digest == result.WorkspaceDigest ? $"\nÀ {DateTime.Now:HH:mm:ss}, l’état disque suivi correspond au relevé de fin du contrôle." : "\nRésultat ancien : le projet a changé depuis ce contrôle. Relancez une vérification.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _detail.Text = detail + "\nÉtat actuel impossible à vérifier : " + ex.Message; }
    }
    private async Task RunAsync()
    {
        if (_cts is not null || _commands.SelectedItem is not ProjectCommand command || Root is not { } root) return;
        var warning = _guard(root);
        if (_session.IsBusy || warning is not null) { _status.Text = _session.IsBusy ? "Attendez la fin du tour d’agent." : warning; return; }
        if (!FileSystemOperations.IsSameOrChild(command.ResolveWorkingDirectory(root), root))
        { _status.Text = "Le dossier d’exécution est hors du projet choisi : cette commande ne peut pas être liée à sa vérification."; return; }
        var started = new VerificationResult(Guid.NewGuid().ToString("N"), VerificationSource.Cubane, command.Name, root,
            command.CommandLine, command.ResolveWorkingDirectory(root), VerificationStatus.Running, DateTimeOffset.Now);
        _cts = new(); Active[started.Id] = 0;
        _roots.IsEnabled = _commands.IsEnabled = _run.IsEnabled = _capture.IsEnabled = _refresh.IsEnabled = false; _stop.IsEnabled = true;
        _status.Text = "Vérification en cours sur les fichiers enregistrés…";
        try
        {
            var relation = await VerificationRunner.RelationAsync(TurnVerification.Files(_session.Record, _turnId), _session.Record.WorkingDirectory);
            started = started with { Relation = relation };
            await _session.RecordVerificationAsync(_turnId, started);
            var result = _session.IsBusy || _guard(root) is not null ? started with { Status = VerificationStatus.Cancelled,
                Output = "Le contexte a changé pendant la préparation (agent actif ou tampon non enregistré). Aucune commande lancée." } :
                await VerificationRunner.RunAsync(command, root, started, _cts.Token);
            await _session.RecordVerificationAsync(_turnId, result);
            _results.SelectedItem = (_results.ItemsSource as IEnumerable<VerificationResult>)?.FirstOrDefault(r => r.Id == result.Id);
            _status.Text = result.Status == VerificationStatus.Cancelled ? "Vérification arrêtée." : "Vérification terminée. Consultez le résultat, sa date et son périmètre.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { _status.Text = "Vérification impossible : " + ex.Message; }
        finally
        {
            Active.TryRemove(started.Id, out _); _cts.Dispose(); _cts = null;
            _roots.IsEnabled = _commands.IsEnabled = _capture.IsEnabled = _refresh.IsEnabled = true; _stop.IsEnabled = false; UpdateCommand();
            if (_closeWhenFinished) Close();
        }
    }
    private async Task CaptureDiagnosticsAsync()
    {
        if (Root is not { } root || _cts is not null) return;
        var diagnostics = _lsp(root);
        var result = new VerificationResult(Guid.NewGuid().ToString("N"), VerificationSource.LanguageServer, "Diagnostics disponibles", root,
            "", root, VerificationStatus.Snapshot, DateTimeOffset.Now) { Diagnostics = diagnostics.Take(200).ToList(), Partial = true,
            Output = "Instantané des diagnostics actuellement disponibles pour les documents suivis par les serveurs de langage. Aucun serveur relancé ; l’absence de diagnostics ne signifie pas que le projet ne comporte aucune erreur." };
        try { await _session.RecordVerificationAsync(_turnId, result); _status.Text = "Instantané LSP associé au tour."; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { _status.Text = ex.Message; }
    }
}
