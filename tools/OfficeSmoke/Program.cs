using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cubane.App;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.App.Views.Office;
using Cubane.Core.Agents;
using Cubane.Core.Appearance;
using Cubane.Core.Office;
using Cubane.Core.Settings;

// Bureau des agents : profil temporaire, conversations de test, rendu OpenGL réel et captures dans artifacts/bureau-*.png.
internal static class Program
{
    private static int _failures;

    [STAThread]
    static int Main(string[] args)
    {
        var config = Path.Combine(Path.GetTempPath(), "cubane-office-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            var history = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(config));
            var folders = new List<string>();
            var titles = new[]
            {
                ("Boutique", new[] { "Corriger le calcul de la TVA sur les paniers mixtes", "Ajouter le paiement en trois fois", "Relire les tests du panier", "Mettre à jour les traductions", "Migration vers la nouvelle API" }),
                ("Cubane", ["Simplifier la navigation des conversations", "Vérifier la restauration des fichiers", "Rédiger les notes de version"]),
                ("Application mobile", ["Écran de connexion", "Notifications", "Mode hors ligne", "Refonte des icônes", "Suivi des erreurs", "Page de profil", "Accessibilité"]),
                ("Site vitrine", ["Page d'accueil"]),
                ("Outils internes", ["Export comptable mensuel", "Script de sauvegarde"]),
            };
            var n = 0;
            foreach (var (name, conversations) in titles)
            {
                var folder = Path.Combine(config, "projets", name);
                Directory.CreateDirectory(folder);
                folders.Add(folder);
                foreach (var title in conversations)
                {
                    var time = DateTimeOffset.Now.AddHours(-3 - n * 5);
                    var finished = n % 4 == 1;
                    var record = new AgentSessionRecord
                    {
                        Id = $"s{n}", Title = title, ProviderId = n % 3 == 1 ? "codex" : "claude-code", WorkingDirectory = folder, Created = time, Updated = time,
                        Events = finished ? [new UserPromptEvent("Demande de test.") { Time = time }, new AssistantTextEvent("Terminé.") { Time = time }, new TurnCompletedEvent(false, "Terminé.", null, 1000, 1, [], null) { Time = time }]
                            : [new UserPromptEvent("Demande de test.") { Time = time }],
                    };
                    history.SaveAsync(record, touch: false).GetAwaiter().GetResult();
                    n++;
                }
            }
            AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().SetupWithoutStarting();
            var settings = new AppSettings { TerminalVisible = false, RecentFolders = folders, Theme = ThemeCatalog.DarkId };
            App.ApplyTheme(ThemeCatalog.DarkId);
            var window = new MainWindow { Width = 1440, Height = 900 };
            var vm = new MainWindowViewModel(new SettingsStore(config), settings, new DialogService(window));
            window.DataContext = vm;
            window.Show();
            vm.RefreshProjects();
            Until(() => vm.Projects.Sum(p => p.Sessions.Count) == n);
            Pump(1500);
            var unread = vm.Projects.SelectMany(p => p.Sessions).Count(s => s.IsUnread);

            // Tours en cours simulés dans le suivi, sans lancer de CLI.
            AgentRosterViewModel.Source Running(string id, string title, string provider, string color, string todo, string[] actions, int helpers) =>
                new(id, title, "", provider, color, true, new AgentWorkSnapshot(
                    [.. Enumerable.Range(0, helpers).Select(i => new AgentWorkItem($"h{i}", AgentWorkKind.SubAgent, i == 0 ? "Explorer le module de paiement" : "Écrire les tests", null, AgentWorkState.Running, Actions: 3, LastAction: "Read · src/Paiement.cs"))],
                    [], [new AgentWorkItem("t", AgentWorkKind.Todo, todo, null, AgentWorkState.Running)]) { TurnRunning = true }, "Corrige l'arrondi de la TVA quand un panier contient plusieurs taux, et ajoute les tests qui manquent.", actions);
            vm.Agents.Roster.Update([
                Running("s0", "Corriger le calcul de la TVA sur les paniers mixtes", "Claude Code", "#D97757", "Ajouter les tests des paniers mixtes",
                    ["Read · src/Panier/Tva.cs", "Grep · CalculerTva", "Edit · src/Panier/Tva.cs", "Read · tests/TvaTests.cs", "Edit · tests/TvaTests.cs", "Bash · dotnet test"], 2),
                Running("s6", "Vérifier la restauration des fichiers", "Claude Code", "#D97757", "Comparer les copies", ["Read · ChangeRestoreStore.cs"], 0),
                Running("s10", "Mode hors ligne", "Codex", "#10A37F", "Mettre en cache", ["Edit · Cache.kt", "Bash · gradlew test"], 1)]);

            vm.ShowSideViewCommand.Execute("office");
            var view = Wait(() => window.GetVisualDescendants().OfType<OfficeView>().FirstOrDefault())!;
            var scene = (Control)typeof(OfficeView).GetProperty("Renderer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
            object? Read(string name) => scene.GetType().GetProperty(name)!.GetValue(scene);
            Until(() => Read("IsReady") is true || Read("Error") is not null);
            Check(Read("IsReady") is true, "Rendu OpenGL : " + (Read("Error") ?? "prêt"));
            var camera = (OfficeNavigator)Read("Camera")!;
            var office = vm.Office;
            Check(office.Plan.Rooms.Count == 5, $"Une pièce par projet ({office.Plan.Rooms.Count})");
            Check(office.Workers.Count == n, $"Une personne par conversation ({office.Workers.Count}/{n})");
            Check(office.Workers.Values.Count(w => w.IsWorking) == 3 && office.Workers.Values.Count(w => w.IsWaiting) >= 1, $"États réels : {office.Summary} (non lues {unread})");
            var host = window.FindControl<Border>("OfficeHost")!;
            Check(!window.FindControl<Panel>("RightPanel")?.IsVisible ?? true, "Conversation masquée pendant la visite");

            void Capture(string name)
            {
                Pump(1100);
                (int W, int H, byte[] Rgba)? image = null;
                scene.GetType().GetProperty("CaptureNext")!.SetValue(scene, new Action<int, int, byte[]>((w, h, p) => image = (w, h, p)));
                scene.GetType().GetMethod("Redraw")!.Invoke(scene, [true]);
                Until(() => image is not null);
                var (width, height, pixels) = image!.Value;
                var flipped = new byte[pixels.Length];
                for (var y = 0; y < height; y++) Array.Copy(pixels, y * width * 4, flipped, (height - 1 - y) * width * 4, width * 4);
                var pin = GCHandle.Alloc(flipped, GCHandleType.Pinned);
                using var gl = new Bitmap(PixelFormat.Rgba8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(width, height), new Vector(96, 96), width * 4);
                pin.Free();
                var size = new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height);
                using var full = new RenderTargetBitmap(size);
                full.Render(window);
                using var over = new RenderTargetBitmap(new PixelSize((int)view.Bounds.Width, (int)view.Bounds.Height));
                over.Render(view);
                using var result = new RenderTargetBitmap(size);
                using (var dc = result.CreateDrawingContext())
                {
                    var area = new Rect(view.TranslatePoint(default, window)!.Value, view.Bounds.Size);
                    dc.DrawImage(full, new Rect(full.Size));
                    dc.DrawImage(gl, area);
                    dc.DrawImage(over, area);
                }
                Directory.CreateDirectory("artifacts");
                result.Save($"artifacts/bureau-{name}.png", PngBitmapEncoderOptions.Default);
                Console.WriteLine($"  capture bureau-{name}.png ({width}×{height})");
            }

            void Press(PhysicalKey physical, Key key, int hold = 60)
            {
                view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, PhysicalKey = physical });
                Pump(hold);
                view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, PhysicalKey = physical });
            }

            Capture("ensemble-sombre");
            office.Select("s0");
            Press(PhysicalKey.V, Key.V);
            Pump(1000);
            Check(camera.Mode == OfficeViewMode.Walk && camera.Eye.Y < 1.7f, "Passage à pied au clavier");
            office.VisitCommand.Execute(null);
            Capture("poste");
            office.CloseCardCommand.Execute(null);
            camera.Enter(office.Plan, 1.4f);
            Capture("hall");
            var before = camera.Position;
            Press(PhysicalKey.W, Key.Z, 2200);
            Check(System.Numerics.Vector2.Distance(before, camera.Position) > 3, $"Marche avant : {System.Numerics.Vector2.Distance(before, camera.Position):0.0} m");
            Capture("couloir");
            office.Select("s10");
            office.VisitCommand.Execute(null);
            Capture("poste-codex");
            var waiting = office.Workers.Values.First(w => w.IsWaiting);
            office.Select(waiting.Id);
            office.VisitCommand.Execute(null);
            Pump(900);
            camera.Look(-2.6f, -0.15f);
            office.CloseCardCommand.Execute(null);
            Capture("a-lire");
            Press(PhysicalKey.N, Key.N);
            Check(office.Selected?.IsWorking == true, "Agent suivant : commence par ceux qui travaillent");

            Press(PhysicalKey.V, Key.V);
            Pump(900);
            office.VisitCommand.Execute(null);
            Capture("proche");

            App.ApplyTheme(ThemeCatalog.LightId);
            office.CloseCardCommand.Execute(null);
            camera.Fit(office.Plan, (float)(view.Bounds.Width / view.Bounds.Height));
            Capture("ensemble-clair");
            Press(PhysicalKey.V, Key.V);
            Pump(900);
            office.Select("s0");
            office.VisitCommand.Execute(null);
            Capture("poste-clair");

            window.Width = 700; window.Height = 560;
            Pump(300);
            Capture("etroit");
            IncognitoMode.Current.IsEnabled = true;
            Pump(700);
            Check(office.Workers["s0"].Title != "Corriger le calcul de la TVA sur les paniers mixtes" && office.Workers["s0"].Task is null, "Incognito : noms et consignes masqués");
            IncognitoMode.Current.IsEnabled = false;
            window.Width = 1440; window.Height = 900;

            // Coût d'une image avec la scène complète.
            var frames = 0;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 2000)
            {
                var done = false;
                scene.GetType().GetProperty("CaptureNext")!.SetValue(scene, new Action<int, int, byte[]>((_, _, _) => done = true));
                scene.GetType().GetMethod("Redraw")!.Invoke(scene, [true]);
                Until(() => done);
                frames++;
            }
            Console.WriteLine($"  {frames / watch.Elapsed.TotalSeconds:0} images/s avec relecture des pixels");

            office.Select("s0");
            office.OpenCommand.Execute(null);
            Until(() => vm.IsAgentsView && vm.Agents.CurrentSession?.Record.Id == "s0");
            Check(host.Child is null, "Conversation ouverte et scène libérée");
            vm.ShowSideViewCommand.Execute("office");
            view = Wait(() => window.GetVisualDescendants().OfType<OfficeView>().FirstOrDefault())!;
            scene = (Control)typeof(OfficeView).GetProperty("Renderer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
            Until(() => Read("IsReady") is true);
            Check(Read("Error") is null, "Réouverture du bureau");
            vm.ShowSideViewCommand.Execute("office");
            Check(vm.IsAgentsView, "Second clic : retour à la conversation");
        }
        catch (Exception e) { Console.WriteLine("ÉCHEC " + e); _failures++; }
        finally { try { Directory.Delete(config, true); } catch (IOException) { } }
        Console.WriteLine(_failures == 0 ? "Tout est conforme." : $"{_failures} échec(s).");
        return _failures;
    }

    static void Check(bool ok, string what) { Console.WriteLine((ok ? "OK    " : "ÉCHEC ") + what); if (!ok) _failures++; }
    static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        DispatcherTimer.RunOnce(() => frame.Continue = false, TimeSpan.FromMilliseconds(milliseconds));
        Dispatcher.UIThread.PushFrame(frame);
    }
    static void Until(Func<bool> ready)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!ready())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException("Attente dépassée.");
            Pump(5);
        }
    }
    static T Wait<T>(Func<T> read) { Until(() => read() is not null); return read(); }
}
