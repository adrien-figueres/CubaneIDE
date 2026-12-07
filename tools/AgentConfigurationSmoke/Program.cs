using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Cubane.App;
using Cubane.App.Views;
using Cubane.Core.Agents.Configuration;

internal static class Program
{
    // Exécuter uniquement avec Invoke-HiddenDesktop.ps1. Tous les profils sont temporaires.
    [STAThread]
    private static int Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "cubane-agent-config-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", root);
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", Path.Combine(root, "claude-profile"));
        Environment.SetEnvironmentVariable("CODEX_HOME", Path.Combine(root, "codex-profile"));
        Environment.SetEnvironmentVariable("GEMINI_CLI_HOME", Path.Combine(root, "gemini-home"));
        try
        {
            var project = Path.Combine(root, "projet"); Directory.CreateDirectory(project);
            var claude = Path.Combine(project, "CLAUDE.md");
            File.WriteAllText(claude, "# Instructions existantes\n\nPréserver les fichiers.\n");
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            App.ApplyTheme("Dark");
            var blocked = false;
            var window = new AgentConfigurationWindow(project, "claude-code", (_, _) => blocked ? "Tampon modifié : test de protection." : null);
            window.Show();
            var provider = Named<ComboBox>(window, "AgentFileProvider");
            var files = Named<ComboBox>(window, "AgentFileChoice");
            var editor = Named<TextBox>(window, "AgentFileEditor");
            var save = Named<Button>(window, "SaveAgentFile");
            Until(() => editor.IsEnabled && !editor.IsReadOnly);
            Check(editor.Text!.Contains("Instructions existantes"), "Lecture du fichier existant");
            editor.Text = "# Brouillon Claude\n\nConserver les données utilisateur.\n";
            provider.SelectedIndex = 1;
            Until(() => editor.IsEnabled && files.SelectedItem is AgentConfigurationFile { ProviderId: "codex" });
            Check(editor.Text == "", "Fichier absent sans génération automatique");
            provider.SelectedIndex = 0;
            Until(() => editor.IsEnabled && editor.Text!.Contains("Brouillon Claude"));
            Check(File.ReadAllText(claude).Contains("Instructions existantes"), "Changement de sélection sans écriture");

            blocked = true;
            Click(save);
            var dialog = Dialog(window);
            Click(dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK")));
            Until(() => editor.IsEnabled);
            Check(File.ReadAllText(claude).Contains("Instructions existantes"), "Garde de tampon empêche l’écriture");
            blocked = false;
            Click(save);
            dialog = Dialog(window);
            Click(dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Enregistrer")));
            Until(() => editor.IsEnabled && File.ReadAllText(claude).Contains("Brouillon Claude"));
            Check(!save.IsEnabled, "Brouillon enregistré sans modification restante");

            files.SelectedItem = files.ItemsSource!.Cast<AgentConfigurationFile>().Single(f => f.RelativePath == ".claude/settings.json");
            Until(() => editor.IsEnabled && editor.Text == "");
            editor.Text = "{ broken }";
            Pump();
            Check(!save.IsEnabled, "JSON invalide bloque l’enregistrement");
            editor.Text = "{}";
            Pump();
            Check(save.IsEnabled, "JSON valide autorise la demande de confirmation");
            Check(!Directory.Exists(Path.Combine(project, ".claude")), "Pas de création avant enregistrement");
            editor.Text = "";

            provider.SelectedIndex = 1;
            Until(() => editor.IsEnabled && files.SelectedItem is AgentConfigurationFile { ProviderId: "codex" });
            Click(Named<Button>(window, "AgentFileTemplate"));
            Check(editor.Text!.Contains("Compilation et tests"), "Modèle d’instructions");
            Click(save);
            dialog = Dialog(window);
            Click(dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Enregistrer")));
            Until(() => editor.IsEnabled && File.Exists(Path.Combine(project, "AGENTS.md")));

            foreach (var theme in new[] { "Dark", "Light" })
            {
                App.ApplyTheme(theme);
                Render(window, 1040, 820, "agent-files-" + theme);
            }
            Render(window, 640, 540, "agent-files-narrow");
            Check(editor.Bounds.Height > 100, "Éditeur accessible dans une fenêtre étroite");
            Check(save.Bounds.Width > 100, "Commande d’enregistrement visible");
            window.Close();
            TestClaudeDirectory(project);
            Console.WriteLine("OK : fichiers des agents et .claude du projet : création de dossiers, navigation, création et édition confirmées de fichiers, protections, thèmes et fenêtre étroite.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            var resolved = Path.GetFullPath(root);
            var expectedParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            if (Path.GetDirectoryName(resolved) == expectedParent && Path.GetFileName(resolved).StartsWith("cubane-agent-config-smoke-", StringComparison.Ordinal))
            {
                try { Directory.Delete(resolved, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static void TestClaudeDirectory(string project)
    {
        var blocked = true;
        var directory = new ClaudeProjectDirectoryWindow(project, (_, _) => blocked ? "Agent actif : test de protection." : null);
        directory.Show();
        var entries = Named<ListBox>(directory, "ClaudeDirectoryEntries");
        var create = Named<Button>(directory, "CreateClaudeDirectory");
        var root = Path.Combine(project, ".claude");
        Until(() => create.IsEnabled);
        Check(!Directory.Exists(root), "La consultation ne crée pas .claude");
        Click(create);
        var dialog = Dialog(directory);
        Click(dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK")));
        Until(() => create.IsEnabled);
        Check(!Directory.Exists(root), "La garde empêche la création du dossier pendant un tour");
        blocked = false;
        Click(create);
        Until(() => entries.IsEnabled && Directory.Exists(root));
        Click(Named<Button>(directory, "NewClaudeFolder"));
        dialog = Dialog(directory);
        Click(dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK")));
        Until(() => entries.IsEnabled && Directory.Exists(Path.Combine(root, "rules")));
        entries.SelectedItem = entries.ItemsSource!.Cast<ClaudeDirectoryEntry>().Single(e => e.Name == "rules");
        Click(Named<Button>(directory, "OpenClaudeEntry"));
        Until(() => entries.IsEnabled && Named<SelectableTextBlock>(directory, "ClaudeDirectoryPath").Text!.EndsWith("rules"));
        Click(Named<Button>(directory, "NewClaudeFile"));
        dialog = Dialog(directory);
        dialog.GetLogicalDescendants().OfType<TextBox>().Single().Text = "conventions.md";
        Click(dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "OK")));
        Until(() => directory.OwnedWindows.OfType<AgentConfigurationWindow>().Any(w => w.IsVisible));
        var fileWindow = directory.OwnedWindows.OfType<AgentConfigurationWindow>().Single(w => w.IsVisible);
        var editor = Named<TextBox>(fileWindow, "AgentFileEditor");
        Until(() => editor.IsEnabled && !editor.IsReadOnly);
        var filePath = Path.Combine(root, "rules", "conventions.md");
        Check(!File.Exists(filePath), "Un nouveau fichier reste un brouillon avant confirmation");
        Check(!Named<ComboBox>(fileWindow, "AgentFileProvider").IsEnabled, "Le fichier ouvert reste lié au projet choisi");
        editor.Text = "# Règles du projet\n\nPréserver les fichiers utilisateur.\n"; Pump();
        Click(Named<Button>(fileWindow, "SaveAgentFile"));
        dialog = Dialog(fileWindow);
        Click(dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Enregistrer")));
        Until(() => editor.IsEnabled && File.Exists(filePath));
        Render(fileWindow, 1040, 820, "claude-project-rule");
        fileWindow.Close();
        Until(() => entries.IsEnabled && entries.ItemsSource!.Cast<ClaudeDirectoryEntry>().Any(e => e.Name == "conventions.md"));
        entries.SelectedItem = entries.ItemsSource!.Cast<ClaudeDirectoryEntry>().Single();
        Click(Named<Button>(directory, "OpenClaudeEntry"));
        Until(() => directory.OwnedWindows.OfType<AgentConfigurationWindow>().Any(w => w.IsVisible));
        fileWindow = directory.OwnedWindows.OfType<AgentConfigurationWindow>().Single(w => w.IsVisible);
        editor = Named<TextBox>(fileWindow, "AgentFileEditor");
        Until(() => editor.IsEnabled && editor.Text!.Contains("Préserver"));
        editor.Text += "Ne pas supprimer les données.\n"; Pump();
        Click(Named<Button>(fileWindow, "SaveAgentFile"));
        dialog = Dialog(fileWindow);
        Click(dialog.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Enregistrer")));
        Until(() => editor.IsEnabled && File.ReadAllText(filePath).Contains("Ne pas supprimer"));
        fileWindow.Close(); Until(() => entries.IsEnabled);
        Click(Named<Button>(directory, "ClaudeDirectoryUp"));
        Until(() => entries.IsEnabled && Named<SelectableTextBlock>(directory, "ClaudeDirectoryPath").Text == root);
        foreach (var theme in new[] { "Dark", "Light" })
        {
            App.ApplyTheme(theme);
            Render(directory, 900, 650, "claude-project-directory-" + theme);
        }
        Render(directory, 600, 500, "claude-project-directory-narrow");
        Check(entries.Bounds.Height > 100, "Navigation .claude accessible dans une fenêtre étroite");
        directory.Close();
    }

    private static T Named<T>(Window window, string name) where T : Control => window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);
    private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    private static DialogWindow Dialog(Window owner)
    {
        Until(() => owner.OwnedWindows.OfType<DialogWindow>().Any(w => w.IsVisible));
        return owner.OwnedWindows.OfType<DialogWindow>().Single(w => w.IsVisible);
    }
    private static void Render(Window window, int width, int height, string name)
    {
        window.Width = width; window.Height = height;
        window.Measure(new Size(width, height)); window.Arrange(new Rect(0, 0, width, height)); Pump();
        var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        bitmap.Render(window); bitmap.Save(output, PngBitmapEncoderOptions.Default);
    }
    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static void Until(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(15)) { Pump(); Thread.Sleep(10); }
        Pump(); Check(condition(), "Attente de l’opération asynchrone");
    }
    private static void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); }
}
