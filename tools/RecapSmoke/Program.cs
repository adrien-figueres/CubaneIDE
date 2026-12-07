using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Cubane.App;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.Core.Agents;
using Cubane.Core.Settings;
using Cubane.Core.Workspace;

internal static class Program
{
    // Exécuter uniquement sur le bureau Windows invisible (Invoke-HiddenDesktop.ps1), avec des données temporaires.
    [STAThread]
    private static int Main()
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-recap-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            Directory.CreateDirectory(config);
            var project = Path.Combine(config, "boutique");
            Directory.CreateDirectory(project);
            var history = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(config));
            var now = DateTimeOffset.Now;
            var record = new AgentSessionRecord { Id = "r1", Title = "[boutique] Panier", ProviderId = "claude-code", WorkingDirectory = project };
            record.Events.Add(new UserPromptEvent("Ajoute le calcul du total du panier") { Time = now.AddMinutes(-30) });
            record.Events.Add(new AssistantTextEvent("## Fait\nLe total est calculé dans `Cart.Total()`.") { Time = now.AddMinutes(-29) });
            record.Events.Add(new FilesChangedEvent([new FileChange("src/Cart.cs", FileChangeKind.Created), new FileChange("README.md", FileChangeKind.Modified)], false, []) { Time = now.AddMinutes(-29) });
            record.Events.Add(new TurnCompletedEvent(false, "ok", 0.21, 95_000, 4, [], null) { Usage = new TokenUsage(2000, 900, 40000), Time = now.AddMinutes(-28) });
            record.Events.Add(new UserPromptEvent("Corrige l'arrondi") { Time = now.AddMinutes(-10) });
            record.Events.Add(new TurnCompletedEvent(true, "erreur", null, 5_000, 1, [], "error") { Time = now.AddMinutes(-9) });
            history.SaveAsync(record).GetAwaiter().GetResult();

            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            App.ApplyTheme("Dark");
            var window = new MainWindow { Width = 1280, Height = 800 };
            var settings = new AppSettings { ConversationTitlePrefix = "[{projet}]" };
            var vm = new MainWindowViewModel(new SettingsStore(config), settings, new DialogService(window));
            window.DataContext = vm;
            window.Show();
            Pump();

            vm.ShowRecapCommand.Execute(null);
            Until(() => window.OwnedWindows.OfType<RecapWindow>().Any());
            var recap = window.OwnedWindows.OfType<RecapWindow>().Single();
            var view = recap.GetLogicalDescendants().OfType<MarkdownView>().Single();
            Until(() => view.Markdown?.Contains("Panier") == true);
            Check(view.Markdown!.Contains("# Récapitulatif du jour"), "Titre du récapitulatif du jour");
            Check(view.Markdown.Contains("✗ échec"), "Demande en échec signalée");
            Check(view.Markdown.Contains("Créé `src/Cart.cs`"), "Fichiers touchés");
            Render(recap, "recap-day-Dark");

            var kind = recap.GetLogicalDescendants().OfType<ComboBox>().Single(c => c.Name == "RecapPeriodKind");
            kind.SelectedIndex = 1;
            Until(() => view.Markdown?.Contains("Jour par jour") == true);
            Render(recap, "recap-week-Dark");
            App.ApplyTheme("Light");
            Pump();
            Render(recap, "recap-week-Light");
            recap.Close();

            // Paramètres des agents : aperçu du préfixe.
            var agentSettings = new AgentSettingsViewModel(settings, config, new DialogService(window), () => { });
            Check(agentSettings.TitlePrefixPreview.Contains("[Boutique] Corriger le build"), "Aperçu du préfixe : " + agentSettings.TitlePrefixPreview);
            agentSettings.TitlePrefix = "{inconnue}";
            Check(agentSettings.TitlePrefixError is not null, "Variable inconnue refusée");

            Console.WriteLine("OK : fenêtre du récapitulatif (jour, semaine, thèmes sombre et clair) et aperçu du préfixe.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            try { Directory.Delete(config, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static void Render(Window window, string name)
    {
        const int width = 900, height = 760;
        window.Measure(new Size(width, height));
        window.Arrange(new Rect(0, 0, width, height));
        Pump();
        var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        bitmap.Render(window);
        bitmap.Save(output, PngBitmapEncoderOptions.Default);
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();

    private static void Until(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(15)) { Pump(); Thread.Sleep(10); }
        Pump();
        Check(condition(), "Attente de l'opération asynchrone");
    }

    private static void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); }
}
