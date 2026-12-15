using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Cubane.App;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.Core.Projects;
using Cubane.Core.Settings;

internal static class Program
{
    // Exécuter uniquement avec Invoke-HiddenDesktop.ps1.
    [STAThread]
    private static int Main()
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-layout-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            App.ApplyTheme("Dark");
            var window = new MainWindow { Width = 1440, Height = 900 };
            var vm = new MainWindowViewModel(new SettingsStore(config), new AppSettings(), new DialogService(window));
            window.DataContext = vm;
            window.Show();
            vm.NewUntitledCommand.Execute(null);
            vm.ActiveDocument!.Document.Text = "package com.example.cubane\n\nclass MainActivity {\n    fun onCreate() {\n        println(\"Bonjour Cubane\")\n    }\n}\n";
            var main = window.FindControl<Grid>("MainGrid")!;
            var editor = window.FindControl<Grid>("EditorGrid")!;
            var agents = window.FindControl<Grid>("RightPanel")!;
            void Layout(double width)
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.Measure(new Size(width, 900));
                window.Arrange(new Rect(0, 0, width, 900));
                Dispatcher.UIThread.RunJobs();
            }
            foreach (var width in new[] { 1440d, 1280d, 760d, 640d })
            {
                vm.IsCodePanelVisible = true;
                vm.IsCodeExpanded = false;
                Layout(width);
                Check(Grid.GetColumn(editor) == 5 && Grid.GetColumn(agents) == 3, "Conversation à gauche, code à droite");
                Check(editor.Bounds.Width >= agents.Bounds.Width * 1.49, $"Priorité au code à {width} : {editor.Bounds.Width}/{agents.Bounds.Width}");
                Check(editor.Bounds.Width > 150 && agents.Bounds.Width > 90, "Panneaux visibles");
                vm.IsCodeExpanded = true;
                Layout(width);
                Check(!agents.IsVisible && main.ColumnDefinitions[5].ActualWidth == 0, "Code agrandi");
                vm.IsCodeExpanded = false;
                vm.IsCodePanelVisible = false;
                Layout(width);
                Check(agents.IsVisible && Grid.GetColumn(agents) == 3 && !editor.IsVisible, "Conversation seule");
                vm.NewUntitledCommand.Execute(null);
                Layout(width);
                Check(editor.IsVisible && agents.IsVisible && Grid.GetColumn(agents) == 3, "Ouverture de code en partage");
            }
            var project = Path.Combine(config, "project");
            Directory.CreateDirectory(Path.Combine(project, "app", "src", "main", "java", "com", "example"));
            File.WriteAllText(Path.Combine(project, "app", "build.gradle.kts"), "");
            var root = new FileNodeViewModel(AndroidProjectTree.Root(project), null) { IsExpanded = true };
            Wait(root.LoadAsync());
            var module = root.Children.Single(n => n.Name == "app");
            module.IsExpanded = true;
            Wait(module.LoadAsync());
            var sources = module.Children.Single();
            sources.IsExpanded = true;
            Wait(sources.LoadAsync());
            Check(!sources.CanMutate && !sources.CanCreate, "Groupes virtuels protégés");
            root.Refresh();
            Wait(root.LoadAsync());
            Check(ReferenceEquals(module, root.Children.Single(n => n.Name == "app")) && sources.IsExpanded, "Dépliage conservé");
            vm.HasAndroidExplorer = true;
            vm.SideView = MainWindowViewModel.ExplorerView;
            vm.RootFolder = project;
            vm.RootNodes.Add(root);
            vm.ActiveDocument!.Document.Text = "package com.example.cubane\n\nclass MainActivity {\n    fun onCreate() {\n        println(\"Bonjour Cubane\")\n    }\n}\n";
            Layout(1440);
            var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "layout-smoke.png");
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            using (var bitmap = new RenderTargetBitmap(new PixelSize(1440, 900)))
            {
                bitmap.Render(window);
                bitmap.Save(output, PngBitmapEncoderOptions.Default);
            }
            Console.WriteLine("OK : conversation à gauche, code majoritaire à droite, largeurs 1440/1280/760/640, transitions, groupes protégés et actualisation.");
            Console.WriteLine(output);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Wait(Task task)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(15))
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        if (!task.IsCompleted) throw new TimeoutException("Chargement de l’explorateur");
        task.GetAwaiter().GetResult();
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
