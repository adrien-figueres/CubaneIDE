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
using Cubane.Core.Design;
using Cubane.Core.Settings;

internal static class Program
{
    // À exécuter uniquement sur le bureau invisible, jamais sur le bureau utilisateur.
    [STAThread]
    private static int Main()
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-toolbox-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var window = new MainWindow { Width = 1280, Height = 800 };
            var vm = new MainWindowViewModel(new SettingsStore(config), new AppSettings(), new DialogService(window));
            window.DataContext = vm;
            vm.IsCodePanelVisible = true;
            vm.IsCodeExpanded = true;
            vm.IsToolboxVisible = true;
            window.Show();
            foreach (var technology in Enum.GetValues<UiTechnology>())
            {
                vm.Toolbox.Create(technology);
                Check(vm.Toolbox.CanEdit, "Création " + technology);
                var doc = vm.ActiveDocument!;
                var before = doc.Document.Text;
                vm.Toolbox.Update(true, [new(UiComponentKind.Button, "Écran de test", 240, 56)]);
                Check(doc.IsDirty && doc.Document.Text != before, "Modification du tampon");
                doc.Document.UndoStack.Undo();
                vm.Toolbox.Attach(doc);
                Check(doc.Document.Text == before && vm.Toolbox.CanEdit, "Annulation visuelle");
            }
            Dispatcher.UIThread.RunJobs();
            var toolbox = window.FindControl<ToolboxView>("ToolboxPanel")!;
            var detach = toolbox.GetLogicalDescendants().OfType<Button>().Single(b => b.Content?.ToString() == "Détacher l’aperçu");
            detach.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Check(window.OwnedWindows.Count == 1, "Aperçu détaché");
            window.OwnedWindows[0].Close();
            Dispatcher.UIThread.RunJobs();
            Check(window.OwnedWindows.Count == 0, "Aperçu rattaché");
            window.Measure(new Size(1280, 800));
            window.Arrange(new Rect(0, 0, 1280, 800));
            var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "toolbox-smoke.png");
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            using (var bitmap = new RenderTargetBitmap(new PixelSize(1280, 800)))
            {
                bitmap.Render(window);
                bitmap.Save(output, PngBitmapEncoderOptions.Default);
            }
            vm.ActiveDocument!.Document.Insert(0, "<!-- modification personnalisée -->");
            vm.Toolbox.Attach(vm.ActiveDocument);
            var custom = vm.ActiveDocument.Document.Text;
            vm.Toolbox.Update(false, []);
            Check(!vm.Toolbox.CanEdit && vm.ActiveDocument.Document.Text == custom, "Protection du code personnalisé");
            Console.WriteLine("OK : création des cinq formats, édition, annulation, détachement, rattachement, rendu et protection du code.");
            Console.WriteLine(output);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
