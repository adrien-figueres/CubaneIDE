using Cubane.Core.Projects;

namespace Cubane.Core.Tests;

public class ProjectCommandDetectionTests
{
    [Fact]
    public void Node_ScriptsAreDetected_WithRunnerFromLockFile_AndGrouped()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("package.json"), """{ "scripts": { "dev": "vite", "build": "vite build", "test": "vitest" } }""");
        File.WriteAllText(dir.File("pnpm-lock.yaml"), "");

        var commands = ProjectCommands.Detect(dir.Path);

        Assert.Contains(commands, c => c.Name == "pnpm install");
        var dev = Assert.Single(commands, c => c.Name == "pnpm dev");
        Assert.Equal("pnpm run dev", dev.CommandLine);
        Assert.Equal(CommandGroup.Run, dev.Group);
        Assert.Equal(CommandGroup.Build, commands.Single(c => c.Name == "pnpm build").Group);
        Assert.Equal(CommandGroup.Test, commands.Single(c => c.Name == "pnpm test").Group);
    }

    [Fact]
    public void DotNet_BuildTestAndRunForExecutableProjects()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("App.slnx"), "<Solution />");
        Directory.CreateDirectory(dir.File("src"));
        Directory.CreateDirectory(Path.Combine(dir.Path, "src", "App"));
        Directory.CreateDirectory(Path.Combine(dir.Path, "src", "Lib"));
        File.WriteAllText(Path.Combine(dir.Path, "src", "App", "App.csproj"), "<Project><PropertyGroup><OutputType>WinExe</OutputType></PropertyGroup></Project>");
        File.WriteAllText(Path.Combine(dir.Path, "src", "Lib", "Lib.csproj"), "<Project />");

        var commands = ProjectCommands.Detect(dir.Path);

        Assert.Contains(commands, c => c.Name == "dotnet build" && c.Source == "App.slnx");
        Assert.Contains(commands, c => c.Name == "dotnet test");
        var run = Assert.Single(commands, c => c.Group == CommandGroup.Run);
        Assert.Equal($"dotnet run --project \"{Path.Combine("src", "App", "App.csproj")}\"", run.CommandLine);
    }

    [Fact]
    public void Gradle_AndroidProjectGetsAssembleAndInstall_WithWrapper()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("gradlew"), "");
        Directory.CreateDirectory(dir.File("app"));
        File.WriteAllText(Path.Combine(dir.Path, "app", "build.gradle.kts"), "plugins { id(\"com.android.application\") }");

        var commands = ProjectCommands.Detect(dir.Path);

        var gradle = OperatingSystem.IsWindows() ? "gradlew.bat" : "./gradlew";
        Assert.Contains(commands, c => c.CommandLine == $"{gradle} installDebug" && c.Group == CommandGroup.Run);
        Assert.Contains(commands, c => c.CommandLine == $"{gradle} assembleDebug");
    }

    [Fact]
    public void IsAndroid_DetectsVersionCatalogPlugin()
    {
        using var dir = new TempDirectory();
        Directory.CreateDirectory(dir.File("app"));
        File.WriteAllText(Path.Combine(dir.Path, "app", "build.gradle.kts"), "plugins { alias(libs.plugins.android.application) }");

        Assert.True(ProjectCommands.IsAndroid(dir.Path));
    }

    [Fact]
    public void IsAndroid_DetectsManifestInSubProject()
    {
        using var dir = new TempDirectory();
        var main = Path.Combine(dir.Path, "android", "app", "src", "main");
        Directory.CreateDirectory(main);
        File.WriteAllText(Path.Combine(main, "AndroidManifest.xml"), "<manifest />");

        Assert.True(ProjectCommands.IsAndroid(dir.Path));
    }

    [Fact]
    public void IsAndroid_DetectsDotNetAndroidTarget()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("App.csproj"), "<Project><PropertyGroup><TargetFrameworks>net10.0-android;net10.0-ios</TargetFrameworks></PropertyGroup></Project>");

        Assert.True(ProjectCommands.IsAndroid(dir.Path));
    }

    [Fact]
    public void IsAndroid_FalseForOtherProjects()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("build.gradle.kts"), "plugins { kotlin(\"jvm\") }");
        File.WriteAllText(dir.File("App.csproj"), "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");

        Assert.False(ProjectCommands.IsAndroid(dir.Path));
        Assert.False(ProjectCommands.IsAndroid(Path.Combine(dir.Path, "absent")));
    }

    [Fact]
    public void Makefile_TargetsAreDetected_ButNotVariablesOrSpecialTargets()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("Makefile"), "CC := gcc\n.PHONY: all\nall: build\nbuild:\n\tgcc main.c\ntest: build\n\t./a.out\n%.o: %.c\n");

        var names = ProjectCommands.Detect(dir.Path).Select(c => c.Name).ToList();

        Assert.Equal(["make all", "make build", "make test"], names);
    }

    [Fact]
    public void EmptyFolder_HasNoCommands()
    {
        using var dir = new TempDirectory();
        Assert.Empty(ProjectCommands.Detect(dir.Path));
    }
}

