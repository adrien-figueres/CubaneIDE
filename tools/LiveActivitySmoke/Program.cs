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
using Cubane.Core.Agents;
using Cubane.Core.Settings;
using Cubane.Core.Workspace;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-live-smoke-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            Directory.CreateDirectory(config);
            var file = Path.Combine(config, "Connexion.cs"); File.WriteAllText(file, "class Connexion\n{\n}\n");
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var window = new MainWindow { Width = 1280, Height = 900 };
            var vm = new MainWindowViewModel(new SettingsStore(config), new AppSettings(), new DialogService(window));
            var activity = AgentMessageViewModel.StartActivity(DateTimeOffset.Now, config, [config]);
            activity.ApplyCodeActivity(new ToolCallEvent("read", "Read", file, System.Text.Json.JsonSerializer.Serialize(new { file_path = file, offset = 2 })));
            activity.ApplyCodeActivity(new ToolResultEvent("read", "lu", false));
            activity.ApplyCodeActivity(new ToolCallEvent("edit", "Edit", file, System.Text.Json.JsonSerializer.Serialize(new { file_path = file })) { ParentToolUseId = "sous-agent" });
            activity.ApplyCodeActivity(new WorkspaceObservedEvent(file, FileChangeKind.Modified, ["Relecture"]));
            activity.ApplyCodeActivity(new ConcurrentFileEvent(file, ["Relecture"]));
            activity.ApplyCodeActivity(new ToolCallEvent("test", "Bash", "dotnet test password=supersecret", """{"command":"dotnet test"}"""));
            Check(activity.CodeRows.All(r => !r.Title.Contains("supersecret")), "Masquage dans les actions visibles");
            vm.Agents.Messages.Add(activity);
            activity.IsExpanded = true;
            window.DataContext = vm; window.Show(); Pump(window, 1280);
            var open = window.GetLogicalDescendants().OfType<Button>().First(b => b.DataContext is CodeActivityRowViewModel { CanOpen: true } && b.Content?.ToString() == "Code");
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => vm.ActiveDocument?.FilePath == file);
            Check(vm.ActiveDocument!.Document.Text.Contains("Connexion"), "Navigation vers le fichier de l’activité");
            vm.IsCodePanelVisible = false; vm.IsSidePanelVisible = false;
            foreach (var theme in new[] { "Dark", "Light" })
            {
                App.ApplyTheme(theme);
                foreach (var width in new[] { 1100, 640 })
                {
                    window.Width = width; Pump(window, width);
                    var output = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", $"live-code-{theme}-{width}.png");
                    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 900)); bitmap.Render(window); bitmap.Save(output, PngBitmapEncoderOptions.Default);
                }
            }
            for (var i = 0; i < 10; i++) activity.ApplyCodeActivity(new ToolCallEvent("extra" + i, "Bash", "commande " + i, "{}"));
            Check(activity.HasMoreCodeRows && activity.RecentCodeRows.Count == 6, "Détail borné des actions");
            activity.FinishActivity(TurnActivityState.Interrupted, DateTimeOffset.Now);
            Check(activity.CodeRows.All(r => !r.Detail.Contains("En cours selon")), "Aucune action présentée comme active après interruption");
            var unknown = new CodeActivityRowViewModel(new("x", "CLI", new(CodeActionKind.Read, "../externe.cs", "externe"), CodeActionState.Running, DateTimeOffset.Now), config, [config]);
            Check(!unknown.CanOpen, "Pas de navigation automatique hors des dossiers du tour");
            Console.WriteLine("OK : actions CLI/disque distinctes, concurrence, sous-agent, secrets masqués, navigation, liste bornée, interruption et rendus clair/sombre à 1100/640.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Pump(Window window, int width) { Dispatcher.UIThread.RunJobs(); window.Measure(new Size(width, 900)); window.Arrange(new Rect(0, 0, width, 900)); Dispatcher.UIThread.RunJobs(); }
    private static void Until(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(10)) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
        Dispatcher.UIThread.RunJobs(); Check(condition(), "Attente de l’opération");
    }
    private static void Check(bool success, string message) { if (!success) throw new InvalidOperationException(message); }
}
