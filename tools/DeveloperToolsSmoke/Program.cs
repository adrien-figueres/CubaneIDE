using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Cubane.App;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.Core.Agents;
using Cubane.Core.Lsp;
using Cubane.Core.Debugging;
using Cubane.Core.Files;
using Cubane.Core.Settings;
using Cubane.Core.Versioning;

internal static class Program
{
    private static DeveloperToolsWindow? _tools;
    [STAThread]
    private static int Main(string[] args)
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-developer-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            var comparisonOnly = args is ["--comparison-only"];
            if (args.Length != 2 && !comparisonOnly) throw new ArgumentException("Arguments : chemin de Python et dossier debugpy/adapter installé, ou --comparison-only (Git et prévisualisations LSP).");
            Directory.CreateDirectory(config); var project = Path.Combine(config, "projet"); Directory.CreateDirectory(project);
            var first = Path.Combine(project, "a.cs"); var second = Path.Combine(project, "b.cs");
            File.WriteAllText(first, "alpha\n"); File.WriteAllText(second, "alpha\n");
            Git(project, "init", "--initial-branch=main"); Git(project, "config", "user.name", "Cubane Tests"); Git(project, "config", "user.email", "cubane@example.invalid");
            Git(project, "config", "commit.gpgsign", "false"); Git(project, "config", "core.hooksPath", Path.Combine(project, "no-hooks"));
            var target = Path.Combine(project, "calcul.py"); File.WriteAllText(target, "def calcul():\n    valeur = 41\n    valeur += 1\n    print(valeur)\n    return valeur\nresultat = calcul()\nprint(resultat)\n");
            Directory.CreateDirectory(Path.Combine(project, ".cubane"));
            if (!comparisonOnly) File.WriteAllText(DebugConfigurations.PathOf(project), JsonSerializer.Serialize(new { schemaVersion = 1, configurations = new[] { new
            {
                name = "Python réel (debugpy)", adapter = args[0], args = new[] { args[1] }, request = "launch",
                configuration = new { type = "python", program = target, cwd = project, console = "internalConsole", justMyCode = true, python = new[] { args[0] } },
            } } }));
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var main = new MainWindow { Width = 1280, Height = 900 };
            var vm = new MainWindowViewModel(new SettingsStore(config), new AppSettings { LanguageServersEnabled = false }, new DialogService(main));
            vm.RootFolder = project; main.DataContext = vm; main.Show(); Pump(); Await(vm.OpenFileAsync(first));
            WorkspaceEdits(main, vm, first, second, project);
            _tools = new DeveloperToolsWindow(vm, project); _tools.Show(main); Pump();
            var query = Named<TextBox>(_tools, "ProjectTextQuery"); query.Text = "alpha"; Click(Named<Button>(_tools, "SearchProjectText"));
            var hits = Named<ListBox>(_tools, "ProjectTextHits"); Until(() => hits.ItemCount == 2);
            Check(hits.ItemsSource!.Cast<TextSearchHit>().All(h => h.Line == 1), "Recherche globale");
            _tools.SelectTab(1); Await(_tools.RefreshGitAsync());
            var files = Named<ListBox>(_tools, "GitFiles"); files.SelectedItem = files.ItemsSource!.Cast<GitFile>().Single(f => f.Path == "a.cs");
            Click(Named<Button>(_tools, "StageGitFile")); Until(() => files.ItemsSource!.Cast<GitFile>().Any(f => f.Path == "a.cs" && f.Staged));
            Named<TextBox>(_tools, "GitCommitMessage").Text = "Commit depuis Cubane (projet temporaire)"; Click(Named<Button>(_tools, "CommitGit"));
            Until(() => files.ItemsSource!.Cast<GitFile>().All(f => f.Path != "a.cs"));
            _tools.SelectTab(0); Capture(_tools, "developer-search", 1080, 820);
            _tools.SelectTab(1); Capture(_tools, "developer-git", 1080, 820);
            if (comparisonOnly)
            {
                Console.WriteLine("OK : comparaisons LSP multi-fichiers (annulation, application, Undo, conflit), recherche et index/commit Git réel.");
                _tools.Close(); main.Close(); return 0;
            }
            _tools.SelectTab(2); Await(vm.GoToAsync(target, 3, 1)); Until(() => vm.ActiveDocument?.CaretLine == 3);
            Await(_tools.ToggleBreakpointAsync()); Check(Named<ListBox>(_tools, "DebugBreakpoints").ItemCount == 1, "Point d’arrêt");
            var starting = _tools.StartDebugAsync(); Await(starting, 45);
            var frames = Named<ListBox>(_tools, "DebugFrames"); var variables = Named<ListBox>(_tools, "DebugVariables");
            Until(() => frames.ItemCount > 0 && variables.ItemsSource is IEnumerable<DebugVariable> values && values.Any(v => v.Name == "valeur" && v.Value == "41"), 30);
            Check(Named<ListBox>(_tools, "DebugBreakpoints").ItemsSource!.Cast<DebugBreakpoint>().Any(p => p.Verified), "Point vérifié par l’adaptateur réel");
            Check(vm.ActiveDocument?.DebugLine == 3, "Repère d’exécution dans l’éditeur");
            Capture(main, "developer-debug-editor", 1280, 900);
            Await(_tools.ExecuteDebugAsync("next"));
            Until(() => variables.ItemsSource is IEnumerable<DebugVariable> values && values.Any(v => v.Name == "valeur" && v.Value == "42"), 15);
            foreach (var theme in new[] { "Dark", "Light" })
            {
                App.ApplyTheme(theme);
                foreach (var width in new[] { 1080, 640 }) Capture(_tools, $"developer-debug-{theme}-{width}", width, 820);
            }
            Await(_tools.ExecuteDebugAsync("continue")); Until(() => vm.Documents.All(d => d.DebugLine is null), 15); Await(_tools.StopDebugAsync());
            Check(vm.Settings.DebugBreakpoints[project].Count == 1, "Persistance des points");
            _tools.Close(); _tools = null;
            var gitMenu = main.GetLogicalDescendants().OfType<MenuItem>().Single(m => m.Header?.ToString() == "Git…");
            gitMenu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Until(() => main.OwnedWindows.OfType<DeveloperToolsWindow>().Any());
            _tools = main.OwnedWindows.OfType<DeveloperToolsWindow>().Single();
            Check(_tools.ProjectRoot == project, "Accès depuis le menu principal");
            Check(Named<ListBox>(_tools, "DebugBreakpoints").ItemCount == 1, "Points retrouvés après réouverture des outils");
            _tools.Close(); _tools = null;
            Console.WriteLine("OK : recherche globale, prévisualisation multi-fichiers (annulation/application/conflit/Undo), Git réel (index/commit), debugpy réel (point vérifié, pile, variables 41→42, pas suivant, continuer, arrêt), repères et rendus 1080/640.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { if (_tools is not null) { try { Await(_tools.StopDebugAsync()); _tools.Close(); } catch { } } }
    }
    private static void WorkspaceEdits(Window owner, MainWindowViewModel vm, string first, string second, string root)
    {
        using var toClient = new AnonymousPipeServerStream(PipeDirection.Out);
        using var fromClient = new AnonymousPipeServerStream(PipeDirection.In);
        using var clientReads = new AnonymousPipeClientStream(PipeDirection.In, toClient.ClientSafePipeHandle);
        using var clientWrites = new AnonymousPipeClientStream(PipeDirection.Out, fromClient.ClientSafePipeHandle);
        var server = new JsonRpcConnection(fromClient, toClient) { RequestHandler = (method, _) => method == "initialize" ? new JsonObject { ["capabilities"] = new JsonObject() } : null };
        server.Start(); var connecting = LanguageClient.ConnectAsync(clientReads, clientWrites, root, "csharp"); Await(connecting); var client = connecting.Result;
        try
        {
            LspFileEdits Edit(string path) => new(path, null, [new(new(new(0, 0), new(0, 5)), "beta")]);
            var edits = new[] { Edit(first), Edit(second) };
            var preview = WorkspaceEditPreviewWindow.ApplyAsync(owner, vm, client, edits);
            Until(() => owner.OwnedWindows.OfType<WorkspaceEditPreviewWindow>().Any()); owner.OwnedWindows.OfType<WorkspaceEditPreviewWindow>().Single().Close(false); Await(preview);
            Check(vm.Documents.Single(d => d.FilePath == first).Document.Text == "alpha\n", "Annulation sans modification");
            preview = WorkspaceEditPreviewWindow.ApplyAsync(owner, vm, client, edits); Until(() => owner.OwnedWindows.OfType<WorkspaceEditPreviewWindow>().Any());
            Click(Named<Button>(owner.OwnedWindows.OfType<WorkspaceEditPreviewWindow>().Single(), "ApplyWorkspaceEdit")); Await(preview);
            Check(vm.Documents.Where(d => d.FilePath == first || d.FilePath == second).All(d => d.IsDirty && d.Document.Text == "beta\n"), "Deux tampons modifiés");
            Check(File.ReadAllText(first) == "alpha\n" && File.ReadAllText(second) == "alpha\n", "Disque préservé");
            foreach (var doc in vm.Documents) doc.Document.UndoStack.Undo();
            preview = WorkspaceEditPreviewWindow.ApplyAsync(owner, vm, client, edits); Until(() => owner.OwnedWindows.OfType<WorkspaceEditPreviewWindow>().Any());
            var firstDoc = vm.Documents.Single(d => d.FilePath == first); firstDoc.Document.Insert(0, "USER ");
            Click(Named<Button>(owner.OwnedWindows.OfType<WorkspaceEditPreviewWindow>().Single(), "ApplyWorkspaceEdit"));
            Until(() => preview.IsCompleted); Check(preview.IsFaulted && vm.Documents.Single(d => d.FilePath == second).Document.Text == "alpha\n", "Conflit détecté avant toute application");
            firstDoc.Document.UndoStack.Undo();
        }
        finally { Await(client.DisposeAsync().AsTask()); Await(server.DisposeAsync().AsTask()); }
    }
    private static void Git(string root, params string[] args)
    {
        var task = CliProcess.RunAsync("git", ["-C", root, .. args], TimeSpan.FromSeconds(15)); Await(task);
        Check(task.Result.ExitCode == 0, task.Result.StandardError);
    }
    private static T Named<T>(Window window, string name) where T : Control => window.GetLogicalDescendants().OfType<T>().Distinct().Single(c => c.Name == name);
    private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    private static void Capture(Window window, string name, int width, int height)
    {
        window.Width = width; window.Height = height; Pump(); window.Measure(new Size(width, height)); window.Arrange(new Rect(0, 0, width, height)); Pump();
        var path = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", name + ".png"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height)); bitmap.Render(window); bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Await(Task task, int seconds = 15) { Until(() => task.IsCompleted, seconds); task.GetAwaiter().GetResult(); }
    private static void Until(Func<bool> condition, int seconds = 15)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew(); while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(seconds)) { Pump(); Thread.Sleep(10); }
        Pump(); Check(condition(), "Attente de l’opération");
    }
    private static void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); }
}