public class ProjectCommandFileTests
{
    [Fact]
    public void ConfigFile_OverridesDetectedCommandsWithSameName_AndIsNeverOverwritten()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("package.json"), """{ "scripts": { "dev": "vite" } }""");
        var detected = ProjectCommands.Detect(dir.Path);

        Assert.True(ProjectCommands.CreateConfig(dir.Path, detected));
        Assert.False(ProjectCommands.CreateConfig(dir.Path, []));

        File.WriteAllText(ProjectCommands.ConfigPath(dir.Path), """
            {
              // commentaires acceptés
              "schemaVersion": 1,
              "commands": [
                { "name": "npm dev", "command": "npm run dev -- --port 4000", "group": "run" },
                { "name": "Lint", "command": "npx eslint .", "cwd": "web", "group": "test" },
              ]
            }
            """);
        var set = ProjectCommands.Load(dir.Path);

        Assert.Null(set.ConfigError);
        Assert.True(set.HasConfigFile);
        var dev = Assert.Single(set.Commands, c => c.Name == "npm dev");
        Assert.True(dev.IsUserDefined);
        Assert.Equal("npm run dev -- --port 4000", dev.CommandLine);
        var lint = set.Commands.Single(c => c.Name == "Lint");
        Assert.Equal(Path.Combine(dir.Path, "web"), lint.ResolveWorkingDirectory(dir.Path));
        Assert.Contains(set.Commands, c => c.Name == "npm install" && !c.IsUserDefined);
    }

    [Fact]
    public void CreatedConfig_RoundTripsGroups()
    {
        using var dir = new TempDirectory();
        ProjectCommands.CreateConfig(dir.Path, [new ProjectCommand { Name = "b", CommandLine = "make", Group = CommandGroup.Build, Source = "x" }]);
        Assert.Equal(CommandGroup.Build, ProjectCommands.Load(dir.Path).Commands.Single().Group);
    }

    [Fact]
    public void CreatedConfig_PreservesDescriptionsForDetectedAndCustomCommands()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("App.slnx"), "<Solution />");
        var commands = ProjectCommands.Detect(dir.Path).Append(new ProjectCommand
        {
            Name = "Documentation", CommandLine = "./docs.sh", Source = "custom",
            Description = "Génère la documentation du projet.",
        }).ToList();

        Assert.True(ProjectCommands.CreateConfig(dir.Path, commands));
        var loaded = ProjectCommands.Load(dir.Path);

        Assert.Null(loaded.ConfigError);
        foreach (var command in commands)
            Assert.Equal(ProjectCommands.Describe(command), ProjectCommands.Describe(loaded.Commands.Single(c => c.Name == command.Name)));
    }

    [Fact]
    public void CustomCommandWithoutDescription_DoesNotInferBehaviorFromItsName()
    {
        var command = new ProjectCommand
        {
            Name = "dotnet build", CommandLine = "echo hello", Source = ".cubane/commands.json", IsUserDefined = true,
        };

        Assert.Contains("personnalisée", ProjectCommands.Describe(command));
        Assert.Equal("Affiche un message.", ProjectCommands.Describe(command with { Description = " Affiche un message. " }));
    }

    [Fact]
    public void InvalidConfig_IsReported_AndDetectionStillWorks()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("go.mod"), "module x");
        Directory.CreateDirectory(dir.File(ProjectCommands.ConfigFolder));
        File.WriteAllText(ProjectCommands.ConfigPath(dir.Path), "{ pas du json");

        var set = ProjectCommands.Load(dir.Path);

        Assert.StartsWith("JSON invalide à la ligne 1", set.ConfigError);
        Assert.Contains(set.Commands, c => c.Name == "go build");
    }
}

public class CommandRunTests
{
    [Fact]
    public async Task Run_StreamsOutput_DetectsLocalUrl_AndReportsExitCode()
    {
        using var dir = new TempDirectory();
        var lines = new List<string>();
        var urls = new List<string>();
        var command = new ProjectCommand
        {
            Name = "serveur",
            CommandLine = "echo Serveur prêt sur http://0.0.0.0:5173/ && echo fin && exit 3",
            Source = "test",
        };

        using var run = CommandRun.Start(command, dir.Path,
            (line, _) => { lock (lines) lines.Add(line); },
            url => { lock (urls) urls.Add(url); });
        var code = await run.Completion.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(3, code);
        lock (lines)
            Assert.Contains(lines, l => l.Contains("fin"));
        lock (urls)
            Assert.Contains("http://localhost:5173/", urls);
    }

    [Fact]
    public void FindLocalUrls_NormalizesAndStripsTrailingPunctuation()
    {
        var text = CommandRun.StripAnsi("\u001b[32m➜\u001b[0m  Local:   http://localhost:5173/, réseau http://0.0.0.0:8080.");
        Assert.Equal(["http://localhost:5173/", "http://localhost:8080"], CommandRun.FindLocalUrls(text));
        Assert.Empty(CommandRun.FindLocalUrls("https://example.com:443"));
    }

    [Fact]
    public async Task Stop_KillsLongRunningCommand()
    {
        using var dir = new TempDirectory();
        var command = new ProjectCommand
        {
            Name = "long",
            CommandLine = OperatingSystem.IsWindows() ? "ping -n 30 127.0.0.1 >nul" : "sleep 30",
            Source = "test",
        };
        using var run = CommandRun.Start(command, dir.Path);
        await Task.Delay(300);
        Assert.True(run.IsRunning);
        run.Stop();
        await run.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(run.IsRunning);
        Assert.True(run.StopRequested);
    }
}
