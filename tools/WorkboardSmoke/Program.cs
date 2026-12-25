using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.LogicalTree;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cubane.App;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.Core.Agents;
using Cubane.Core.Appearance;
using Cubane.Core.Settings;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // Le scénario se relance comme fournisseur local, sans compte ni service externe.
        if (args.Contains("--output-format") && args.Contains("stream-json"))
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Console.In.ReadToEnd();
            using var settings = System.Text.Json.JsonDocument.Parse(args[Array.IndexOf(args, "--settings") + 1]);
            var url = settings.RootElement.GetProperty("hooks").GetProperty("SubagentStop")[0].GetProperty("hooks")[0].GetProperty("url").GetString();
            Console.WriteLine("""{"type":"system","subtype":"task_started","task_id":"agent1","tool_use_id":"live"}""");
            Console.WriteLine("""{"type":"assistant","message":{"content":[{"type":"tool_use","name":"Agent","id":"live","input":{"description":"Contrôle en direct","prompt":"Lire le projet"}}]}}""");
            Console.WriteLine("""{"type":"stream_event","parent_tool_use_id":"live","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"Projet"}}}""");
            Console.Out.Flush();
            if (!SpinWait.SpinUntil(() => File.Exists("continue.signal"), TimeSpan.FromSeconds(15))) return 1;
            Console.WriteLine("""{"type":"stream_event","parent_tool_use_id":"live","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":" ouvert"}}}""");
            Console.Out.Flush();
            if (!SpinWait.SpinUntil(() => File.Exists("finish.signal"), TimeSpan.FromSeconds(15))) return 1;
            Console.WriteLine("""{"type":"assistant","parent_tool_use_id":"live","message":{"content":[{"type":"text","text":"Projet ouvert."}]}}""");
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
            using var response = client.PostAsync(url, new StringContent("""{"hook_event_name":"SubagentStop","agent_id":"agent1"}""")).GetAwaiter().GetResult();
            using var output = System.Text.Json.JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            if (!output.RootElement.GetProperty("hookSpecificOutput").GetProperty("additionalContext").GetString()!.Contains("Vérifie aussi les tests")) return 2;
            Console.WriteLine("""{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"live","content":"Projet ouvert."}]}}""");
            Console.WriteLine("""{"type":"result","subtype":"success","result":"Fin","is_error":false}""");
            return 0;
        }
        var config = Path.Combine(Path.GetTempPath(), "cubane-sidebar-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", config);
        try
        {
            var project = Path.Combine(config, "Cubane"); Directory.CreateDirectory(project);
            var history = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(config));
            var sections = new ConversationSectionStore(ConversationSectionStore.DefaultPath(config));
            var section = sections.Create(project, "Interface");
            var other = sections.Create(project, "Vérifications");
            var detail = sections.Create(project, "Détails", section.Id);
            bool measure = args.Contains("measure");
            var now = DateTimeOffset.Now.AddHours(-2);
            foreach (var (id, title) in new[] { ("review", "Simplifier la navigation des conversations"), ("tests", "Vérifier la restauration des fichiers"), ("docs", "Mettre à jour les consignes du projet") })
            {
                var record = new AgentSessionRecord { Id = id, Title = title, ProviderId = "claude-code", WorkingDirectory = project, Updated = now,
                    Events = [new UserPromptEvent("Rendre les conversations plus faciles à retrouver."), new AssistantTextEvent("## Navigation simplifiée\n\nLes conversations sont regroupées par section à gauche. Le choix d’une autre conversation conserve les tâches en cours."), new TurnCompletedEvent(false, "Résultat disponible", null, 12000, 1, [], null) { Time = now }] };
                if (args.Contains("subagents") && id == "review")
                    record.Events.InsertRange(1, [
                        new ToolCallEvent("a", "Agent", "", """{"description":"Étape 1 · Examiner la navigation","prompt":"Vérifier le regroupement par projet."}"""),
                        new ToolCallEvent("b", "Agent", "", """{"description":"Étape 2 · Contrôler les couleurs dans les thèmes sombres et clairs"}"""),
                        new SubAgentTextEvent("a", "Je vais examiner la structure de la navigation."),
                        new ToolCallEvent("read", "Read", "Navigation.cs", "{}") { ParentToolUseId = "a" },
                        new ToolResultEvent("read", "Contenu du fichier", false) { ParentToolUseId = "a" },
                        new SubAgentTextEvent("a", "Navigation vérifiée."),
                        new ToolResultEvent("a", "Navigation vérifiée.", false),
                        new ToolResultEvent("b", "Thème absent.", true)
                    ]);
                if (measure && id == "review")
                {
                    var turn = record.Events.ToArray();
                    for (int i = 1; i < 250; i++) record.Events.AddRange(turn);
                }
                history.SaveAsync(record, touch: false).GetAwaiter().GetResult();
                if (id == "review")
                {
                    record.Events.Add(new FilesChangedEvent([
                        new Cubane.Core.Workspace.FileChange("src/Navigation.cs", Cubane.Core.Workspace.FileChangeKind.Modified),
                        new Cubane.Core.Workspace.FileChange("src/Conversation.cs", Cubane.Core.Workspace.FileChangeKind.Modified),
                        new Cubane.Core.Workspace.FileChange("README.md", Cubane.Core.Workspace.FileChangeKind.Modified),
                    ], false, []));
                    history.SaveAsync(record, touch: false).GetAwaiter().GetResult();
                }
                sections.Assign(project, id, id == "tests" ? other.Id : id == "docs" ? detail.Id : section.Id);
            }
            sections.SaveAsync().GetAwaiter().GetResult();
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var settings = new AppSettings { TerminalVisible = false, SidePanelVisible = false, SideView = "explorer", RecentFolders = [project] };
            if (args.Contains("holidays")) settings.Theme = ThemeCatalog.LightId;
            App.ApplyTheme(HolidayTheme.Resolve(settings, DateOnly.FromDateTime(DateTime.Today)));
            var window = new MainWindow { Width = 1280, Height = 900 };
            var vm = new MainWindowViewModel(new SettingsStore(config), settings, new DialogService(window));
            window.DataContext = vm; window.Show(); vm.RefreshProjects();
            Until(() => vm.Projects.Sum(p => p.Sessions.Count) == 3);
            var sidebar = window.FindControl<Panel>("ConversationsSidebar")!;
            Check(new ProjectItemViewModel(project, false) { Icon = "🚀" }.IconGlyph is not null, "Ancienne icône émoji : repli vectoriel sans modifier la donnée enregistrée");
            Check(vm.EditorOptions.FontFamily.Name.StartsWith("Cascadia Mono"), "Police de l’éditeur Microsoft");
            var auxiliary = window.FindControl<DockPanel>("AuxiliaryWorkspace")!;
            Check(vm.IsSidePanelVisible && vm.IsAgentsView, "Migration des anciennes préférences");
            Check(!window.GetVisualDescendants().Any(v => v is Control c && c.Classes.Contains("rail")), "Rail retiré");
            Check(!window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Travail en parallèle"), "Tableau retiré");
            var selected = vm.Projects.SelectMany(p => p.Sessions).Single(s => s.Id == "review");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Wait(vm.OpenProjectSessionCommand.ExecuteAsync(selected));
            Until(() => vm.Agents.CurrentSession?.Record.Id == "review");
            Layout(900);
            if (args.Contains("holidays"))
            {
                Directory.CreateDirectory("artifacts");
                var scene = window.GetVisualDescendants().OfType<ConversationBackdrop>().Single();
                var choice = window.GetLogicalDescendants().OfType<MenuItem>()
                    .Single(item => Equals(item.CommandParameter, ThemeCatalog.HolidaysId));
                vm.RefreshTheme(new DateOnly(2026, 12, 19));
                CaptureWinter("fil-clair", 900);
                Check(!choice.IsChecked && vm.Theme == ThemeCatalog.LightId, "Thème habituel avant les fêtes");
                vm.RefreshTheme(new DateOnly(2026, 12, 20));
                void CaptureWinter(string name, int width, int height = 900)
                {
                    Layout(width, height);
                    using var image = new RenderTargetBitmap(new PixelSize(width, height));
                    image.Render(window);
                    image.Save($"artifacts/fetes-2026-{name}.png", PngBitmapEncoderOptions.Default);
                }
                CaptureWinter("fil", 1280);
                Check(choice.IsChecked && Equals(choice.Header, "Fêtes 2026") && !scene.IsWelcome && !scene.IsHitTestVisible, "Sélection du thème et fil interactif");
                vm.NewAgentSessionCommand.Execute(null);
                foreach (var width in new[] { 1440, 900, 640 }) CaptureWinter($"accueil-{width}", width);
                Check(scene.IsWelcome, "Retour à l’accueil");
                Check(scene.IsSnowRunning == scene.IsMotionRunning, "Animation des deux plans de neige");
                Console.WriteLine($"Neige animée sur ce bureau : {scene.IsSnowRunning}");
                scene.IsVisible = false;
                Layout(900);
                Check(!scene.IsSnowRunning, "Arrêt hors vue");
                scene.IsVisible = true;
                vm.ToggleConversationBackgroundCommand.Execute(null);
                CaptureWinter("compact", 640, 500);
                Check(!scene.IsSnowRunning && !scene.IsMotionRunning && !scene.AnimationEnabled, "Neige fixe à la demande");
                vm.SaveSettingsNow();
                var saved = new SettingsStore(config).Load();
                Check(saved.Theme == ThemeCatalog.LightId && !saved.ConversationBackgroundAnimationEnabled, "Thème habituel préservé");
                vm.ToggleConversationBackgroundCommand.Execute(null);
                Layout(900);
                Check(scene.IsSnowRunning == scene.IsMotionRunning, "Reprise de la neige");
                vm.RefreshTheme(new DateOnly(2027, 1, 1));
                Layout(900);
                Check(choice.IsChecked && Equals(choice.Header, "Fêtes 2027"), "Millésime actualisé le jour de l’an");
                vm.RefreshTheme(new DateOnly(2027, 1, 2));
                CaptureWinter("retour-clair", 900);
                Check(vm.Theme == ThemeCatalog.LightId && !choice.IsChecked && scene.AnimationEnabled && !scene.IsSnowRunning, "Retour au thème clair");
                vm.RefreshTheme(new DateOnly(2027, 12, 20));
                Layout(900);
                Check(choice.IsChecked && Equals(choice.Header, "Fêtes 2027"), "Nouvelle saison automatique");
                vm.RefreshTheme(new DateOnly(2028, 1, 2));
                Layout(900);
                Check(!choice.IsChecked && Equals(choice.Header, "Fêtes 2028") && vm.Theme == ThemeCatalog.LightId, "Deuxième retour au thème clair");
                choice.Command!.Execute(choice.CommandParameter);
                Layout(900);
                Check(choice.IsChecked, "Sélection manuelle des fêtes");
                vm.SetThemeCommand.Execute(ThemeCatalog.LightId);
                Layout(900);
                Check(!choice.IsChecked && !scene.IsSnowRunning, "Choix manuel prioritaire");
                Console.WriteLine("OK : fêtes annuelles, millésimes 2026 à 2028, mode fixe et retour au thème clair.");
                return 0;
            }
            if (args.Contains("update"))
            {
                // Faux GitHub : aucune demande ne sort de la machine.
                var app = Path.Combine(config, "app"); Directory.CreateDirectory(app);
                File.WriteAllText(Path.Combine(app, "unins000.exe"), "");
                var setup = new byte[400_000];
                var fakeSums = true;
                HttpResponseMessage Answer(HttpRequestMessage request)
                {
                    var name = request.RequestUri!.Segments[^1];
                    var sum = fakeSums ? new string('0', 64) : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(setup));
                    return new(System.Net.HttpStatusCode.OK) { Content = name switch
                    {
                        "version.json" => new StringContent(System.Text.Json.JsonSerializer.Serialize(new { tag = "v1.000.42",
                            notes = "Projets et mises à jour.\n\n- Chaque projet se présente comme un dossier à onglet.\n- Cubane et **CubaneCloud** se mettent à jour seuls.\n- Correction de l'affichage des sous-agents.",
                            files = new[] { new { name = "Cubane-Setup-1.000.42.exe", size = setup.Length, sha256 = sum } } })),
                        _ => new ByteArrayContent(setup),
                    } };
                }
                vm.UpdateFeed = new(new HttpClient(new FakeGitHub(Answer)));
                vm.DesktopUpdate = new(app);
                Directory.CreateDirectory("artifacts");
                var pill = window.FindControl<Button>("UpdatePill")!;
                UpdateWindow? Opened() => window.OwnedWindows.OfType<UpdateWindow>().SingleOrDefault();
                void Shot(Window target, string name, int width, int height)
                {
                    using var image = new RenderTargetBitmap(new PixelSize(width, height)); image.Render(target);
                    image.Save($"artifacts/update-{name}.png", PngBitmapEncoderOptions.Default);
                }
                // Déjà dans Cubane : la pastille clignote, aucune fenêtre ne s'ouvre.
                Check(!pill.IsVisible, "Pas de pastille sans mise à jour");
                Wait(vm.LookForUpdateAsync());
                Layout(1280);
                Check(pill.IsEffectivelyVisible && Opened() is null, "Pastille sans fenêtre");
                Check(vm.IsUpdateBlinking == pill.Classes.Contains("blink"), "Clignotement selon les préférences d’animation");
                vm.IsUpdateBlinking = true; Layout(1280);
                var seen = new HashSet<double>(); var until = DateTime.UtcNow.AddSeconds(2);
                Until(() => { seen.Add(Math.Round(pill.Opacity, 1)); return DateTime.UtcNow > until; });
                Check(seen.Min() <= .5 && seen.Max() >= .9, "La pastille clignote : " + string.Join(" ", seen));
                vm.IsUpdateBlinking = false;
                foreach (var (theme, width) in new[] { ("Dark", 1280), ("Light", 900), ("Aurora", 640) })
                {
                    vm.SetThemeCommand.Execute(theme); Layout(width);
                    var right = pill.TranslatePoint(new Point(pill.Bounds.Width, 0), window)!.Value.X;
                    Check(right > width / 2.0 && right <= width - 100, $"Pastille en haut à droite : {theme}, {width}, {right}");
                    var closeButton = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("cubaneClose"));
                    var edge = closeButton.TranslatePoint(new Point(closeButton.Bounds.Width, 0), window)!.Value.X;
                    Check(edge <= width, $"Boutons de la fenêtre visibles : {theme}, {width}, {edge}");
                    Shot(window, $"pastille-{theme}-{width}", width, 900);
                }
                // Au lancement : la fenêtre s'ouvre une fois par version.
                Wait(vm.StartUpdateChecksAsync());
                var dialog = Opened()!; Check(Opened() is not null, "Fenêtre proposée au lancement");
                Check(!vm.IsUpdateBlinking, "Pastille fixe une fois la version présentée");
                var install = dialog!.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InstallUpdate");
                Dispatcher.UIThread.RunJobs();
                Console.WriteLine($"Boîte : {dialog.ClientSize}, échelle {dialog.RenderScaling}");
                Shot(dialog, "fenetre", (int)dialog.ClientSize.Width, (int)dialog.ClientSize.Height);
                install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => Equals(install.Content, "Réessayer"));
                Check(vm.PendingUpdate is null && !Directory.GetFiles(vm.UpdateDirectory).Any(), "Empreinte fausse refusée");
                Shot(dialog, "refusee", 560, 460);
                dialog.Close();
                Check(pill.IsVisible && vm.Settings.AnnouncedUpdate == "1.000.42", "Pastille conservée après « Plus tard »");
                // Installation : la fermeture passe par les confirmations habituelles, et un refus abandonne la mise à jour.
                fakeSums = false;
                Wait(vm.LookForUpdateAsync());
                Check(!vm.IsUpdateBlinking, "Une version déjà présentée ne clignote plus");
                vm.NewUntitledCommand.Execute(null); vm.ActiveDocument!.Document.Text = "non enregistré";
                vm.ShowUpdateCommand.Execute(null);
                dialog = Opened()!;
                install = dialog.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "InstallUpdate");
                install.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => window.OwnedWindows.OfType<DialogWindow>().Any());
                Check(vm.PendingUpdate is { } package && File.Exists(package), "Installeur vérifié, en attente de la fermeture");
                window.OwnedWindows.OfType<DialogWindow>().Single().Close();
                Until(() => vm.PendingUpdate is null);
                Check(window.IsVisible, "Refuser de quitter garde Cubane ouvert");
                // Copie compilée sur place : la page de téléchargement remplace l'installation.
                vm.DesktopUpdate = new(config);
                vm.ShowUpdateCommand.Execute(null); Dispatcher.UIThread.RunJobs();
                Shot(Opened()!, "manuelle", 560, 460);
                Console.WriteLine("OK : mise à jour annoncée, vérifiée, reportée et refusée.");
                return 0;
            }
            if (args.Contains("folders"))
            {
                // Projet en forme de dossier : conversations enfants, titre long, projets repliés et projet vide.
                foreach (var (id, title, parent) in new[] { ("child", "Comparer deux présentations", "review"), ("grandchild", "Mesurer les contrastes", "child"), ("free", "Préparer la prochaine version", (string?)null) })
                    Wait(history.SaveAsync(new AgentSessionRecord { Id = id, Title = title, ParentSessionId = parent, ProviderId = "codex",
                        WorkingDirectory = project, Updated = now, Events = [new UserPromptEvent("Demande")] }, touch: false));
                var longName = Path.Combine(config, "Application de gestion des interventions techniques"); Directory.CreateDirectory(longName);
                var closed = Path.Combine(config, "Site vitrine"); Directory.CreateDirectory(closed);
                vm.Settings.RecentFolders.AddRange([longName, closed]);
                vm.RefreshProjects(); Until(() => vm.Projects.Sum(p => p.Sessions.Count) == 6 && vm.Projects.Count == 4);
                vm.Projects.Single(p => p.Path == longName).IsExpanded = true;
                Directory.CreateDirectory("artifacts");
                foreach (var theme in new[] { "Dark", "Light", "Aurora" })
                {
                    vm.SetThemeCommand.Execute(theme);
                    foreach (var width in new[] { 1440, 640 })
                    {
                        Layout(width, 1150);
                        foreach (var outline in sidebar.GetVisualDescendants().OfType<FolderOutline>().Where(o => o.IsEffectivelyVisible))
                        {
                            var origin = outline.Tab!.TranslatePoint(default, outline)!.Value;
                            Check(origin == default && outline.Tab!.Bounds.Width < outline.Bounds.Width - 30, $"Onglet dans le coin du dossier : {theme}, {width}");
                        }
                        using var image = new RenderTargetBitmap(new PixelSize(Math.Min(width, 460) * 2, 2300), new Vector(192, 192));
                        image.Render(window);
                        image.Save($"artifacts/folders-{theme}-{width}.png", PngBitmapEncoderOptions.Default);
                    }
                }
                Console.WriteLine("OK : projets en forme de dossier.");
                return 0;
            }
            if (args.Contains("subagents"))
            {
                Directory.CreateDirectory("artifacts");
                foreach (var (theme, width) in new[] { ("Dark", 1280), ("Light", 640) })
                {
                    vm.SetThemeCommand.Execute(theme);
                    Layout(width);
                    var buttons = sidebar.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("subagentlink")).ToArray();
                    Check(buttons.Length == 2 && buttons.All(b => b.GetVisualAncestors().OfType<Control>()
                        .Any(c => c.DataContext is ProjectSessionItemViewModel { Id: "review" })), "Sous-agents sous leur conversation");
                    vm.Agents.Prompt = "Brouillon du parent";
                    buttons[0].Command!.Execute(buttons[0].CommandParameter);
                    Layout(width);
                    var thread = vm.Agents.DisplayedMessages;
                    Check(thread.Count == 4 && thread[0].IsUser && thread[2].Detail == "Contenu du fichier" &&
                        thread[3].Body == "Navigation vérifiée.", "Fil isolé avec résultat d’outil et réponse unique");
                    Check(!vm.Agents.CanSend && !window.FindControl<Control>("ConversationsSidebar")!.GetVisualDescendants()
                        .OfType<Button>().Any(b => b.Classes.Contains("subagentlink") && b.Flyout != null), "Lecture seule dans le fil");
                    using var image = new RenderTargetBitmap(new PixelSize(width, 900));
                    image.Render(window);
                    image.Save($"artifacts/subagents-thread-{theme}.png", PngBitmapEncoderOptions.Default);
                    buttons[1].Command!.Execute(buttons[1].CommandParameter);
                    Check(vm.Agents.DisplayedMessages.Last().Body.Contains("Thème absent.") &&
                        !vm.Agents.DisplayedMessages.Any(m => m.Body.Contains("Navigation vérifiée.")), "Changement de sous-agent");
                    vm.Agents.ReturnToParentCommand.Execute(null);
                    Check(vm.Agents.DisplayedMessages == vm.Agents.Messages && vm.Agents.Prompt == "Brouillon du parent", "Retour au parent");
                    Layout(width);
                }
                var session = vm.Agents.CurrentSession!;
                var liveTurn = session.RunTurnAsync(new ProviderDetection { Installed = true, ExecutablePath = Environment.ProcessPath,
                    Features = new HashSet<string> { Cubane.Core.Agents.ClaudeCode.ClaudeCodeProvider.FeatureSubAgentInput } },
                    "Suivre l’étape", null, null, []);
                Until(() => session.SubAgentPartialText("live") == "Projet" && vm.Agents.Work.SubAgents.Any(a => a.Item.Id == "live"));
                vm.Agents.OpenSubAgentCommand.Execute(vm.Agents.Work.SubAgents.Single());
                Until(() => vm.Agents.DisplayedMessages.Last().Body == "Projet");
                File.WriteAllText(Path.Combine(project, "continue.signal"), "");
                Until(() => vm.Agents.DisplayedMessages.Last().Body == "Projet ouvert");
                vm.Agents.SubAgentPrompt = "Vérifie aussi les tests";
                Check(vm.Agents.SendSubAgentCommand.CanExecute(null), "Sous-agent joignable");
                vm.Agents.SendSubAgentCommand.Execute(null);
                Check(vm.Agents.DisplayedMessages.Last().Delivery == "En attente", "Attente du prochain point de remise");
                foreach (var (theme, width) in new[] { ("Light", 640), ("Dark", 1280) })
                {
                    vm.SetThemeCommand.Execute(theme);
                    Layout(width);
                    using var image = new RenderTargetBitmap(new PixelSize(width, 900));
                    image.Render(window);
                    image.Save($"artifacts/subagents-send-{theme}.png", PngBitmapEncoderOptions.Default);
                }
                File.WriteAllText(Path.Combine(project, "finish.signal"), "");
                Wait(liveTurn);
                Until(() => vm.Agents.ViewedSubAgent?.IsDone == true);
                Check(vm.Agents.DisplayedMessages.Count == 3 && vm.Agents.DisplayedMessages[1].Body == "Projet ouvert." &&
                    vm.Agents.DisplayedMessages.Last().Delivery == "Transmis à Claude Code" && !vm.Agents.CanWriteToSubAgent, "Remise et fin du tour");
                vm.Agents.OpenSession("review");
                Check(!vm.Agents.IsViewingSubAgent && !vm.Agents.Messages.Any(m => m.Body == "Projet ouvert."), "Isolation du parent");
                Console.WriteLine("OK sous-agents");
                return 0;
            }
            if (measure)
            {
                Until(() => window.GetVisualDescendants().OfType<MarkdownView>().Any(m => !string.IsNullOrEmpty(m.Markdown)));
                Layout(900);
                Console.WriteLine($"250 échanges, ouverture et mise en page : {watch.ElapsedMilliseconds} ms, {vm.Agents.Messages.Count} messages.");
                return 0;
            }
            var changeMessage = vm.Agents.Messages.Single(m => m.IsChanges);
            var changeBody = window.GetVisualDescendants().OfType<SelectableTextBlock>().Single(t => t.DataContext == changeMessage && t.Classes.Contains("msgbody"));
            var changeToggle = window.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext == changeMessage && b.Command == changeMessage.ToggleExpandedCommand && b.Classes.Contains("quiet"));
            Check(!changeMessage.IsExpanded && !changeBody.IsVisible, "Modifications repliées par défaut à la lecture de l’historique");
            using (var bitmap = new RenderTargetBitmap(new PixelSize(900, 900))) { bitmap.Render(window); bitmap.Save("artifacts/changes-collapsed.png", PngBitmapEncoderOptions.Default); }
            changeToggle.Command!.Execute(changeToggle.CommandParameter); Layout(900);
            Check(changeBody.IsVisible && changeMessage.ShowChangesDetails, "Afficher la liste et l’accès à la revue des modifications");
            using (var bitmap = new RenderTargetBitmap(new PixelSize(900, 900))) { bitmap.Render(window); bitmap.Save("artifacts/changes-expanded.png", PngBitmapEncoderOptions.Default); }
            changeToggle.Command.Execute(changeToggle.CommandParameter); Layout(900);
            Check(!changeBody.IsVisible && !changeMessage.ShowChangesDetails, "Masquer à nouveau les modifications");
            foreach (var theme in new[] { "Dark", "Light", "Porcelaine", "Parchemin", "Argile", "Aurora" })
            {
                vm.SetThemeCommand.Execute(theme);
                Color ResourceColor(string key)
                {
                    window.TryFindResource(key, out var value);
                    return ((ISolidColorBrush)value!).Color;
                }
                static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                var userBubbleColor = ResourceColor("CubaneBubbleBrush");
                var userBubbleText = ResourceColor("CubaneUserBubbleTextBrush");
                var assistantBubbleColor = ResourceColor("CubaneAssistantBubbleBrush");
                Check(Cubane.Core.Appearance.ThemeCatalog.ContrastRatio(Hex(userBubbleText), Hex(userBubbleColor)) >= 4.5, $"Contraste du texte utilisateur : {theme}");
                Check(Cubane.Core.Appearance.ThemeCatalog.ContrastRatio(Hex(ResourceColor("CubaneTextBrush")), Hex(assistantBubbleColor)) >= 4.5, $"Contraste du texte IA : {theme}");
                Check(userBubbleColor != assistantBubbleColor, $"Bulles distinctes : {theme}");
                foreach (var width in new[] { 1920, 1440, 900, 640 })
                {
                    Layout(width);
                    var chat = window.GetVisualDescendants().OfType<AgentPanelView>().Single();
                    var reply = chat.GetVisualDescendants().OfType<Border>().Single(b => b.Classes.Contains("assistantbubble"));
                    var input = chat.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("threadinput"));
                    Check(reply.Child!.Bounds.Width >= chat.Bounds.Width - 60, $"Largeur du texte de la réponse : {theme}, {width}");
                    foreach (var element in new Control[] { reply, input })
                    {
                        var left = element.TranslatePoint(default, chat)!.Value.X;
                        var right = chat.Bounds.Width - left - element.Bounds.Width;
                        Check(Math.Abs(left - 12) <= 1 && Math.Abs(right - 12) <= 1,
                            $"Marges du fil et de la saisie : {theme}, {width}, gauche {left}, droite {right}");
                    }
                    var toolbarIcons = window.GetVisualDescendants().OfType<CubaneTitleBar>().Single()
                        .GetVisualDescendants().OfType<Image>().Where(i => i.Classes.Contains("relief")).ToArray();
                    Check(toolbarIcons.Length == 8 && toolbarIcons.All(i => i.Source is DrawingImage && i.Bounds.Width >= 18),
                        $"Icônes de navigation en relief : {theme}, {width}");
                    var markers = sidebar.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>()
                        .Where(e => e.Classes.Contains("completion") && e.IsVisible).ToArray();
                    // La réponse « review » vient d’être ouverte. Seules les deux autres gardent un point plein.
                    Check(markers.Select(e => ((ProjectSessionItemViewModel)e.DataContext!).Id).Order().SequenceEqual(new[] { "docs", "tests" })
                        && markers.All(e => e.Stroke is ISolidColorBrush stroke && e.Fill is ISolidColorBrush fill
                        && stroke.Color == ResourceColor("CubaneCompletionBrush") && fill.Color == stroke.Color
                        && ((ProjectSessionItemViewModel)e.DataContext!).IsUnread),
                        $"Indicateurs de fin et de lecture : {theme}, {width}");
                    var projectIcon = sidebar.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()
                        .First(p => p.Classes.Contains("projecticon") && p.IsVisible);
                    Check(projectIcon.Stroke is ISolidColorBrush projectBrush && projectBrush.Color == ResourceColor("CubaneProjectIconBrush"), $"Icône de projet colorée : {theme}, {projectIcon.Stroke}");
                    var sectionIcon = sidebar.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()
                        .First(p => p.Classes.Contains("sectionicon") && p.IsVisible);
                    Check(sectionIcon.Stroke is ISolidColorBrush sectionBrush && sectionBrush.Color == ResourceColor("CubaneSectionIconBrush"), $"Icône de section colorée : {theme}, {sectionIcon.Stroke}");
                    // Reproduit les états temporaires de la commande d'ouverture : le fond
                    // de la ligne doit rester visible sans carte opaque dans son bouton.
                    var links = sidebar.GetVisualDescendants().OfType<Button>()
                        .Where(b => b.Classes.Contains("conversationlink") || b.Classes.Contains("projectlink")).ToArray();
                    foreach (var state in new[] { "normal", "pointerover", "pressed", "disabled" })
                    {
                        foreach (var link in links)
                        {
                            link.IsEnabled = state != "disabled";
                            ((IPseudoClasses)link.Classes).Set(":pointerover", state == "pointerover" || state == "pressed");
                            ((IPseudoClasses)link.Classes).Set(":pressed", state == "pressed");
                        }
                        Layout(width);
                        foreach (var link in links)
                        {
                            var presenter = link.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
                            Check(presenter.Background is ISolidColorBrush brush && brush.Color.A == 0,
                                $"Fond transparent de navigation : {theme}, {width}, {state}");
                        }
                        if (width == 900 && state == "disabled")
                        {
                            using var disabled = new RenderTargetBitmap(new PixelSize(width, 900));
                            disabled.Render(window); disabled.Save($"artifacts/sidebar-{theme}-disabled.png", PngBitmapEncoderOptions.Default);
                        }
                    }
                    foreach (var link in links)
                    {
                        link.ClearValue(Button.IsEnabledProperty);
                        ((IPseudoClasses)link.Classes).Set(":pointerover", false);
                        ((IPseudoClasses)link.Classes).Set(":pressed", false);
                    }
                    Layout(width);
                    var sidebarX = sidebar.TranslatePoint(default, window)!.Value.X;
                    Check(sidebar.IsVisible && sidebar.Bounds.Width >= 150 && sidebarX >= 0 && sidebarX <= (theme == "Aurora" ? 8 : 0) + 1,
                        $"Conversations directement à gauche : {theme}, {width}, x={sidebarX}, largeur={sidebar.Bounds.Width}");
                    Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Interface"), "Sections visibles");
                    Directory.CreateDirectory("artifacts");
                    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 900)); bitmap.Render(window); bitmap.Save($"artifacts/sidebar-{theme}-{width}.png", PngBitmapEncoderOptions.Default);
                }
            }
            var ambient = window.GetVisualDescendants().OfType<ConversationBackdrop>().Single();
            var motion = (TranslateTransform)((Control)ambient.Content!).RenderTransform!;
            if (ambient.IsMotionRunning)
            {
                ambient.FollowPointer(new Point(ambient.Bounds.Width, 0));
                Until(() => motion.X > 5 && motion.Y < -3);
                ambient.FollowPointer(new Point(0, ambient.Bounds.Height));
                Until(() => motion.X < -5 && motion.Y > 3);
                Console.WriteLine("Parallaxe vérifiée dans les deux sens.");
            }
            else Console.WriteLine("Bureau inactif ou animations système désactivées.");
            vm.IsConversationBackgroundAnimated = false; Dispatcher.UIThread.RunJobs();
            Check(motion.X == 0 && motion.Y == 0, "Fond recentré sans animation");
            Check(!ambient.AnimationEnabled && !ambient.IsMotionRunning, "Fond fixe à la demande");
            vm.SetThemeCommand.Execute("Dark");
            ambient.IsVisible = false;
            Layout(1280);
            using (var plain = new RenderTargetBitmap(new PixelSize(1280, 900)))
            {
                plain.Render(window);
                plain.Save("artifacts/cubane-sans-fond.png", PngBitmapEncoderOptions.Default);
            }
            ambient.IsVisible = true;
            var codeButton = window.FindControl<Button>("CodeWorkspaceButton")!;
            var threadButton = window.FindControl<Button>("ThreadWorkspaceButton")!;
            vm.ShowSideViewCommand.Execute("explorer");
            Layout(900);
            codeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(900);
            Check(vm.IsAgentsView && vm.IsCodePanelVisible && codeButton.Classes.Contains("active"), "Code depuis les fichiers");
            threadButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(900);
            Check(vm.IsAgentsView && !vm.IsCodePanelVisible && threadButton.Classes.Contains("active"), "Retour au fil depuis le code");
            vm.SaveSettingsNow();
            Check(!new SettingsStore(config).Load().ConversationBackgroundAnimationEnabled, "Préférence de mouvement persistée");
            vm.IsConversationBackgroundAnimated = true; Dispatcher.UIThread.RunJobs();
            Check(ambient.AnimationEnabled, "Réactivation du fond");
            Layout(900);
            var menu = window.GetVisualDescendants().OfType<Menu>().Single();
            var menuButton = menu.Items.OfType<MenuItem>().Single();
            var bars = (Image)menuButton.Header!;
            Check(window.TryFindResource("ReliefMenu", out var menuIcon) && bars.Source == menuIcon, "Trois barres en relief");
            var titleBar = menu.GetVisualAncestors().OfType<CubaneTitleBar>().Single();
            foreach (var hover in new[] { false, true })
            {
                ((IPseudoClasses)menuButton.Classes).Set(":pointerover", hover);
                Layout(900);
                using var strip = new RenderTargetBitmap(new PixelSize(900, 56));
                strip.Render(titleBar);
                strip.Save(hover ? "artifacts/menu-survol.png" : "artifacts/menu-repos.png", PngBitmapEncoderOptions.Default);
                foreach (var control in new Control[] { menuButton, bars })
                {
                    var center = control.TranslatePoint(new Rect(control.Bounds.Size).Center, titleBar)!.Value.Y;
                    Check(Math.Abs(center - titleBar.Bounds.Height / 2) <= 1, $"Centrage du menu principal : {control}, y={center}");
                }
            }
            ((IPseudoClasses)menuButton.Classes).Set(":pointerover", false);
            var caption = titleBar.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("cubaneCaption")).ToArray();
            var maximize = caption.Single(b => b.Classes.Contains("cubaneMaximize"));
            var close = caption.Single(b => b.Classes.Contains("cubaneClose"));
            void CheckCaption(Button button, string key)
            {
                Check(window.TryFindResource(key, out var glyph) && button.Content is Image { Source: DrawingImage image }
                    && image == glyph, "Commande de fenêtre : " + key);
            }
            foreach (var variant in new[] { "Light", "Dark" })
            {
                vm.SetThemeCommand.Execute(variant);
                foreach (var hover in new[] { false, true })
                {
                    ((IPseudoClasses)close.Classes).Set(":pointerover", hover);
                    Layout(900);
                    CheckCaption(caption.Single(b => b.Classes.Contains("cubaneMinimize")), "ReliefMinimize");
                    CheckCaption(maximize, "ReliefMaximize");
                    CheckCaption(close, hover ? "ReliefWindowCloseHover" : "ReliefWindowClose");
                    using var strip = new RenderTargetBitmap(new PixelSize(900, 56));
                    strip.Render(titleBar);
                    strip.Save($"artifacts/caption-{variant}-{(hover ? "survol" : "repos")}.png", PngBitmapEncoderOptions.Default);
                }
                ((IPseudoClasses)close.Classes).Set(":pointerover", false);
            }
            maximize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => window.WindowState == WindowState.Maximized);
            CheckCaption(maximize, "ReliefRestore");
            maximize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => window.WindowState == WindowState.Normal);
            Layout(900);
            CheckCaption(maximize, "ReliefMaximize");
            Check(!window.GetLogicalDescendants().OfType<MenuItem>().Any(i => (i.Header as string)?.Contains("Débog", StringComparison.OrdinalIgnoreCase) == true), "Aucun outil de débogage dans les menus");
            Check(!window.GetLogicalDescendants().OfType<MenuItem>().Any(i => (i.Header as string)?.Contains("Appareils An", StringComparison.OrdinalIgnoreCase) == true), "Gestion Android retirée des menus");
            Check(!window.KeyBindings.Any(k => k.CommandParameter as string == "devices"), "Raccourci des émulateurs retiré");
            var developer = new DeveloperToolsWindow(vm, project);
            developer.Show(window); Dispatcher.UIThread.RunJobs();
            Check(developer.GetVisualDescendants().OfType<TabControl>().Single().Items.OfType<TabItem>().All(t => (t.Header as string) != "Débogage"), "Onglet de débogage retiré");
            developer.Close();
            void CaptureMenu(MenuItem item, string name)
            {
                item.IsSubMenuOpen = true; Dispatcher.UIThread.RunJobs();
                var popup = item.GetLogicalDescendants().OfType<Popup>().Concat(item.GetVisualDescendants().OfType<Popup>()).FirstOrDefault(p => p.IsOpen);
                if (popup?.Child is { } child && child.Bounds.Width > 0)
                {
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(child.Bounds.Width), (int)Math.Ceiling(child.Bounds.Height)));
                    bitmap.Render(child); bitmap.Save($"artifacts/menu-{name.Replace("_", "")}.png", PngBitmapEncoderOptions.Default);
                }
                foreach (var entry in item.Items.OfType<MenuItem>())
                    if (entry.Icon is Image image)
                        Check(image.Source is DrawingImage, $"Icône en relief : {name} / {entry.Header}");
            }
            foreach (var variant in new[] { "Light", "Dark" })
            {
                vm.SetThemeCommand.Execute(variant);
                Layout(900);
                var prefix = variant == "Dark" ? "" : "Light-";
                CaptureMenu(menuButton, prefix + "principal");
                foreach (var item in menuButton.Items.OfType<MenuItem>())
                {
                    var header = (string)item.Header!;
                    if (header is "_Affichage" or "_Conversations" or "_Outils")
                        Check(item.Items.OfType<MenuItem>().Count() <= (header == "_Outils" ? 10 : 8), "Menus courts : " + header);
                    CaptureMenu(item, prefix + header);
                    foreach (var sub in item.Items.OfType<MenuItem>().Where(i => i.Items.Count > 0))
                    {
                        CaptureMenu(sub, prefix + sub.Header);
                        sub.IsSubMenuOpen = false;
                    }
                    item.IsSubMenuOpen = false;
                }
                menuButton.IsSubMenuOpen = false;
            }
            // Filtres : révéler les résultats et leurs ancêtres sans modifier les replis choisis.
            var navigationProject = vm.Projects.Single(p => p.Path == project);
            var rootBeforeToggle = vm.RootFolder;
            var projectButton = sidebar.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("projectlink") && b.DataContext == navigationProject);
            projectButton.Command!.Execute(projectButton.CommandParameter); Layout(900);
            Check(!navigationProject.IsExpanded && vm.RootFolder == rootBeforeToggle, "Titre de projet : repli sans changer le dossier ouvert");
            projectButton.Command.Execute(projectButton.CommandParameter); Layout(900);
            var interfaceSection = navigationProject.Sections.Single(s => s.Name == "Interface");
            interfaceSection.IsCollapsed = true;
            vm.SetConversationFilterCommand.Execute("unread"); Layout(900);
            Check(navigationProject.VisibleSessions.Count == 2, "Filtre À lire");
            Check(navigationProject.VisibleRows.OfType<SectionItemViewModel>().Any(s => s.Name == "Détails"), "Sous-section révélée avec ses ancêtres");
            vm.SetConversationFilterCommand.Execute("running"); Layout(900);
            Check(vm.HasNoMatchingConversations, "État vide En cours");
            vm.SetConversationFilterCommand.Execute("all");
            var projection = new ProjectItemViewModel(project, false);
            projection.Sessions.Add(new ProjectSessionItemViewModel(projection, "parent", "Parent", now, false));
            projection.Sessions.Add(new ProjectSessionItemViewModel(projection, "child", "Agent actif", now, false, isRunning: true, parentId: "parent", depth: 1));
            projection.ApplySearch("", "running");
            Check(projection.VisibleSessions.Select(s => s.Id).SequenceEqual(new[] { "parent", "child" }), "Filtre En cours conserve le parent de la conversation active");
            vm.ConversationSearchQuery = "Détails"; Layout(900);
            Check(navigationProject.VisibleSessions.Single().Id == "docs", "Recherche par nom de sous-section");
            vm.ConversationSearchQuery = "";
            Check(interfaceSection.IsCollapsed && !navigationProject.VisibleRows.OfType<ProjectSessionItemViewModel>().Any(s => s.Id == "docs"), "Repli restauré après filtrage");
            interfaceSection.IsCollapsed = false;
            vm.CollapseConversationProjectsCommand.Execute(null); Layout(900);
            Check(vm.Projects.All(p => !p.ShowSessions), "Tout replier");
            vm.ExpandConversationProjectsCommand.Execute(null); Layout(900);
            Check(navigationProject.ShowSessions, "Déplier les projets");
            vm.NewAgentSessionCommand.Execute(null); Layout(1280);
            Check(vm.Agents.HasNoMessages, "Accueil vide affiché");
            foreach (var theme in new[] { "Dark", "Light" })
            {
                vm.SetThemeCommand.Execute(theme);
                foreach (var width in new[] { 1440, 900, 640 })
                {
                    Layout(width);
                    using var bitmap = new RenderTargetBitmap(new PixelSize(width, 900));
                    bitmap.Render(window); bitmap.Save($"artifacts/agent-home-{theme}-{width}.png", PngBitmapEncoderOptions.Default);
                }
            }
            var agentPanel = window.GetVisualDescendants().OfType<AgentPanelView>().Single();
            var prompt = agentPanel.FindControl<TextBox>("PromptBox")!;
            var suggestions = agentPanel.FindControl<Control>("SuggestionsGrid")!;
            Check(ambient.IsWelcome && suggestions.IsEffectivelyVisible, "Accueil avec raccourcis");
            Layout(640, 500);
            var compactSize = PixelSize.FromSize(window.Bounds.Size, 1);
            using (var compact = new RenderTargetBitmap(compactSize))
            {
                compact.Render(window);
                compact.Save("artifacts/agent-home-compact.png", PngBitmapEncoderOptions.Default);
            }
            vm.Agents.Prompt = string.Join("\n", Enumerable.Repeat("Un brouillon sur plusieurs lignes.", 40));
            Layout(640, 500);
            var send = agentPanel.GetVisualDescendants().OfType<Button>().Single(b => b.Command == vm.Agents.SendCommand);
            Check(send.TranslatePoint(new Point(0, send.Bounds.Height), agentPanel) is { } bottom && bottom.Y <= agentPanel.Bounds.Height,
                "Bouton d’envoi accessible avec un long brouillon");
            using (var draftImage = new RenderTargetBitmap(compactSize))
            {
                draftImage.Render(window);
                draftImage.Save("artifacts/agent-draft-compact.png", PngBitmapEncoderOptions.Default);
            }
            vm.Agents.Prompt = "";
            Layout(640);
            foreach (var kind in new[] { "debug", "explain", "tests", "plan" })
            {
                var button = suggestions.GetVisualDescendants().OfType<Button>().Single(b => b.CommandParameter as string == kind);
                button.Command!.Execute(kind);
                Layout(640);
                var draft = vm.Agents.Prompt;
                Check(draft.Length > 0 && vm.Agents.HasNoMessages && prompt.CaretIndex == draft.Length, "Suggestion modifiable sans envoi : " + kind);
                Check(!suggestions.IsEffectivelyVisible && !button.Command.CanExecute(kind), "Suggestions masquées pendant la saisie");
                vm.Agents.UseSuggestionCommand.Execute("tests");
                Check(vm.Agents.Prompt == draft, "Brouillon conservé");
                vm.Agents.Prompt = "";
                Layout(640);
                Check(suggestions.IsEffectivelyVisible, "Retour des suggestions");
            }
            Check(agentPanel.FindControl<TextBox>("PromptBox")!.FontFamily.Name.StartsWith("Segoe UI"), "Police de saisie de l’interface");
            Check(!window.GetVisualDescendants().OfType<TextBlock>().Any(t => new[] { "✕", "⋯", "›", "⌄", "↓", "■", "▶" }.Contains(t.Text)), "Commandes de la fenêtre sans glyphes typographiques");
            Check(sidebar.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("sectionheading")).All(b => b.BorderThickness.Top == 0 && b.BorderThickness.Bottom == 0), "Sections sans barres horizontales");
            var attachmentButton = agentPanel.FindControl<Button>("AttachmentMenu")!;
            var attachmentFlyout = (MenuFlyout)attachmentButton.Flyout!;
            attachmentFlyout.ShowAt(attachmentButton); Layout(900);
            var attachmentItems = attachmentFlyout.Items.OfType<MenuItem>().ToArray();
            Check(attachmentItems[0].Command == vm.Agents.AttachFilesCommand && attachmentItems[1].Command == vm.Agents.AttachImagesCommand, "Menu unique de pièces jointes : commandes réelles");
            Check(attachmentItems[1].IsEnabled == vm.Agents.SupportsImages, "Disponibilité des images selon le fournisseur");
            var includeBefore = vm.Agents.IncludeActiveFile;
            attachmentItems[2].IsChecked = !includeBefore; Layout(900);
            Check(vm.Agents.IncludeActiveFile != includeBefore, "Option fichier ouvert liée au menu");
            attachmentItems[2].IsChecked = includeBefore;
            using (var bitmap = new RenderTargetBitmap(new PixelSize(900, 900))) { bitmap.Render(window); bitmap.Save("artifacts/composer-attachments.png", PngBitmapEncoderOptions.Default); }
            attachmentFlyout.Hide();
            var attachmentPath = Path.Combine(project, "contexte.txt"); File.WriteAllText(attachmentPath, "Contexte du test de pièce jointe.");
            Wait(vm.Agents.AddFilesAsync([attachmentPath])); Layout(900);
            Check(vm.Agents.PendingFiles.Count == 1, "Import de fichier conservé");
            vm.Agents.RemovePendingFileCommand.Execute(vm.Agents.PendingFiles.Single()); Layout(900);
            Check(vm.Agents.PendingFiles.Count == 0 && File.Exists(attachmentPath), "Retrait de pièce jointe sans supprimer le fichier source");
            Check(sidebar.IsVisible && vm.IsAgentsView && !auxiliary.IsVisible, "Nouvelle tâche avec conversations permanentes");
            vm.ToggleSidePanelCommand.Execute(null); Layout(1280);
            Check(vm.IsSidePanelVisible && sidebar.IsVisible, "Le raccourci ne masque pas les conversations");
            vm.ShowSideViewCommand.Execute("explorer"); Layout(1280);
            Check(sidebar.IsVisible && auxiliary.IsVisible && !window.FindControl<Grid>("RightPanel")!.IsVisible, "Explorateur central, conversations conservées");
            Check(!ambient.IsMotionRunning, "Animation suspendue quand la conversation est masquée");
            vm.ShowQuickPromptCommand.Execute(null); Layout(1280);
            Check(sidebar.IsVisible && !auxiliary.IsVisible, "Retour à une nouvelle conversation");
            var md = Path.Combine(project, "CLAUDE.md"); File.WriteAllText(md, "# Consignes\n\nUne instruction lisible.");
            Wait(vm.OpenFileAsync(md)); Layout(1280);
            Check(Grid.GetColumn(window.FindControl<Grid>("RightPanel")!) < Grid.GetColumn(window.FindControl<Grid>("EditorGrid")!), "Fil à gauche du code");
            using (var bitmap = new RenderTargetBitmap(new PixelSize(1280, 900))) { bitmap.Render(window); bitmap.Save("artifacts/sidebar-code-right.png", PngBitmapEncoderOptions.Default); }
            var editor = window.GetVisualDescendants().OfType<EditorView>().First(v => v.DataContext == vm.ActiveDocument);
            // Segment « Lire » (œil) du bouton segmenté Lire / Modifier.
            editor.FindControl<MarkdownModeSwitch>("MarkdownMode")!.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First()
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            vm.IsCodeExpanded = true; Layout(1280);
            Check(sidebar.IsVisible && editor.FindControl<ScrollViewer>("MarkdownPreview")!.IsVisible, "Lecture Markdown avec navigation conservée");
            Check(vm.Projects.Sum(p => p.Sessions.Count) == 3, "Historique conservé");
            // Une activité récente ne doit déplacer ni une conversation, ni un projet, ni le défilement.
            var alternate = Path.Combine(config, "Autre projet"); Directory.CreateDirectory(alternate);
            vm.Settings.RecentFolders.Add(alternate); vm.RefreshProjects();
            Until(() => vm.Projects.Any(p => p.Path == alternate));
            var projectOrder = vm.Projects.Select(p => p.Path).ToArray();
            Wait(vm.OpenProjectCommand.ExecuteAsync(vm.Projects.Single(p => p.Path == alternate)));
            Until(() => vm.Projects.Any(p => p.Path == alternate && p.IsCurrent));
            Check(projectOrder.SequenceEqual(vm.Projects.Select(p => p.Path)), "Sélection d’un projet sans remontée en tête");
            for (var index = 0; index < 60; index++)
            {
                var record = new AgentSessionRecord { Id = "ordered-" + index.ToString("D3"), Title = "Conversation " + index,
                    WorkingDirectory = project, ProviderId = "claude-code", Created = now.AddDays(1).AddMinutes(index), Updated = now.AddDays(1).AddMinutes(60 - index), Events = [new UserPromptEvent("Demande")] };
                Wait(history.SaveAsync(record, touch: false));
            }
            vm.RefreshProjects(); Until(() => vm.Projects.Sum(p => p.Sessions.Count) == 63);
            Layout(900);
            var scroll = window.FindControl<ScrollViewer>("ConversationsScroll")!;
            scroll.Offset = new Vector(0, 250); Layout(900);
            var offset = scroll.Offset.Y;
            Check(offset > 200, "Défilement du scénario suffisamment long");
            var sessionOrder = vm.Projects.Single(p => p.Path == project).Sessions.Select(i => i.Id).ToArray();
            var renamed = history.Load("docs")!; renamed.Title = "Conversation modifiée récemment";
            Wait(history.SaveAsync(renamed)); vm.RefreshProjects();
            Until(() => vm.Projects.SelectMany(p => p.Sessions).Any(i => i.Title == renamed.Title)); Layout(900);
            Check(sessionOrder.SequenceEqual(vm.Projects.Single(p => p.Path == project).Sessions.Select(i => i.Id)), "Activité et renommage sans réorganisation");
            Check(Math.Abs(scroll.Offset.Y - offset) < 1, "Position de défilement conservée après rafraîchissement");
            // Une liste chargée doit offrir une vue d'ensemble sans ouvrir tous les projets.
            for (var i = 0; i < 16; i++)
            {
                var folder = Path.Combine(config, $"Projet {i + 1:00}"); Directory.CreateDirectory(folder);
                vm.Settings.RecentFolders.Add(folder);
            }
            vm.RefreshProjects(); Until(() => vm.Projects.Count == 19);
            Check(vm.Projects.Where(p => p.Name.StartsWith("Projet ")).All(p => !p.IsExpanded), "Nouveaux projets repliés");
            vm.CollapseConversationProjectsCommand.Execute(null); Layout(900);
            scroll.Offset = default; Layout(900);
            using (var bitmap = new RenderTargetBitmap(new PixelSize(900, 900))) { bitmap.Render(window); bitmap.Save("artifacts/sidebar-many-projects.png", PngBitmapEncoderOptions.Default); }
            var selectionProject = vm.Projects.Single(p => p.Path == project);
            selectionProject.IsExpanded = true;
            Layout(900);
            Button Row(string id) => sidebar.GetVisualDescendants().OfType<Button>().Single(
                b => b.Classes.Contains("conversationlink") && b.DataContext is ProjectSessionItemViewModel s && s.Id == id);
            var anchor = Row("ordered-000");
            Wait(((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)anchor.Command!).ExecuteAsync(anchor.CommandParameter));
            Until(() => vm.Agents.CurrentSessionId == "ordered-000");
            Layout(900);
            selectionProject = vm.Projects.Single(p => p.Path == project);
            var end = Row("ordered-002");
            end.RaiseEvent(new PointerPressedEventArgs(end, new Pointer(1, PointerType.Mouse, true), window, default, 0,
                new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.Shift));
            Check(vm.IsConversationSelectionMode && vm.Agents.CurrentSessionId == "ordered-000", "Maj+clic active la sélection sans ouvrir la ligne");
            Check(selectionProject.Sessions.Where(s => s.IsSelectedForDeletion).Select(s => s.Id)
                .SequenceEqual(new[] { "ordered-000", "ordered-001", "ordered-002" }), "Plage de trois conversations cochées");
            foreach (var (theme, width) in new[] { ("Dark", 900), ("Light", 640) })
            {
                var previousProject = selectionProject;
                vm.SetThemeCommand.Execute(theme);
                vm.RefreshProjects();
                Until(() => vm.Projects.Any(p => p.Path == project && p != previousProject));
                selectionProject = vm.Projects.Single(p => p.Path == project);
                Layout(width);
                Check(selectionProject.ConversationSelectionState is null &&
                      sidebar.GetVisualDescendants().OfType<CheckBox>().Any(c => c.IsVisible && c.DataContext == selectionProject && c.IsChecked is null),
                      "Case du projet indéterminée après actualisation");
                using var bitmap = new RenderTargetBitmap(new PixelSize(width, 900));
                bitmap.Render(window);
                bitmap.Save($"artifacts/sidebar-selection-{theme}-{width}.png", PngBitmapEncoderOptions.Default);
            }
            var projectCheck = sidebar.GetVisualDescendants().OfType<CheckBox>().Single(c => c.DataContext == selectionProject);
            projectCheck.Command!.Execute(projectCheck.CommandParameter);
            Check(selectionProject.Sessions.All(s => s.IsSelectedForDeletion) && projectCheck.IsChecked == true,
                "Case du projet : sélectionner aussi les conversations masquées");
            projectCheck.Command.Execute(projectCheck.CommandParameter);
            Check(!vm.HasSelectedConversations && projectCheck.IsChecked == false, "Case du projet : vider la sélection");
            foreach (var id in new[] { "ordered-000", "ordered-002" })
            {
                var row = Row(id);
                Wait(((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)row.Command!).ExecuteAsync(row.CommandParameter));
            }
            Task DeleteAndRespond(string response)
            {
                var deletion = vm.DeleteSelectedConversationsCommand.ExecuteAsync(null);
                Until(() => window.OwnedWindows.OfType<DialogWindow>().Any(w => w.Title == "Supprimer la sélection"));
                var confirmation = window.OwnedWindows.OfType<DialogWindow>().Single(w => w.Title == "Supprimer la sélection");
                confirmation.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, response))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return deletion;
            }
            Wait(DeleteAndRespond("Annuler"));
            Check(vm.HasSelectedConversations && history.Load("ordered-000") is not null, "Annuler conserve la sélection et l’historique");
            Wait(DeleteAndRespond("Supprimer"));
            Until(() => vm.Projects.Sum(p => p.Sessions.Count) == 61);
            Check(!vm.IsConversationSelectionMode && history.Load("ordered-000") is null && history.Load("ordered-002") is null &&
                  history.Load("ordered-001") is not null && Directory.Exists(project), "Suppression limitée aux lignes cochées");
            Console.WriteLine("OK : navigation, rendu clair et sombre, sélection multiple et suppression groupée.");
            return 0;
            void Layout(double width, double height = 900)
            {
                window.Width = width; window.Height = height; Dispatcher.UIThread.RunJobs();
                window.Measure(new Size(width, height)); window.Arrange(new Rect(0, 0, width, height)); Dispatcher.UIThread.RunJobs();
            }
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    sealed class FakeGitHub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(answer(request));
    }
    static void Check(bool success, string message) { if (!success) throw new Exception(message); }
    static void Wait(Task task) { Until(() => task.IsCompleted); task.GetAwaiter().GetResult(); }
    static void Until(Func<bool> condition)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew(); var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (condition() || watch.Elapsed > TimeSpan.FromSeconds(20)) frame.Continue = false; };
        timer.Start(); Dispatcher.UIThread.PushFrame(frame); timer.Stop(); Dispatcher.UIThread.RunJobs();
        if (!condition()) throw new Exception("Condition attendue non satisfaite.");
    }
}
