using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cubane.App;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.Core.Agents;
using Cubane.Core.Settings;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-loading-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            var project = Path.Combine(config, "project");
            Directory.CreateDirectory(Path.Combine(project, "branch"));
            for (var i = 0; i < 1000; i++) File.WriteAllText(Path.Combine(project, $"file-{i:D4}.txt"), "test");
            var store = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(config));
            var records = new List<AgentSessionRecord>();
            for (var s = 0; s < 20; s++)
            {
                var record = new AgentSessionRecord { ProviderId = "codex", WorkingDirectory = project, Title = $"Conversation {s}" };
                if (s == 1) record.ParentSessionId = records[0].Id;
                for (var i = 0; i < 40; i++)
                {
                    record.Events.Add(new UserPromptEvent($"Demande {i}"));
                    record.Events.Add(new AssistantTextEvent($"Réponse {i}\n\n" + new string('x', 2048)));
                    record.Events.Add(new TurnCompletedEvent(false, "Terminé", null, 1000, 1, [], null));
                }
                store.SaveAsync(record).GetAwaiter().GetResult();
                records.Add(record);
            }
            Measure("Historique complet", () => store.LoadAll());
            Measure("En-têtes à froid", () => store.List());
            Measure("En-têtes en cache", () => store.List());
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var window = new MainWindow { Width = 1280, Height = 900 };
            var settings = new AppSettings { LanguageServersEnabled = false };
            settings.AddRecentFolder(project);
            var vm = new MainWindowViewModel(new SettingsStore(config), settings, new DialogService(window));
            window.DataContext = vm;
            window.Show();
            vm.RefreshProjects();
            Until(() => vm.Projects.Any(p => p.Path == project && p.Sessions.Count == 20));
            vm.Agents.OpenSession(records[0].Id);
            vm.Agents.OpenSession(records[1].Id);
            Until(() => vm.Agents.CurrentSessionId == records[1].Id && !vm.Loading.IsBusy);
            Check(vm.Agents.Messages.Count(m => m.IsUser) == 40 && vm.Agents.Messages.Count(m => m.IsAssistant) == 40,
                "Historique reconstitué intégralement, dernière sélection respectée");
            Until(() => vm.Agents.ParentConversationTitle == records[0].Title);
            vm.Agents.OpenSession(records[2].Id);
            vm.Agents.BeginNewSession(project);
            var newId = vm.Agents.CurrentSessionId;
            Until(() => !vm.Loading.IsBusy);
            Check(vm.Agents.CurrentSessionId == newId, "Nouvelle conversation protégée d'un ancien chargement");
            var root = new FileNodeViewModel(project, true, null, vm.Loading) { IsExpanded = true };
            var load = root.LoadAsync(); Until(() => load.IsCompleted); load.GetAwaiter().GetResult();
            Check(root.Children.Count == 1001, "Mille fichiers et une branche");
            var branch = root.Children.Single(n => n.Name == "branch");
            branch.IsExpanded = true;
            var branchLoad = branch.LoadAsync(); Until(() => branchLoad.IsCompleted);
            File.WriteAllText(Path.Combine(project, "new.txt"), "nouveau");
            root.Refresh(recursive: false);
            var refresh = root.LoadAsync(); Until(() => refresh.IsCompleted); refresh.GetAwaiter().GetResult();
            Check(root.Children.Count == 1002 && ReferenceEquals(branch, root.Children[0]) && branch.IsExpanded,
                "Actualisation sans perte des branches ouvertes");
            var first = vm.Loading.Begin("Chargement des conversations…");
            var second = vm.Loading.Begin("Lecture de l’explorateur…");
            first.Dispose(); Check(vm.Loading.IsBusy, "Opérations simultanées");
            foreach (var width in new[] { 1280, 640 })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.Measure(new Size(width, 900)); window.Arrange(new Rect(0, 0, width, 900));
                Dispatcher.UIThread.RunJobs();
                var gauge = window.GetVisualDescendants().OfType<ProgressBar>().Single(b => b.Width == 100);
                Check(gauge.IsVisible && gauge.IsIndeterminate && gauge.TranslatePoint(default, window) is { } pos
                    && pos.X > width / 2 && pos.Y > 800, "Jauge en bas à droite");
                var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", $"loading-smoke-{width}.png");
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                using var bitmap = new RenderTargetBitmap(new PixelSize(width, 900));
                bitmap.Render(window); bitmap.Save(output, PngBitmapEncoderOptions.Default);
            }
            second.Dispose(); Check(!vm.Loading.IsBusy, "Fin de toutes les opérations");
            window.Close();
            Console.WriteLine("OK : sélection concurrente, historique complet, nouvelle session protégée, explorateur, jauge 1280/640.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Measure(string name, Func<IReadOnlyList<AgentSessionRecord>> action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread(); var watch = Stopwatch.StartNew();
        var records = action(); watch.Stop();
        Console.WriteLine($"{name} : {watch.Elapsed.TotalMilliseconds:F1} ms, {(GC.GetAllocatedBytesForCurrentThread() - before) / 1024d:F0} Kio alloués, {records.Count} conversations.");
    }
    private static void Until(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.Elapsed < TimeSpan.FromSeconds(30)) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Check(done(), "Délai de chargement dépassé");
        Dispatcher.UIThread.RunJobs();
    }
    private static void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); }
}
