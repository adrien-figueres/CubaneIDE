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
using Cubane.Core.Projects;
using Cubane.Core.Settings;
using Cubane.Core.Workspace;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-verification-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            Directory.CreateDirectory(config);
            var project = Path.Combine(config, "projet"); Directory.CreateDirectory(Path.Combine(project, "src"));
            var file = Path.Combine(project, "src", "a.cs"); File.WriteAllText(file, "avant\n");
            ProjectCommands.CreateConfig(project,
            [
                new() { Name = "Compilation simulée", CommandLine = "echo compilation-ok", Group = CommandGroup.Build, Source = "simulation" },
                new() { Name = "Tests simulés", CommandLine = "echo src/a.cs(2,3): error CS001: exemple & exit /b 3", Group = CommandGroup.Test, Source = "simulation" },
                new() { Name = "Contrôle long simulé", CommandLine = "ping -n 20 127.0.0.1 >nul", Group = CommandGroup.Test, Source = "simulation" },
            ]);
            var before = ProjectSnapshot.Capture(project, captureContent: true); File.WriteAllText(file, "après\n");
            var record = new AgentSessionRecord { ProviderId = "codex", WorkingDirectory = project, Title = "Simulation de vérification" };
            record.Events.Add(new UserPromptEvent("Corriger la connexion puis vérifier le résultat") { TurnId = "smoke-turn" });
            record.Events.Add(new TurnCompletedEvent(false, "modifié", null, 1000, 1, [], null));
            record.Events.Add(new FilesChangedEvent(ProjectSnapshot.Diff(before, ProjectSnapshot.Capture(project, captureContent: true)), false, []));
            var store = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(config));
            var save = store.SaveAsync(record); Until(() => save.IsCompleted); save.GetAwaiter().GetResult();
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var main = new MainWindow { Width = 1280, Height = 900 };
            var vm = new MainWindowViewModel(new SettingsStore(config), new AppSettings { LanguageServersEnabled = false }, new DialogService(main));
            vm.Agents.OpenSession(record.Id); main.DataContext = vm; main.Show(); Pump(main, 1280, 900);
            var session = vm.Agents.CurrentSession!;
            var entry = main.GetLogicalDescendants().OfType<Button>().Distinct().Single(b =>
                b.Content?.ToString() == "Vérifier le résultat…" && b.DataContext is AgentMessageViewModel { CanVerify: true });
            Click(entry); Until(() => main.OwnedWindows.OfType<VerificationWindow>().Any());
            var window = main.OwnedWindows.OfType<VerificationWindow>().Single();
            var commands = window.GetLogicalDescendants().OfType<ListBox>().Single(b => b.Name == "VerificationCommands");
            var run = Named(window, "RunVerification");
            commands.SelectedItem = commands.ItemsSource!.Cast<ProjectCommand>().Single(c => c.Group == CommandGroup.Build);
            Click(run);
            Until(() => TurnVerification.Results(session.Record, "smoke-turn").Any(r => r.Source == VerificationSource.Cubane && r.Status == VerificationStatus.Succeeded) && run.IsEnabled);
            var built = TurnVerification.Results(session.Record, "smoke-turn").Single();
            Check(built.ExitCode == 0 && built.Output.Contains("compilation-ok") && built.Relation == TurnFileRelation.Matches, "Résultat observé de la commande courte");
            commands.SelectedItem = commands.ItemsSource!.Cast<ProjectCommand>().Single(c => c.Name == "Contrôle long simulé");
            Click(run); Click(Named(window, "StopVerification"));
            Until(() => TurnVerification.Results(session.Record, "smoke-turn").Any(r => r.Status == VerificationStatus.Cancelled) && run.IsEnabled);
            vm.Agents.BeginNewSession(project);
            vm.Agents.OpenSession(record.Id);
            Check(ReferenceEquals(session, vm.Agents.CurrentSession), "Session d’origine conservée pendant la vérification");
            vm.Agents.BeginNewSession(project);
            commands.SelectedItem = commands.ItemsSource!.Cast<ProjectCommand>().Single(c => c.Name == "Tests simulés");
            Click(run);
            Until(() => TurnVerification.Results(session.Record, "smoke-turn").Any(r => r.Status == VerificationStatus.Failed) && run.IsEnabled);
            var failed = TurnVerification.Results(session.Record, "smoke-turn").Single(r => r.Status == VerificationStatus.Failed);
            Check(failed.ExitCode == 3 && failed.Diagnostics.Count == 1, "Échec et diagnostic capturés");
            Check(!vm.Agents.CurrentSession!.Record.Events.OfType<TurnVerificationEvent>().Any(), "Résultat attaché au tour d’origine après changement de conversation");
            var tabs = window.GetLogicalDescendants().OfType<TabControl>().Single(); tabs.SelectedIndex = 1; Pump(window, 1040, 820);
            var diagnostic = window.GetLogicalDescendants().OfType<Button>().First(b => b.DataContext is VerificationDiagnostic);
            Click(diagnostic); Until(() => vm.ActiveDocument?.FilePath == file);
            Check(vm.ActiveDocument!.FilePath == file, "Navigation depuis un diagnostic");
            var previous = session.Record.Events.Count;
            vm.ActiveDocument.Document.Insert(0, "// brouillon\n"); Click(run);
            Check(session.Record.Events.Count == previous && run.IsEnabled, "Refus de vérifier des tampons non enregistrés");
            Click(Named(window, "CaptureVerificationDiagnostics"));
            Until(() => TurnVerification.Results(session.Record, "smoke-turn").Any(r => r.Source == VerificationSource.LanguageServer));
            Check(TurnVerification.Results(session.Record, "smoke-turn").Single(r => r.Source == VerificationSource.LanguageServer).Partial, "Instantané LSP explicitement partiel");
            var results = window.GetLogicalDescendants().OfType<ListBox>().Single(b => b.Name == "VerificationResults");
            results.SelectedItem = results.ItemsSource!.Cast<VerificationResult>().First(r => r.Status == VerificationStatus.Failed);
            File.AppendAllText(file, "// changement ultérieur\n"); Click(Named(window, "RefreshVerifications"));
            Until(() => window.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Résultat ancien") == true));
            tabs.SelectedIndex = 0;
            foreach (var theme in new[] { "Dark", "Light" })
            {
                App.ApplyTheme(theme);
                foreach (var width in new[] { 1040, 640 })
                {
                    window.Width = width; Pump(window, width, 820);
                    var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", $"verification-{theme}-{width}.png");
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 820)); bitmap.Render(window); bitmap.Save(output, PngBitmapEncoderOptions.Default);
                }
            }
            window.Close();
            vm.Agents.OpenSession(record.Id); Pump(main, 1280, 900);
            Click(main.GetLogicalDescendants().OfType<Button>().Distinct().Single(b =>
                b.Content?.ToString() == "Voir les modifications…" && b.DataContext is AgentMessageViewModel { IsChanges: true }));
            var changes = main.OwnedWindows.OfType<ChangesWindow>().Single();
            Click(changes.GetLogicalDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Vérifications…"));
            Until(() => main.OwnedWindows.OfType<VerificationWindow>().Any());
            main.OwnedWindows.OfType<VerificationWindow>().Single().Close(); changes.Close();
            Check(store.Load(session.Record.Id)!.Events.OfType<TurnVerificationEvent>().Any(), "Résultats persistés");
            Console.WriteLine("OK : accès depuis le tour, commandes courtes réussies/en échec, diagnostic et navigation, contexte de conversation, brouillon protégé, LSP partiel, résultat ancien, persistance et rendus clair/sombre 1040/640.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static Button Named(Window window, string name) => window.GetLogicalDescendants().OfType<Button>().Distinct().Single(b => b.Name == name);
    private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
    private static void Pump(Window window, int width, int height) { Dispatcher.UIThread.RunJobs(); window.Measure(new Size(width, height)); window.Arrange(new Rect(0, 0, width, height)); Dispatcher.UIThread.RunJobs(); }
    private static void Until(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(15)) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Dispatcher.UIThread.RunJobs(); Check(condition(), "Attente de l’opération");
    }
    private static void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); }
}
