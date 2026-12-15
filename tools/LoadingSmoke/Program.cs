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
                for (var i = 0; i < (s == 1 ? 120 : 40); i++)
                {
                    record.Events.Add(new UserPromptEvent($"Demande {i}"));
                    record.Events.Add(new AssistantTextEvent($"Réponse {i}\n\n" + new string('x', 2048)));
                    record.Events.Add(new TurnCompletedEvent(false, "Terminé", null, 1000, 1, [], null));
                }
                store.SaveAsync(record).GetAwaiter().GetResult();
                records.Add(record);
            }
            Measure("Historique complet", () => store.LoadAll());
            Measure("Consommation et non-lus", store.ListSummaries);
            Measure("Consommation et non-lus en cache", store.ListSummaries);
            Measure("En-têtes à froid", () => store.List());
            Measure("En-têtes en cache", () => store.List());
            var startup = Stopwatch.StartNew();
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var window = new MainWindow { Width = 1280, Height = 900 };
            var settings = new AppSettings { LanguageServersEnabled = false };
            settings.AddRecentFolder(project);
            var vm = new MainWindowViewModel(new SettingsStore(config), settings, new DialogService(window));
            window.DataContext = vm;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Console.WriteLine($"Création et affichage de la fenêtre : {startup.Elapsed.TotalMilliseconds:F0} ms");
            vm.RootFolder = project;
            int updates = 0;
            vm.SearchResults.CollectionChanged += (_, _) => updates++;
            vm.SearchQuery = "file-0001";
            vm.SearchQuery = "file-";
            Until(() => vm.SearchResults.Count == 200);
            Check(updates == 1 && vm.SelectedSearchResult == "file-0000.txt", "Résultats groupés et triés");
            vm.SearchQuery = "file-0002";
            vm.RootFolder = null;
            Check(!vm.IsSearchActive && vm.SelectedSearchResult is null && vm.SearchResults.Count == 0,
                "Recherche annulée à la fermeture du projet");
            vm.RefreshProjects();
            Until(() => vm.Projects.Any(p => p.Path == project && p.Sessions.Count == 20));
            var navigation = vm.Projects.Single(p => p.Path == project);
            Until(() => navigation.HasUnread);
            navigation.IsExpanded = false;
            Check(navigation.DisplayedRows.Count == 0, "Projet replié sans contrôles de conversation");
            vm.ConversationFilter = "unread";
            Check(navigation.DisplayedRows.Count > 0, "Le filtre révèle les non-lus");
            vm.ConversationFilter = "all";
            navigation.IsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            var memory = GC.GetTotalMemory(true);
            var opening = Stopwatch.StartNew();
            vm.Agents.OpenSession(records[0].Id);
            vm.Agents.OpenSession(records[1].Id);
            Until(() => vm.Agents.CurrentSessionId == records[1].Id && !vm.Loading.IsBusy);
            Check(vm.Agents.Messages.Count(m => m.IsUser) == 120 && vm.Agents.Messages.Count(m => m.IsAssistant) == 120,
                "Historique reconstitué intégralement, dernière sélection respectée");
            var scroll = window.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Name == "MessagesScroll");
            Until(() => scroll.Viewport.Height > 0 && scroll.Extent.Height > scroll.Viewport.Height &&
                ThreadFollow.IsAtBottom(scroll.Offset.Y, scroll.Viewport.Height, scroll.Extent.Height));
            opening.Stop();
            var retained = GC.GetTotalMemory(true) - memory;
            Console.WriteLine($"120 tours : {opening.Elapsed.TotalMilliseconds:F0} ms, delta du tas géré {retained / 1024} Kio, {scroll.GetVisualDescendants().Count()} visuels");
            var items = (ItemsControl)scroll.Content!;
            var last = vm.Agents.Messages.Count - 1;
            bool Visible(int index) => items.ContainerFromIndex(index) is { } row &&
                row.TranslatePoint(default, scroll) is { } p && p.Y < scroll.Bounds.Height && p.Y + row.Bounds.Height > 0;
            Until(() => Visible(last));
            Check(!Visible(0) && items.GetRealizedContainers().Count() < 60, "Fil virtualisé");
            scroll.ScrollToHome();
            Until(() => Visible(0));
            Check(scroll.Offset.Y == 0, "Début du fil visible");
            scroll.ScrollToEnd();
            Until(() => Visible(last));
            using (var capture = new RenderTargetBitmap(new PixelSize(1280, 900)))
            {
                Directory.CreateDirectory("artifacts");
                capture.Render(window);
                capture.Save("artifacts/loading-thread.png", PngBitmapEncoderOptions.Default);
            }
            Until(() => vm.Agents.ParentConversationTitle == records[0].Title);
            Check(vm.Usage.Periods.Count == 0, "Rapport différé");
            vm.Usage.OpenView();
            Until(() => !vm.Usage.IsLoading && vm.Usage.HasCurrent);
            Check(vm.Usage.CurrentTitle == records[1].Title && vm.Usage.Periods.Count > 0, "Rapport à la demande");
            vm.Usage.CloseView();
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
            Check(!window.GetVisualDescendants().Any(v => v is TerminalView or OutputView), "Éditeurs masqués différés");
            foreach (var id in new[] { "codex", "claude-code", "gemini" })
                settings.AgentExecutables[id] = Path.Combine(config, "absent", id);
            settings.LastFolder = project;
            settings.OpenFiles = [Path.Combine(project, "file-0001.txt"), Path.Combine(project, "file-0002.txt")];
            var expectedActive = settings.ActiveFile = settings.OpenFiles[1];
            var restore = vm.RestoreSessionAsync([]);
            Until(() => restore.IsCompleted);
            restore.GetAwaiter().GetResult();
            Check(vm.Documents.Count == 2 && vm.ActiveDocument?.FilePath == expectedActive, "Onglets restaurés");
            Check(!vm.Terminal.IsRunning && vm.Terminal.Output.TextLength == 0, "Shell différé");
            vm.IsCodePanelVisible = true;
            vm.IsTerminalVisible = true;
            Until(() => vm.Terminal.IsRunning);
            vm.BottomTab = MainWindowViewModel.OutputTab;
            Until(() => window.GetVisualDescendants().OfType<OutputView>().Any(v => v.IsVisible));
            vm.BottomTab = MainWindowViewModel.TerminalTab;
            Until(() => window.GetVisualDescendants().OfType<TerminalView>().Single().IsVisible);
            Check(!window.GetVisualDescendants().OfType<OutputView>().Single().IsVisible, "Bascule des onglets du bas");
            window.Close();
            Until(() => !window.IsVisible);
            Console.WriteLine("OK : sélection concurrente, historique complet, nouvelle session protégée, explorateur, jauge 1280/640.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Measure<T>(string name, Func<IReadOnlyList<T>> action)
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
