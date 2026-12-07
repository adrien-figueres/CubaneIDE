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
            window.FindControl<Button>("GeneratedDocumentsTab")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var panel = window.FindControl<GeneratedDocumentsView>("GeneratedDocumentsPanel")!;
            Until(() => panel.GetVisualDescendants().OfType<ComboBox>().Any());
            var files = panel.GetVisualDescendants().OfType<ComboBox>().Single();
            Until(() => files.ItemCount == 1 && panel.GetVisualDescendants().OfType<MarkdownView>().Any(m => m.Markdown!.Contains("terminées")));
            File.WriteAllText(file, "# Audit actualisé\n\nUne nouvelle vérification est disponible.");
            // Vérifie le réveil automatique du vrai minuteur, sans clic sur Actualiser.
            Until(() => panel.GetVisualDescendants().OfType<MarkdownView>().Any(m => m.Markdown!.Contains("actualisé")));
            var html = Path.Combine(project, "rapport.html");
            File.WriteAllText(html, "<h1>Audit HTML</h1><p>Rapport statique</p><script>document.body.innerText='SCRIPT EXECUTE'</script>");
            Until(() => files.ItemCount == 2);
            files.SelectedItem = files.Items.Cast<ComboBoxItem>().Single(i => (string?)i.Tag == html);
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
            var source = panel.GetVisualDescendants().OfType<CheckBox>().Single();
            source.IsChecked = true;
            Until(() => panel.GetVisualDescendants().OfType<TextBox>().Any(t => t.Text!.Contains("Audit HTML")));
            File.Delete(html);
            Until(() => files.ItemCount == 1 && panel.GetVisualDescendants().OfType<TextBox>().Any(t => t.Text!.Contains("actualisé")));
            source.IsChecked = false;
            foreach (var theme in new[] { "Dark", "Light" })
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
            var other = Path.Combine(config, "other"); Directory.CreateDirectory(other);
            vm.Agents.SetWorkingDirectory(other);
            Until(() => files.ItemCount == 0 && !panel.GetVisualDescendants().OfType<MarkdownView>().Any());
            window.FindControl<Button>("ConversationTab")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!window.FindControl<AgentPanelView>("AgentPanel")!.IsVisible) throw new Exception("Conversation inaccessible");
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
