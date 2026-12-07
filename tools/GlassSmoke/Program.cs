using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cubane.App;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.Core.Appearance;
using Cubane.Core.Agents;
using Cubane.Core.Settings;

internal static class Program
{
    // Exécuter avec Invoke-HiddenDesktop.ps1 ; aucune préférence réelle n'est chargée.
    [STAThread]
    private static int Main()
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-glass-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            Directory.CreateDirectory(config);
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var window = new MainWindow { Width = 1440, Height = 900 };
            var vm = new MainWindowViewModel(new SettingsStore(config), new AppSettings { LanguageServersEnabled = false }, new DialogService(window));
            window.DataContext = vm;
            window.Show();
            var backdrop = window.GetVisualDescendants().OfType<GlassBackdrop>().Single();
            void Layout(int width)
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.Measure(new Size(width, 900));
                window.Arrange(new Rect(0, 0, width, 900));
                Dispatcher.UIThread.RunJobs();
            }
            void Capture(string name, int width)
            {
                Layout(width);
                var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "glass-" + name + ".png");
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                using var bitmap = new RenderTargetBitmap(new PixelSize(width, 900));
                bitmap.Render(window);
                bitmap.Save(output, PngBitmapEncoderOptions.Default);
                Console.WriteLine(output);
            }
            foreach (var theme in ThemeCatalog.All)
            {
                ThemeManager.Apply(theme.Id);
                Layout(1440);
                if (backdrop.IsVisible != (theme.Id == ThemeCatalog.AuroraId))
                    throw new InvalidOperationException("État du décor après changement de thème : " + theme.Id);
                if (theme.Id != ThemeCatalog.AuroraId && window.Background is not SolidColorBrush)
                    throw new InvalidOperationException("Dégradé conservé après changement de thème");
            }
            var themeItem = window.GetLogicalDescendants().OfType<MenuItem>()
                .Single(item => Equals(item.CommandParameter, ThemeCatalog.AuroraId));
            themeItem.Command!.Execute(themeItem.CommandParameter);
            if (vm.Theme != ThemeCatalog.AuroraId || ThemeManager.Active?.Id != ThemeCatalog.AuroraId)
                throw new InvalidOperationException("Sélection du thème depuis le menu");
            vm.IsCodePanelVisible = false;
            Capture("accueil", 1440);
            Capture("compact", 640);

            var record = new AgentSessionRecord { ProviderId = "codex", Title = "Une nouvelle dimension pour vos idées" };
            record.Events.Add(new UserPromptEvent("Créons une interface qui donne envie de développer. Une ambiance lumineuse et immersive, avec une lecture confortable."));
            record.Events.Add(new AssistantTextEvent("## De l’idée à la création\n\nVotre espace est prêt. Les surfaces de verre captent la lumière, les accents cyan guident les actions et le code garde toute sa lisibilité.\n\n- Une palette de nuit aux reflets irisés\n- Des conversations aérées et des commandes accessibles\n- Un espace de travail qui s’adapte à votre écran\n\n```csharp\nvar idée = new Projet(\"Demain\");\nidée.Construire();\n```"));
            record.Events.Add(new TurnCompletedEvent(false, "Terminé", null, 1000, 1, [], null));
            var store = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(config));
            store.SaveAsync(record).GetAwaiter().GetResult();
            vm.Agents.OpenSession(record.Id);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (vm.Agents.Messages.Count < 2 && timer.Elapsed < TimeSpan.FromSeconds(15))
            {
                Dispatcher.UIThread.RunJobs();
                Thread.Sleep(10);
            }
            if (vm.Agents.Messages.Count < 2) throw new InvalidOperationException("Conversation non chargée");
            Capture("conversation", 1440);
            vm.NewUntitledCommand.Execute(null);
            vm.ActiveDocument!.Document.Text = "// Imaginez. Construisez.\nnamespace Aurore;\n\npublic sealed class Projet(string nom)\n{\n    public string Nom { get; } = nom;\n\n    public void Construire()\n    {\n        Console.WriteLine($\"Bonjour {Nom} !\");\n    }\n}\n";
            Capture("code", 1440);
            Capture("code-compact", 640);
            var settingsWindow = new AgentSettingsWindow();
            settingsWindow.DataContext = new AgentSettingsViewModel(new AppSettings(), config, new DialogService(settingsWindow), () => { });
            settingsWindow.Show();
            Dispatcher.UIThread.RunJobs();
            settingsWindow.Measure(new Size(900, 640));
            settingsWindow.Arrange(new Rect(0, 0, 900, 640));
            Dispatcher.UIThread.RunJobs();
            using (var bitmap = new RenderTargetBitmap(new PixelSize(900, 640)))
            {
                bitmap.Render(settingsWindow);
                bitmap.Save(Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "glass-parametres.png"), PngBitmapEncoderOptions.Default);
            }
            settingsWindow.Close();
            ThemeManager.Apply(ThemeCatalog.LightId);
            Capture("retour-clair", 1280);
            window.Close();
            Console.WriteLine("OK : thèmes à chaud, accueil, conversation Markdown, code et formats 1440/640, retour au thème clair.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
