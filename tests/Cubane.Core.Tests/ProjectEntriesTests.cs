using Cubane.Core.Agents;
using Cubane.Core.Projects;
using Cubane.Core.Settings;

namespace Cubane.Core.Tests;

public class ProjectEntriesTests
{
    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\projets" : "/projets";
    private static string Folder(string name) => Path.Combine(Root, name);

    [Fact]
    public void DisplayName_DefaultsToTheFolderName()
    {
        var settings = new AppSettings();
        Assert.Equal("app", ProjectEntries.DisplayName(settings, Folder("app")));
        Assert.Equal("app", ProjectEntries.DisplayName(settings, Folder("app") + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void Rename_StoresANormalizedNameWithoutTouchingTheFolder()
    {
        using var dir = new TempDirectory();
        var settings = new AppSettings();

        Assert.True(ProjectEntries.Rename(settings, dir.Path, "  Mon   projet\n"));

        Assert.Equal("Mon projet", ProjectEntries.DisplayName(settings, dir.Path));
        Assert.True(ProjectEntries.HasCustomName(settings, dir.Path));
        Assert.True(Directory.Exists(dir.Path));
        Assert.Equal(Path.GetFileName(dir.Path), ProjectEntries.FolderName(dir.Path));
    }

    [Fact]
    public void Rename_EmptyOrFolderNameRestoresTheFolderName()
    {
        var settings = new AppSettings();
        var folder = Folder("app");
        ProjectEntries.Rename(settings, folder, "Autre");

        Assert.True(ProjectEntries.Rename(settings, folder, "  "));
        Assert.Equal("app", ProjectEntries.DisplayName(settings, folder));
        Assert.Empty(settings.ProjectNames);

        ProjectEntries.Rename(settings, folder, "Autre");
        Assert.True(ProjectEntries.Rename(settings, folder, "app"));
        Assert.Empty(settings.ProjectNames);
        Assert.False(ProjectEntries.Rename(settings, folder, "app"));
    }

    [Fact]
    public void Rename_ReplacesThePreviousNameAndRejectsTooLongNames()
    {
        var settings = new AppSettings();
        var folder = Folder("app");
        ProjectEntries.Rename(settings, folder, "Un");
        ProjectEntries.Rename(settings, folder + Path.DirectorySeparatorChar, "Deux");

        Assert.Single(settings.ProjectNames);
        Assert.Equal("Deux", ProjectEntries.DisplayName(settings, folder));
        Assert.NotNull(ProjectEntries.ValidateName(new string('a', ProjectEntries.MaxNameLength + 1)));
        Assert.Throws<ArgumentException>(() => ProjectEntries.Rename(settings, folder, new string('a', ProjectEntries.MaxNameLength + 1)));
        Assert.Equal("Deux", ProjectEntries.DisplayName(settings, folder));
    }

    [Fact]
    public void Forget_RemovesTheProjectFromRecentFoldersLastFolderAndNames()
    {
        var settings = new AppSettings();
        var app = Folder("app");
        var other = Folder("autre");
        settings.AddRecentFolder(other);
        settings.AddRecentFolder(app);
        settings.LastFolder = app;
        ProjectEntries.Rename(settings, app, "Nom");
        ProjectEntries.Rename(settings, other, "Garde");

        ProjectEntries.Forget(settings, app + Path.DirectorySeparatorChar);

        Assert.Equal([other], settings.RecentFolders);
        Assert.Null(settings.LastFolder);
        Assert.Equal("Garde", ProjectEntries.DisplayName(settings, other));
        Assert.Equal("app", ProjectEntries.DisplayName(settings, app));
    }

    [Fact]
    public async Task ProjectNames_ArePersistedWithTheSettings()
    {
        using var dir = new TempDirectory();
        var settings = new AppSettings();
        ProjectEntries.Rename(settings, Folder("app"), "Nom choisi");
        await new SettingsStore(dir.Path).SaveAsync(settings);

        Assert.Equal("Nom choisi", ProjectEntries.DisplayName(new SettingsStore(dir.Path).Load(), Folder("app")));
    }
}

public class ProjectDeletionTests
{
    private static readonly string Project = OperatingSystem.IsWindows() ? @"C:\projets\app" : "/projets/app";
    private static readonly string Other = OperatingSystem.IsWindows() ? @"C:\projets\autre" : "/projets/autre";

    private static AgentSessionRecord Session(string id, string folder, string? parent = null, bool standalone = false) =>
        new() { Id = id, WorkingDirectory = folder, ParentSessionId = parent, IsStandalone = standalone, ProviderId = "claude-code", Title = id };

    [Fact]
    public void Plan_TakesEveryConversationOfTheProjectOnly()
    {
        var sessions = new[]
        {
            Session("a", Project), Session("b", Project, parent: "a"), Session("c", Project + Path.DirectorySeparatorChar),
            Session("x", Other), Session("h", Project, standalone: true), Session("a", Project),
        };

        var plan = AgentSessionOperations.PlanProjectDeletion(sessions, Project);

        Assert.Equal(["a", "b", "c"], plan.Sessions.Select(s => s.Id));
        Assert.True(plan.CanDelete);
    }

    [Fact]
    public void Plan_ReportsRunningConversationsAndDeleteRefusesThem()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var plan = AgentSessionOperations.PlanProjectDeletion([Session("a", Project), Session("b", Project)], Project, id => id == "b");

        Assert.False(plan.CanDelete);
        Assert.Equal(["b"], plan.Running.Select(s => s.Id));
        Assert.Throws<InvalidOperationException>(() => AgentSessionOperations.DeleteProject(store, plan));
    }

    [Fact]
    public async Task DeleteProject_RemovesTheProjectHistoryAndKeepsTheRest()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        foreach (var s in new[] { Session("a", Project), Session("b", Project, parent: "a"), Session("x", Other), Session("h", Project, standalone: true) })
            await store.SaveAsync(s);

        var plan = AgentSessionOperations.PlanProjectDeletion(store.List(), Project);
        var deleted = AgentSessionOperations.DeleteProject(store, plan);

        Assert.Equal(["a", "b"], deleted.Order());
        Assert.Empty(store.List(Project));
        Assert.NotNull(store.Load("x"));
        Assert.NotNull(store.Load("h"));
    }

    [Fact]
    public void Folders_AreValidatedStoredAndRemovedPerProject()
    {
        using var dir = new TempDirectory();
        var project = Directory.CreateDirectory(dir.File("projet")).FullName;
        var shared = Directory.CreateDirectory(dir.File("partage")).FullName;
        var settings = new AppSettings();

        Assert.Empty(ProjectEntries.Folders(settings, project));
        Assert.NotNull(ProjectEntries.ValidateFolder(settings, project, null));
        Assert.NotNull(ProjectEntries.ValidateFolder(settings, project, "relatif"));
        Assert.NotNull(ProjectEntries.ValidateFolder(settings, project, dir.File("absent")));
        Assert.NotNull(ProjectEntries.ValidateFolder(settings, project, project + Path.DirectorySeparatorChar));

        ProjectEntries.AddFolder(settings, project + Path.DirectorySeparatorChar, shared + Path.DirectorySeparatorChar);
        Assert.Equal([shared], ProjectEntries.Folders(settings, project));
        Assert.NotNull(ProjectEntries.ValidateFolder(settings, project, shared));
        Assert.Throws<ArgumentException>(() => ProjectEntries.AddFolder(settings, project, shared));
        Assert.Empty(ProjectEntries.Folders(settings, shared));

        Assert.True(ProjectEntries.RemoveFolder(settings, project, shared));
        Assert.False(ProjectEntries.RemoveFolder(settings, project, shared));
        Assert.Empty(settings.ProjectFolders);
        Assert.True(Directory.Exists(shared));
    }

    [Fact]
    public void Forget_AlsoForgetsTheProjectFolders()
    {
        using var dir = new TempDirectory();
        var project = Directory.CreateDirectory(dir.File("projet")).FullName;
        var settings = new AppSettings { RecentFolders = [project] };
        ProjectEntries.AddFolder(settings, project, Directory.CreateDirectory(dir.File("partage")).FullName);

        ProjectEntries.Forget(settings, project);

        Assert.Empty(settings.ProjectFolders);
    }

    [Fact]
    public void ForTurn_AddsProjectFoldersAfterTheConversationOnesExceptOutOfProject()
    {
        using var dir = new TempDirectory();
        var project = Directory.CreateDirectory(dir.File("projet")).FullName;
        var own = Directory.CreateDirectory(dir.File("propre")).FullName;
        var shared = Directory.CreateDirectory(dir.File("partage")).FullName;
        var record = new AgentSessionRecord { WorkingDirectory = project, AdditionalDirectories = [own] };

        var (existing, missing) = ConversationFolders.ForTurn(record, [shared, own, project, dir.File("absent")]);
        Assert.Equal([own, shared], existing);
        Assert.Equal([dir.File("absent")], missing);

        record.IsStandalone = true;
        Assert.Equal([own], ConversationFolders.ForTurn(record, [shared]).Existing);
    }

    [Fact]
    public void Rename_AcceptsEmojisAndCountsThemAsOneCharacter()
    {
        using var dir = new TempDirectory();
        var settings = new AppSettings();

        Assert.True(ProjectEntries.Rename(settings, dir.Path, "🚀 Site vitrine 👨‍👩‍👧"));
        Assert.Equal("🚀 Site vitrine 👨‍👩‍👧", ProjectEntries.DisplayName(settings, dir.Path));

        var eighty = string.Concat(Enumerable.Repeat("🇫🇷", ProjectEntries.MaxNameLength));
        Assert.Null(ProjectEntries.ValidateName(eighty));
        Assert.NotNull(ProjectEntries.ValidateName(eighty + "a"));
        Assert.All(ProjectEntries.SuggestedEmojis, e => Assert.Equal(1, ProjectEntries.VisibleLength(e)));
    }
}
