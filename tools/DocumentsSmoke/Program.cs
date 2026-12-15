using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cubane.App;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.Core.Settings;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-documents-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        Directory.CreateDirectory(config);
        try
        {
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var window = new MainWindow { Width = 1280, Height = 900 };
            var vm = new MainWindowViewModel(new SettingsStore(config), new AppSettings(), new DialogService(window));
            window.DataContext = vm;
            window.Show();
            var project = Path.Combine(config, "project");
            Directory.CreateDirectory(project);
            vm.Agents.SetWorkingDirectory(project);
            var file = Path.Combine(project, "audit-sonarqube.md");
            File.WriteAllText(file, "# Audit SonarQube\n\nRapport avant compilation.\n\n| Contrôle | Résultat |\n|---|---|\n| Bugs | 0 |\n| Vulnérabilités | 0 |\n\n## Conclusion\n\nLes vérifications sont terminées.");
            var agentPanel = window.FindControl<AgentPanelView>("AgentPanel")!;
            var documentsButton = agentPanel.FindControl<Button>("DocumentsButton")!;
            // Le bouton n'apparaît dans l'en-tête de conversation qu'une fois un document trouvé.
            Until(() => documentsButton.IsVisible);
            documentsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var panel = window.FindControl<GeneratedDocumentsView>("GeneratedDocumentsPanel")!;
            Until(() => panel.IsVisible && !agentPanel.IsVisible && panel.GetVisualDescendants().OfType<ListBox>().Any());
            var files = panel.GetVisualDescendants().OfType<ListBox>().Single();
            Until(() => files.ItemCount == 1 && panel.GetVisualDescendants().OfType<MarkdownView>().Any(m => m.Markdown!.Contains("terminées")));
            File.WriteAllText(file, "# Audit actualisé\n\nUne nouvelle vérification est disponible.\n\n| Contrôle | Résultat |\n|---|---|\n| Compilation | Réussie |\n| Tests | 12 sur 12 |\n\n## Exemple\n\n```cs\npublic class Audit\n{\n    // Rapport local\n    public string Statut => \"Validé\";\n}\n```");
            // Vérifie le réveil automatique du vrai minuteur, sans clic sur Actualiser.
            Until(() => panel.GetVisualDescendants().OfType<MarkdownView>().Any(m => m.Markdown!.Contains("actualisé")));
            var html = Path.Combine(project, "rapport.html");
            File.WriteAllText(html, "<h1>Audit HTML</h1><p>Rapport statique</p><script>document.body.innerText='SCRIPT EXECUTE'</script>");
            Until(() => files.ItemCount == 2);
            files.SelectedItem = files.Items.Cast<ListBoxItem>().Single(i => (string?)i.Tag == html);
            Until(() => panel.GetVisualDescendants().OfType<NativeWebView>().Any());
            var web = panel.GetVisualDescendants().OfType<NativeWebView>().Single();
            Until(() => web.AdapterInfo is not null);
            Task<string?>? isolation = null;
            Until(() =>
            {
                if (isolation?.IsCompletedSuccessfully == true && isolation.Result == "true") return true;
                if (isolation is null || isolation.IsCompleted)
                {
                    isolation = web.InvokeScript("(() => { const f=document.querySelector('iframe'); return !!f && f.getAttribute('sandbox') === '' && f.contentDocument === null; })()");
                }
                return false;
            });
            var source = panel.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Single(t => (t.Content as string) == "Source");
            source.IsChecked = true;
            Until(() => panel.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Any(t => t.Text!.Contains("Audit HTML")));
            File.Delete(html);
            Until(() => files.ItemCount == 1 && panel.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Any(t => t.Text!.Contains("actualisé")));
            source.IsChecked = false;
            var guideFolder = Path.Combine(project, "guides"); Directory.CreateDirectory(guideFolder);
            File.WriteAllText(Path.Combine(project, "CLAUDE.md"), "# Consignes du projet");
            File.WriteAllText(Path.Combine(guideFolder, "CLAUDE.md"), "# Consignes des guides");
            Until(() => files.ItemCount == 3);
            var search = panel.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "DocumentSearch");
            search.Text = "CLAUDE"; Until(() => files.ItemCount == 2);
            files.SelectedItem = files.Items.Cast<ListBoxItem>().Single(i => (string?)i.Tag == Path.Combine(guideFolder, "CLAUDE.md"));
            Until(() => panel.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SelectedDocumentTitle").Text == "CLAUDE.md" && panel.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SelectedDocumentPath").Text!.Contains("guides"));
            search.Text = "aucun-fichier-correspondant"; Until(() => files.ItemCount == 0);
            if (panel.GetVisualDescendants().OfType<MarkdownView>().Any()) throw new Exception("Ancien document conservé après recherche vide");
            search.Text = ""; Until(() => files.ItemCount == 3);
            files.SelectedItem = files.Items.Cast<ListBoxItem>().Single(i => (string?)i.Tag == file);
            Until(() => panel.GetVisualDescendants().OfType<MarkdownView>().Any(m => m.Markdown!.Contains("actualisé")));
            Until(() => panel.GetVisualDescendants().OfType<SelectableTextBlock>()
                .Any(t => t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Count(r => r.Foreground != null) > 5));
            var focus = panel.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Single(t => t.Name == "ReadingMode");
            focus.IsChecked = true;
            Until(() => !files.IsEffectivelyVisible);
            focus.IsChecked = false;
            Until(() => files.IsEffectivelyVisible);
            foreach (var theme in new[] { "Dark", "Light", "Argile" })
            {
                App.ApplyTheme(theme);
                foreach (var width in new[] { 1280, 640 })
                {
                    window.Width = width;
                    Dispatcher.UIThread.RunJobs();
                    window.Measure(new Size(width, 900)); window.Arrange(new Rect(0, 0, width, 900));
                    Dispatcher.UIThread.RunJobs();
                    var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", $"documents-{theme}-{width}.png");
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 900));
                    bitmap.Render(window); bitmap.Save(output, PngBitmapEncoderOptions.Default);
                }
            }
            var csv = Path.Combine(project, "résultats.csv");
            File.WriteAllText(csv, "nom,total\nventes,123");
            Until(() => files.Items.Cast<ListBoxItem>().Any(i => (string?)i.Tag == csv));
            files.SelectedItem = files.Items.Cast<ListBoxItem>().Single(i => (string?)i.Tag == csv);
            Until(() => panel.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Any(t => t.IsReadOnly && t.Text.Contains("ventes,123")));
            var other = Path.Combine(config, "other"); Directory.CreateDirectory(other);
            vm.Agents.SetWorkingDirectory(other);
            Until(() => files.ItemCount == 0 && !panel.GetVisualDescendants().OfType<MarkdownView>().Any() && !documentsButton.IsVisible);
            panel.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Revenir à la conversation")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!agentPanel.IsVisible || panel.IsVisible) throw new Exception("Conversation inaccessible");
            window.Width = 1280;
            Dispatcher.UIThread.RunJobs();
            window.Measure(new Size(1280, 900)); window.Arrange(new Rect(0, 0, 1280, 900));
            Dispatcher.UIThread.RunJobs();
            using (var bitmap = new RenderTargetBitmap(new PixelSize(1280, 900)))
            {
                bitmap.Render(window);
                bitmap.Save(Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "documents-conversation.png"), PngBitmapEncoderOptions.Default);
            }
            Console.WriteLine("OK : documents détectés, modification automatique, HTML/source, suppression, changement de projet, retour conversation, captures 1280/640 clair/sombre.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Until(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (condition() || watch.Elapsed > TimeSpan.FromSeconds(15)) frame.Continue = false; };
        timer.Start();
        Dispatcher.UIThread.PushFrame(frame);
        timer.Stop();
        Dispatcher.UIThread.RunJobs();
        if (!condition()) throw new Exception("Condition attendue non satisfaite.");
    }
}
