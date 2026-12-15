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
using Cubane.Core.Settings;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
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
            var window = new MainWindow { Width = 1280, Height = 900 };
            var vm = new MainWindowViewModel(new SettingsStore(config), new AppSettings { TerminalVisible = false, SidePanelVisible = false, SideView = "explorer", RecentFolders = [project] }, new DialogService(window));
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
                foreach (var width in new[] { 1440, 900, 640 })
                {
                    Layout(width);
                    var markers = sidebar.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>()
                        .Where(e => e.Classes.Contains("completion") && e.IsVisible).ToArray();
                    Check(markers.Length == 3 && markers.All(e => e.Stroke is ISolidColorBrush stroke
                        && stroke.Color == ResourceColor("CubaneCompletionBrush")
                        && (e.Fill != null) == ((ProjectSessionItemViewModel)e.DataContext!).IsUnread),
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
            Check(!window.GetLogicalDescendants().OfType<MenuItem>().Any(i => (i.Header as string)?.Contains("Débog", StringComparison.OrdinalIgnoreCase) == true), "Aucun outil de débogage dans les menus");
            Check(!window.GetLogicalDescendants().OfType<MenuItem>().Any(i => (i.Header as string)?.Contains("Appareils An", StringComparison.OrdinalIgnoreCase) == true), "Gestion Android retirée des menus");
            Check(!window.KeyBindings.Any(k => k.CommandParameter as string == "devices"), "Raccourci des émulateurs retiré");
            var developer = new DeveloperToolsWindow(vm, project);
            developer.Show(window); Dispatcher.UIThread.RunJobs();
            Check(developer.GetVisualDescendants().OfType<TabControl>().Single().Items.OfType<TabItem>().All(t => (t.Header as string) != "Débogage"), "Onglet de débogage retiré");
            developer.Close();
            foreach (var header in new[] { "_Affichage", "_Conversations", "_Outils" })
            {
                var mainMenu = menu.Items.OfType<MenuItem>().Single();
                mainMenu.IsSubMenuOpen = true;
                Dispatcher.UIThread.RunJobs();
                var item = mainMenu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, header));
                Check(item.Items.OfType<MenuItem>().Count() <= (header == "_Outils" ? 10 : 8), "Menus courts : " + header);
                item.IsSubMenuOpen = true; Dispatcher.UIThread.RunJobs();
                var popup = item.GetLogicalDescendants().OfType<Popup>().Concat(item.GetVisualDescendants().OfType<Popup>()).FirstOrDefault(p => p.IsOpen);
                if (popup?.Child is { } child && child.Bounds.Width > 0)
                {
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(child.Bounds.Width), (int)Math.Ceiling(child.Bounds.Height)));
                    bitmap.Render(child); bitmap.Save($"artifacts/menu-{header.Replace("_", "")}.png", PngBitmapEncoderOptions.Default);
                }
                item.IsSubMenuOpen = false;
                mainMenu.IsSubMenuOpen = false;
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
            vm.Agents.UseSuggestionCommand.Execute("tests");
            Check(vm.Agents.Prompt.Contains("tests") && vm.Agents.HasNoMessages, "Suggestion sans envoi automatique");
            vm.Agents.Prompt = "";
            var agentPanel = window.GetVisualDescendants().OfType<AgentPanelView>().Single();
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
            void Layout(double width)
            {
                window.Width = width; Dispatcher.UIThread.RunJobs();
                window.Measure(new Size(width, 900)); window.Arrange(new Rect(0, 0, width, 900)); Dispatcher.UIThread.RunJobs();
            }
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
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
