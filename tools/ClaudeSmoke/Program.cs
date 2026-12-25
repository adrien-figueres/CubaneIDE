using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Cubane.App;
using Cubane.App.Views;
using Cubane.Core.Agents.ClaudeCode;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var root = Directory.CreateTempSubdirectory("cubane-claude-smoke-").FullName;
        var project = Directory.CreateDirectory(Path.Combine(root, "projet")).FullName;
        var profile = Path.Combine(root, "profil");
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", root);
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", profile);
        try
        {
            var skill = Directory.CreateDirectory(Path.Combine(profile, "skills", "revue")).FullName;
            File.WriteAllText(Path.Combine(skill, "SKILL.md"), "---\nname: revue\ndescription: Relire les changements\n---\n\nVérifier la couverture des tests.");
            File.WriteAllText(Path.Combine(project, "rapport.html"), "<h1>Rapport</h1>\n<script>throw Error()</script>");
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            App.ApplyTheme("Dark");
            var library = new ClaudeLibraryWindow(true, project);
            library.Show();
            Until(() => Find<Button>(library, "Ajouter au projet…").IsVisible);
            Render(library, 960, 620, "skills");
            Click(library, "Ajouter au projet…");
            Click(library.OwnedWindows.Single(w => w.IsVisible), "Ajouter");
            Until(() => Find<Button>(library, "Modifier…").IsVisible);
            Render(library, 600, 510, "skills-small");
            var search = library.GetLogicalDescendants().OfType<TextBox>().First();
            search.Text = "introuvable";
            Until(() => library.GetLogicalDescendants().OfType<ListBox>().Single().ItemCount == 0);
            if (args.Contains("catalogue"))
            {
                Click(library, "Catalogue Anthropic");
                Until(() => library.GetLogicalDescendants().OfType<ListBox>().Single().ItemCount > 1, 60);
                Until(() => Find<Button>(library, "Ajouter au projet…").IsVisible);
                Render(library, 980, 680, "catalogue");
            }
            library.Close();
            App.ApplyTheme("Light");
            var artifacts = new ClaudeLibraryWindow(false, project);
            artifacts.Show();
            Until(() => Find<Button>(artifacts, "Ajouter au projet…").IsVisible);
            Render(artifacts, 900, 600, "artifacts");
            Click(artifacts, "Ajouter au projet…");
            Click(artifacts.OwnedWindows.Single(w => w.IsVisible), "Ajouter");
            try { Until(() => File.Exists(Path.Combine(project, ".cubane", "artifacts", "rapport.html")) &&
                !Find<Button>(artifacts, "Ajouter au projet…").IsVisible && Find<Button>(artifacts, "Ouvrir dans l’éditeur").IsVisible); }
            catch
            {
                Render(artifacts, 900, 600, "failed");
                foreach (var dialog in artifacts.OwnedWindows.Where(w => w.IsVisible))
                    Console.Error.WriteLine(string.Join(" ", dialog.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text)));
                Console.Error.WriteLine(string.Join(" ", Directory.GetFiles(project, "*", SearchOption.AllDirectories)));
                throw;
            }
            Click(artifacts, "Ouvrir dans l’éditeur");
            if (artifacts.OpenPath == null) throw new Exception("Éditeur inaccessible.");
            var scheduler = new ClaudeScheduler(root, (_, _) => Task.FromResult("Vérification terminée."));
            var init = scheduler.InitializeAsync();
            Until(() => init.IsCompletedSuccessfully);
            var tasks = new ClaudeTasksWindow(scheduler, project, _ => true);
            tasks.Show();
            Render(tasks, 800, 550, "empty");
            Click(tasks, "Nouvelle tâche…");
            var editor = tasks.OwnedWindows.Single(w => w.IsVisible);
            editor.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Name == "TaskName").Text = "Revue du matin";
            editor.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Name == "TaskPrompt").Text = "Résume les modifications récentes et les tests à prévoir.";
            Render(editor, 680, 730, "edit");
            Click(editor, "Enregistrer");
            Click(editor.OwnedWindows.Single(w => w.IsVisible), "Activer");
            Until(() => !editor.IsVisible && scheduler.Items.Count == 1);
            Click(tasks, "Exécuter");
            Click(tasks.OwnedWindows.Single(w => w.IsVisible), "Exécuter");
            Until(() => scheduler.Items.Single().History.FirstOrDefault()?.State == "Terminée");
            App.ApplyTheme("Dark");
            Render(tasks, 940, 620, "agenda");
            Click(tasks, "Suspendre");
            Until(() => !scheduler.Items.Single().Task.Enabled);
            Render(tasks, 590, 510, "agenda-small");
            Click(tasks, "Supprimer…");
            Click(tasks.OwnedWindows.Single(w => w.IsVisible), "Supprimer");
            Until(() => scheduler.Items.Count == 0);
            tasks.Close();
            var dispose = scheduler.DisposeAsync().AsTask();
            Until(() => dispose.IsCompletedSuccessfully);
            Console.WriteLine("OK · Skills, artefacts et planification sur profil temporaire.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            if (Path.GetDirectoryName(root) == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                Path.GetFileName(root).StartsWith("cubane-claude-smoke-", StringComparison.Ordinal))
                Directory.Delete(root, true);
        }
    }

    private static T Find<T>(Window window, string name) where T : Button =>
        window.GetLogicalDescendants().OfType<T>().Single(b => Equals(b.Content, name));

    private static void Click(Window window, string name)
    {
        var button = Find<Button>(window, name);
        if (!button.IsEffectivelyEnabled) throw new Exception("Bouton désactivé · " + name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static void Render(Window window, int width, int height, string name)
    {
        window.Width = width; window.Height = height;
        window.Measure(new Size(width, height)); window.Arrange(new Rect(0, 0, width, height));
        Dispatcher.UIThread.RunJobs();
        Directory.CreateDirectory("artifacts");
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        bitmap.Render(window);
        bitmap.Save(Path.Combine("artifacts", "claude-" + name + ".png"), PngBitmapEncoderOptions.Default);
    }

    private static void Until(Func<bool> condition, int seconds = 12)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(seconds)) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Dispatcher.UIThread.RunJobs();
        if (!condition()) throw new TimeoutException();
    }
}
