using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
    // Exécuter uniquement sur le bureau Windows invisible, avec des données temporaires.
    [STAThread]
    private static int Main()
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-changes-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            Directory.CreateDirectory(config);
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            App.ApplyTheme("Dark");
            var window = new MainWindow { Width = 1280, Height = 800 };
            var vm = new MainWindowViewModel(new SettingsStore(config), new AppSettings(), new DialogService(window));
            var project = Path.Combine(config, "projet");
            Directory.CreateDirectory(project);
            Directory.CreateDirectory(Path.Combine(project, "src", "Services"));
            Directory.CreateDirectory(Path.Combine(project, "tests"));
            var path = Path.Combine(project, "src", "Connexion.cs");
            File.WriteAllText(path, "class Connexion\n{\n    bool Valider()\n    {\n        return false;\n    }\n}\n");
            File.WriteAllText(Path.Combine(project, "src", "Services", "Ancien.cs"), "ancien\n");
            var before = ProjectSnapshot.Capture(project, captureContent: true);
            File.WriteAllText(path, "class Connexion\n{\n    bool Valider()\n    {\n        return true;\n    }\n}\n");
            File.Delete(Path.Combine(project, "src", "Services", "Ancien.cs"));
            File.WriteAllText(Path.Combine(project, "tests", "Tests.cs"), "// Nouveau test\nAssert.True(connexion.Valider());\n");
            var changes = new FilesChangedEvent(ProjectSnapshot.Diff(before, ProjectSnapshot.Capture(project, captureContent: true)), false, ["Relecture"]);
            vm.Agents.Messages.Add(AgentMessageViewModel.From(changes, "Simulation")!);
            window.DataContext = vm;
            window.Show();
            window.Measure(new Size(1280, 800)); window.Arrange(new Rect(0, 0, 1280, 800)); Pump();
            var button = window.GetLogicalDescendants().OfType<Button>().Distinct().Single(b => b.Content?.ToString() == "Voir les modifications…");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var review = window.OwnedWindows.OfType<ChangesWindow>().Single();
            var files = review.GetLogicalDescendants().OfType<TreeView>().Distinct().Single(b => b.Name == "ChangedFiles");
            Check(TreeLeaves(files).Count() == 3 && files.ItemCount == 2, "Arborescence des trois fichiers sous src et tests");
            var filter = review.GetLogicalDescendants().OfType<TextBox>().Single(b => b.Name == "ChangedFileFilter");
            filter.Text = "introuvable"; Pump();
            Check(!TreeLeaves(files).Any(), "Recherche sans résultat");
            Check(review.GetLogicalDescendants().OfType<ListBox>().Distinct().Single(b => b.Name == "ComparisonLines").ItemCount == 0, "Aucune ancienne comparaison affichée après filtrage vide");
            filter.Text = "Connexion"; Pump();
            Check(TreeLeaves(files).Single().File!.RelativePath.EndsWith("Connexion.cs"), "Recherche avec ancêtres conservés");
            filter.Text = ""; Pump();
            var kind = review.GetLogicalDescendants().OfType<ComboBox>().Single(b => b.Name == "ChangedFileKind");
            kind.SelectedIndex = 2; Pump(); Check(TreeLeaves(files).Single().File!.Kind == FileChangeKind.Created, "Filtre des fichiers créés");
            kind.SelectedIndex = 0; Pump();
            files.SelectedItem = files.ItemsSource!.Cast<ChangeFileTree>().First(); Pump();
            Check(review.GetLogicalDescendants().OfType<ListBox>().Distinct().Single(b => b.Name == "ComparisonLines").ItemCount == 0, "Un dossier ne présente pas les différences du fichier précédent");
            files.SelectedItem = TreeLeaves(files).Single(c => c.File!.Kind == FileChangeKind.Modified); Pump();
            var lines = review.GetLogicalDescendants().OfType<ListBox>().Distinct().Single(b => b.Name == "ComparisonLines");
            var added = lines.ItemsSource!.Cast<ComparisonLine>().Single(l => l.Kind == ComparisonLineKind.Added);
            Check(added.AfterLine == 5, "Numéro de ligne après modification");
            lines.SelectedItem = added;
            var open = review.GetLogicalDescendants().OfType<Button>().Distinct().Single(b => b.Content?.ToString() == "Ouvrir la ligne dans le code");
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => vm.ActiveDocument?.FilePath == path);
            Check(vm.ActiveDocument!.CaretLine == 5 || vm.ActiveDocument.CaretOffset > 0, "Navigation dans l’éditeur");
            File.AppendAllText(path, "// modification ultérieure\n");
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => review.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("a changé depuis ce tour") == true));
            var tabs = review.GetLogicalDescendants().OfType<TabControl>().Single();
            tabs.SelectedIndex = 1; Pump();
            var oldEditor = review.GetLogicalDescendants().OfType<AvaloniaEdit.TextEditor>().First(e => e.Text.Contains("return false"));
            Check(oldEditor.IsReadOnly, "État avant conservé en lecture seule");
            tabs.SelectedIndex = 0;
            File.WriteAllText(path, changes.Changes.Single(c => c.Kind == FileChangeKind.Modified).AfterText);
            vm.ActiveDocument!.Document.Insert(0, "// brouillon\n");
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => review.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("tampon non enregistré") == true));
            Check(vm.ActiveDocument.Document.Text.StartsWith("// brouillon"), "Protection du tampon non enregistré");
            foreach (var theme in new[] { "Dark", "Light" })
            {
                App.ApplyTheme(theme);
                foreach (var width in new[] { 1100, 640 })
                {
                    review.Width = width; Pump();
                    review.Measure(new Size(width, 760)); review.Arrange(new Rect(0, 0, width, 760));
                    var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", $"changes-{theme}-{width}.png");
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 760));
                    bitmap.Render(review); bitmap.Save(output, PngBitmapEncoderOptions.Default);
                }
            }
            var mode = review.GetLogicalDescendants().OfType<ComboBox>().Distinct().Single(c => c.Name == "DiffViewMode");
            mode.SelectedIndex = 1; Pump();
            var side = review.GetLogicalDescendants().OfType<ListBox>().Distinct().Single(c => c.Name == "SideBySideLines");
            Check(side.IsVisible && !lines.IsVisible, "Mode côte à côte");
            Check(side.ItemCount < lines.ItemCount, "Les suppressions et ajouts sont alignés sur une ligne");
            side.SelectedIndex = 4;
            mode.SelectedIndex = 0;
            var diffView = review.GetLogicalDescendants().OfType<CodeDiffView>().Distinct().Single();
            var sampleBefore = string.Join("\n", Enumerable.Range(1, 25).Select(n => $"    var valeur{n} = {n};")) + "\n";
            var sampleAfter = sampleBefore.Replace("valeur3 = 3", "valeur3 = 30").Replace("valeur22 = 22", "valeur22 = 220");
            diffView.SetComparison(LineComparison.Compare(sampleBefore, sampleAfter)); Pump();
            var next = review.GetLogicalDescendants().OfType<Button>().Distinct().Single(b => b.Name == "NextDiffBlock");
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(diffView.SelectedLine?.BeforeLine == 22, "Navigation au deuxième bloc");
            var context = review.GetLogicalDescendants().OfType<CheckBox>().Distinct().Single(c => c.Name == "DiffFullContext");
            context.IsChecked = true; Pump(); Check(lines.ItemCount == 27, "Contexte complet sans lignes perdues");
            review.GetLogicalDescendants().OfType<Button>().Distinct().Single(b => b.Name == "IncreaseDiffFont").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            foreach (var theme in new[] { "Dark", "Light" })
            {
                App.ApplyTheme(theme);
                foreach (var width in new[] { 1280, 640 })
                {
                    review.Width = width; review.Height = 840; Pump(); review.Measure(new Size(width, 840)); review.Arrange(new Rect(0, 0, width, 840));
                    foreach (var viewMode in new[] { 0, 1 })
                    {
                        mode.SelectedIndex = viewMode; Pump();
                        using var bitmap = new RenderTargetBitmap(new PixelSize(width, 840)); bitmap.Render(review);
                        bitmap.Save(Path.Combine(Directory.GetCurrentDirectory(), "artifacts", $"diff-review-{theme}-{width}-{viewMode}.png"), PngBitmapEncoderOptions.Default);
                    }
                }
            }
            mode.SelectedIndex = 0;
            diffView.SetPatch("diff --git a/a b/a\n--- a/a\n+++ b/a\n@@ -40,2 +50,2 @@\n ligne\n-ancien\n+nouveau\n\\ No newline at end of file\n"); Pump();
            Check(lines.ItemsSource!.Cast<ComparisonLine>().Any(l => l.Kind == ComparisonLineKind.Added && l.AfterLine == 51 && l.Text == "nouveau"), "Diff Git : positions et saut final");
            diffView.SetPatch("Fichier non suivi :\na\nb\n"); Pump();
            Check(lines.ItemsSource!.Cast<ComparisonLine>().Count(l => l.Kind == ComparisonLineKind.Added) == 2, "Fichier Git non suivi");
            diffView.SetComparison(LineComparison.Compare("\t" + new string('a', 1000), "\t" + new string('b', 1000))); Pump();
            Check(lines.ItemCount == 2, "Longues lignes et tabulations sans perte");
            files.SelectedItem = TreeLeaves(files).Single(c => c.File!.Kind == FileChangeKind.Deleted); Pump();
            Check(!open.IsEnabled, "Pas d’ouverture d’un fichier supprimé");
            files.SelectedItem = TreeLeaves(files).Single(c => c.File!.Kind == FileChangeKind.Created); Pump();
            Check(lines.ItemsSource!.Cast<ComparisonLine>().All(l => l.Kind == ComparisonLineKind.Added), "Lignes du fichier créé");
            Console.WriteLine("OK : accès depuis le fil, liste, différences, états avant/après, navigation, fichier changé, création, suppression et rendus sombre/clair à 1100/640.");
            review.Close();
            RestorationScenario(window, config, project);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Pump() => Dispatcher.UIThread.RunJobs();
    private static IEnumerable<ChangeFileTree> TreeLeaves(TreeView tree)
    {
        IEnumerable<ChangeFileTree> Walk(IEnumerable<ChangeFileTree> nodes) => nodes.SelectMany(n => n.IsDirectory ? Walk(n.Children) : new[] { n });
        return Walk(tree.ItemsSource!.Cast<ChangeFileTree>());
    }
    private static void RestorationScenario(Window owner, string config, string project)
    {
        var path = Path.Combine(project, "Restaurer.cs");
        var oldText = "début\navant\nfin\n";
        var newText = "début\naprès\nfin\n";
        File.WriteAllText(path, newText);
        var store = new ChangeRestoreStore(Path.Combine(config, "points"));
        string? id = null;
        var capture = store.CaptureAsync("smoke", project, path, System.Text.Encoding.UTF8.GetBytes(oldText), System.Text.Encoding.UTF8.GetBytes(newText));
        Until(() => capture.IsCompleted); id = capture.GetAwaiter().GetResult();
        var file = new FileChange("Restaurer.cs", FileChangeKind.Modified) { FullPath = path, BeforeText = oldText, AfterText = newText, RestorePointId = id };
        var blocked = false;
        var review = new ChangesWindow(new FilesChangedEvent([file], false, []), project, null, store,
            _ => blocked ? "Un tampon non enregistré est ouvert pour ce fichier." : null);
        review.Show(owner); Pump();
        Button ButtonNamed(Window window, string name) => window.GetLogicalDescendants().OfType<Button>().Distinct().Single(b => b.Name == name);
        void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
        Click(ButtonNamed(review, "RestoreFile"));
        Until(() => review.OwnedWindows.OfType<RestorePreviewWindow>().Any());
        var preview = review.OwnedWindows.OfType<RestorePreviewWindow>().Single();
        Check(File.ReadAllText(path) == newText, "Prévisualiser ne modifie pas le fichier");
        Click(ButtonNamed(preview, "CancelRestoration"));
        Check(File.ReadAllText(path) == newText, "Annulation sans écriture");
        Until(() => ButtonNamed(review, "RestoreFile").IsEnabled);
        blocked = true; Click(ButtonNamed(review, "RestoreFile"));
        Check(!review.OwnedWindows.OfType<RestorePreviewWindow>().Any() && File.ReadAllText(path) == newText, "Garde du tampon avant prévisualisation");
        blocked = false; Click(ButtonNamed(review, "RestoreBlock"));
        Until(() => review.OwnedWindows.OfType<RestorePreviewWindow>().Any());
        preview = review.OwnedWindows.OfType<RestorePreviewWindow>().Single();
        Click(ButtonNamed(preview, "ConfirmRestoration"));
        Until(() => File.ReadAllText(path) == oldText && ButtonNamed(review, "RestoreFile").IsEnabled);
        Check(ButtonNamed(review, "UndoRestoration").IsEnabled, "Copie de secours accessible");
        Click(ButtonNamed(review, "UndoRestoration"));
        Until(() => review.OwnedWindows.OfType<DialogWindow>().Any());
        var choose = review.OwnedWindows.OfType<DialogWindow>().Single();
        Click(choose.GetLogicalDescendants().OfType<Button>().Distinct().Single(b => b.Content?.ToString() == "Prévisualiser"));
        Until(() => review.OwnedWindows.OfType<RestorePreviewWindow>().Any());
        Click(ButtonNamed(review.OwnedWindows.OfType<RestorePreviewWindow>().Single(), "ConfirmRestoration"));
        Until(() => File.ReadAllText(path) == newText && ButtonNamed(review, "KeepChanges").IsEnabled);
        Click(ButtonNamed(review, "KeepChanges"));
        Until(() => review.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Modifications relues et conservées") == true));
        Check(store.Load(id).KeptAt is not null, "Décision enregistrée après fin de l’écriture");
        foreach (var theme in new[] { "Dark", "Light" })
        {
            App.ApplyTheme(theme);
            foreach (var width in new[] { 1100, 640 })
            {
                review.Width = width; Pump(); review.Measure(new Size(width, 760)); review.Arrange(new Rect(0, 0, width, 760));
                var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", $"restoration-{theme}-{width}.png");
                using var bitmap = new RenderTargetBitmap(new PixelSize(width, 760)); bitmap.Render(review); bitmap.Save(output, PngBitmapEncoderOptions.Default);
            }
        }
        review.Close();
        Console.WriteLine("OK : prévisualisation sans écriture, annulation, garde du brouillon, restauration de bloc, annulation du retour arrière, décision conservée et rendus.");
    }
    private static void Until(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(10)) { Pump(); Thread.Sleep(10); }
        Pump(); Check(condition(), "Attente de l’opération asynchrone");
    }
    private static void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); }
}
