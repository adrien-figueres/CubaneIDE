using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Cubane.Core.Files;

namespace Cubane.Core.Projects;

[JsonConverter(typeof(JsonStringEnumConverter<CommandGroup>))]
public enum CommandGroup
{
    Build,
    Test,
    Run,
    Other,
}

/// <summary>Commande de développement d'un projet (compilation, tests, lancement…).</summary>
public sealed record ProjectCommand
{
    public required string Name { get; init; }
    /// <summary>Ligne de commande passée au shell du système.</summary>
    public required string CommandLine { get; init; }
    /// <summary>Courte description facultative, personnalisable dans commands.json.</summary>
    public string? Description { get; init; }
    /// <summary>Dossier d'exécution relatif au projet (vide : racine).</summary>
    public string WorkingDirectory { get; init; } = string.Empty;
    public CommandGroup Group { get; init; } = CommandGroup.Other;
    /// <summary>Origine affichée : fichier du projet ou fichier ayant permis la détection.</summary>
    public required string Source { get; init; }
    public bool IsUserDefined { get; init; }

    public string ResolveWorkingDirectory(string projectRoot) =>
        string.IsNullOrWhiteSpace(WorkingDirectory) ? projectRoot : Path.GetFullPath(Path.Combine(projectRoot, WorkingDirectory));
}

/// <summary>Résultat du chargement des commandes d'un projet.</summary>
public sealed record ProjectCommandSet(IReadOnlyList<ProjectCommand> Commands, string? ConfigError, bool HasConfigFile);

/// <summary>
/// Commandes d'un projet : fichier <c>.cubane/commands.json</c> (prioritaire) et commandes détectées à partir des
/// fichiers de construction courants. La détection ne lance rien ; l'exécution reste une action de l'utilisateur.
/// </summary>
public static partial class ProjectCommands
{
    public const string ConfigFolder = ".cubane";
    public const string ConfigFileName = "commands.json";
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string ConfigPath(string root) => Path.Combine(root, ConfigFolder, ConfigFileName);

    public static ProjectCommandSet Load(string root)
    {
        var commands = new List<ProjectCommand>();
        string? error = null;
        var configPath = ConfigPath(root);
        var hasConfig = File.Exists(configPath);
        if (hasConfig)
        {
            try
            {
                var file = JsonSerializer.Deserialize<CommandsFile>(File.ReadAllText(configPath), JsonOptions);
                if (file is null)
                    error = "fichier vide";
                else if (file.SchemaVersion > CurrentSchemaVersion)
                    error = $"version de schéma {file.SchemaVersion} non prise en charge (maximum {CurrentSchemaVersion})";
                else
                {
                    foreach (var c in file.Commands ?? [])
                    {
                        if (string.IsNullOrWhiteSpace(c.Name) || string.IsNullOrWhiteSpace(c.Command))
                        {
                            error = "chaque commande doit avoir un « name » et une « command »";
                            continue;
                        }
                        commands.Add(new ProjectCommand
                        {
                            Name = c.Name.Trim(),
                            CommandLine = c.Command.Trim(),
                            Description = c.Description?.Trim(),
                            WorkingDirectory = c.Cwd?.Trim() ?? string.Empty,
                            Group = c.Group,
                            Source = $"{ConfigFolder}/{ConfigFileName}",
                            IsUserDefined = true,
                        });
                    }
                }
            }
            catch (JsonException ex)
            {
                // Le message de System.Text.Json est en anglais : on ne garde que la position.
                error = ex.LineNumber is { } line
                    ? $"JSON invalide à la ligne {line + 1}, colonne {(ex.BytePositionInLine ?? 0) + 1}" +
                      (string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? string.Empty : $" (élément {ex.Path})")
                    : "JSON invalide";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error = $"lecture impossible : {ex.Message}";
            }
        }

        // Les commandes détectées dont le nom est déjà défini par le fichier du projet sont masquées.
        var names = commands.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        commands.AddRange(Detect(root).Where(c => !names.Contains(c.Name)));
        return new ProjectCommandSet(commands, error, hasConfig);
    }

    /// <summary>Crée <c>.cubane/commands.json</c> à partir des commandes données ; ne remplace jamais un fichier existant.</summary>
    public static bool CreateConfig(string root, IEnumerable<ProjectCommand> commands)
    {
        var path = ConfigPath(root);
        if (File.Exists(path))
            return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var file = new CommandsFile
        {
            SchemaVersion = CurrentSchemaVersion,
            Commands = commands.Select(c => new CommandEntry
            {
                Name = c.Name,
                Command = c.CommandLine,
                Description = Describe(c),
                Cwd = string.IsNullOrEmpty(c.WorkingDirectory) ? null : c.WorkingDirectory,
                Group = c.Group,
            }).ToList(),
        };
        // FileMode.CreateNew : échoue plutôt que d'écraser si le fichier est apparu entre-temps.
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(stream, file, JsonOptions);
        return true;
    }

    // ───────────── Détection ─────────────

    public static IReadOnlyList<ProjectCommand> Detect(string root)
    {
        var result = new List<ProjectCommand>();
        if (!Directory.Exists(root))
            return result;
        DetectNode(root, result);
        DetectDotNet(root, result);
        DetectGradle(root, result);
        if (File.Exists(Path.Combine(root, "Cargo.toml")))
        {
            Add(result, "cargo build", "cargo build", CommandGroup.Build, "Cargo.toml");
            Add(result, "cargo test", "cargo test", CommandGroup.Test, "Cargo.toml");
            Add(result, "cargo run", "cargo run", CommandGroup.Run, "Cargo.toml");
        }
        if (File.Exists(Path.Combine(root, "go.mod")))
        {
            Add(result, "go build", "go build ./...", CommandGroup.Build, "go.mod");
            Add(result, "go test", "go test ./...", CommandGroup.Test, "go.mod");
            Add(result, "go run", "go run .", CommandGroup.Run, "go.mod");
        }
        DetectMake(root, result);
        DetectPython(root, result);
        if (File.Exists(Path.Combine(root, "CMakeLists.txt")))
        {
            Add(result, "cmake configurer", "cmake -S . -B build", CommandGroup.Build, "CMakeLists.txt");
            Add(result, "cmake compiler", "cmake --build build", CommandGroup.Build, "CMakeLists.txt");
        }
        return result;
    }

    /// <summary>Décrit les commandes détectées sans deviner le comportement des scripts du projet.</summary>
    public static string Describe(ProjectCommand command)
    {
        if (!string.IsNullOrWhiteSpace(command.Description))
            return command.Description.Trim();
        if (command.IsUserDefined)
            return $"Exécute la commande personnalisée « {command.Name} ».";

        if (command.Source == "package.json")
        {
            var action = command.Name[(command.Name.IndexOf(' ') + 1)..];
            return action == "install"
                ? "Installe les dépendances JavaScript du projet."
                : $"Exécute le script « {action} » défini dans package.json.";
        }
        return command.Name switch
        {
            "dotnet build" => "Compile les projets .NET et leurs dépendances.",
            "dotnet test" => "Compile les projets de tests .NET et exécute leurs tests.",
            "cargo build" => "Compile le projet Rust et ses dépendances.",
            "cargo test" => "Exécute les tests du projet Rust.",
            "cargo run" => "Compile puis lance le programme Rust.",
            "go build" => "Compile tous les paquets Go du projet.",
            "go test" => "Exécute les tests de tous les paquets Go du projet.",
            "go run" => "Compile puis lance le programme Go du dossier courant.",
            "gradle build" => "Construit le projet Gradle avec ses vérifications.",
            "gradle test" => "Exécute les tests du projet Gradle.",
            "gradle assembleDebug" => "Génère les APK Android de débogage.",
            "gradle installDebug" => "Installe la version de débogage sur les appareils Android connectés.",
            "cmake configurer" => "Prépare la compilation CMake dans le dossier build.",
            "cmake compiler" => "Compile le projet CMake configuré dans le dossier build.",
            "pip install" => "Installe les dépendances Python de requirements.txt.",
            "pytest" => "Exécute les tests Python avec pytest.",
            "python manage.py" => "Démarre le serveur de développement Django.",
            _ when command.Name.StartsWith("dotnet run ", StringComparison.Ordinal) =>
                $"Compile puis lance le projet .NET « {command.Name[11..]} ».",
            _ when command.Name.StartsWith("python ", StringComparison.Ordinal) =>
                $"Lance le script Python « {command.Source} ».",
            _ when command.Name.StartsWith("make ", StringComparison.Ordinal) =>
                $"Exécute la cible « {command.Name[5..]} » définie dans {command.Source}.",
            _ => $"Exécute la commande « {command.Name} » du projet.",
        };
    }

    private static void Add(List<ProjectCommand> list, string name, string command, CommandGroup group, string source, string cwd = "")
    {
        if (list.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
            return;
        list.Add(new ProjectCommand { Name = name, CommandLine = command, Group = group, Source = source, WorkingDirectory = cwd });
    }

    private static void DetectNode(string root, List<ProjectCommand> result)
    {
        var path = Path.Combine(root, "package.json");
        if (!File.Exists(path))
            return;
        var runner = File.Exists(Path.Combine(root, "pnpm-lock.yaml")) ? "pnpm"
            : File.Exists(Path.Combine(root, "yarn.lock")) ? "yarn"
            : File.Exists(Path.Combine(root, "bun.lockb")) || File.Exists(Path.Combine(root, "bun.lock")) ? "bun"
            : "npm";
        Add(result, $"{runner} install", $"{runner} install", CommandGroup.Other, "package.json");
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("scripts", out var scripts) || scripts.ValueKind != JsonValueKind.Object)
                return;
            foreach (var script in scripts.EnumerateObject())
            {
                // Les clés du manifeste sont des données, jamais du code shell ni des options du runner.
                if (!SafeScriptName().IsMatch(script.Name))
                    continue;
                var command = runner == "yarn" ? $"yarn {script.Name}" : $"{runner} run {script.Name}";
                Add(result, $"{runner} {script.Name}", command, GroupFromName(script.Name), "package.json");
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // package.json illisible : seule l'installation est proposée
        }
    }

    private static CommandGroup GroupFromName(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("test") || n.Contains("lint") || n.Contains("check"))
            return CommandGroup.Test;
        if (n.Contains("build") || n.Contains("compile") || n.Contains("bundle"))
            return CommandGroup.Build;
        if (n is "start" or "dev" or "serve" or "preview" or "watch" || n.StartsWith("dev:") || n.StartsWith("start:") || n.StartsWith("serve"))
            return CommandGroup.Run;
        return CommandGroup.Other;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9:_.-]*\z")]
    private static partial Regex SafeScriptName();

    private static string? QuoteProjectPath(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // cmd développe %VAR% même entre guillemets ; ! dépend de son mode d'expansion.
            if (path.IndexOfAny(['"', '%', '!', '\r', '\n', '\0']) >= 0)
                return null;
            return "\"" + path + "\"";
        }
        return "\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("$", "\\$").Replace("`", "\\`") + "\"";
    }

    private static void DetectDotNet(string root, List<ProjectCommand> result)
    {
        var solution = Directory.EnumerateFiles(root, "*.slnx").Concat(Directory.EnumerateFiles(root, "*.sln")).FirstOrDefault();
        var projects = FindFiles(root, "*.csproj", maxDepth: 3).Concat(FindFiles(root, "*.fsproj", maxDepth: 3)).ToList();
        if (solution is null && projects.Count == 0)
            return;
        var source = solution is not null ? Path.GetFileName(solution) : Path.GetRelativePath(root, projects[0]);
        Add(result, "dotnet build", "dotnet build", CommandGroup.Build, source);
        Add(result, "dotnet test", "dotnet test", CommandGroup.Test, source);
        foreach (var project in projects.Where(IsExecutableProject).Take(10))
        {
            var relative = Path.GetRelativePath(root, project);
            var name = Path.GetFileNameWithoutExtension(project);
            if (QuoteProjectPath(relative) is { } quoted)
                Add(result, $"dotnet run {name}", $"dotnet run --project {quoted}", CommandGroup.Run, relative);
        }
    }

    private static bool IsExecutableProject(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            return ExeOutputType().IsMatch(text) || text.Contains("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"<OutputType>\s*(Win)?Exe\s*</OutputType>", RegexOptions.IgnoreCase)]
    private static partial Regex ExeOutputType();

    private static void DetectGradle(string root, List<ProjectCommand> result)
    {
        var hasWrapper = File.Exists(Path.Combine(root, "gradlew")) || File.Exists(Path.Combine(root, "gradlew.bat"));
        var buildFile = new[] { "build.gradle.kts", "build.gradle", "settings.gradle.kts", "settings.gradle" }.FirstOrDefault(f => File.Exists(Path.Combine(root, f)));
        if (!hasWrapper && buildFile is null)
            return;
        var gradle = hasWrapper ? (OperatingSystem.IsWindows() ? "gradlew.bat" : "./gradlew") : "gradle";
        var source = hasWrapper ? "gradlew" : buildFile!;
        var isAndroid = IsAndroid(root);
        Add(result, "gradle build", $"{gradle} build", CommandGroup.Build, source);
        Add(result, "gradle test", $"{gradle} test", CommandGroup.Test, source);
        if (isAndroid)
        {
            Add(result, "gradle assembleDebug", $"{gradle} assembleDebug", CommandGroup.Build, source);
            Add(result, "gradle installDebug", $"{gradle} installDebug", CommandGroup.Run, source);
        }
    }

    /// <summary>
    /// Projet Android : script Gradle utilisant le plugin Android (y compris via un catalogue de versions),
    /// manifeste Android dans un module, ou projet .NET ciblant Android. Ne lit que les premiers niveaux du dossier.
    /// </summary>
    public static bool IsAndroid(string root)
    {
        if (!Directory.Exists(root))
            return false;
        return FindFiles(root, "build.gradle*", maxDepth: 2).Any(f => AndroidGradle().IsMatch(SafeRead(f)))
               || FindFiles(root, "AndroidManifest.xml", maxDepth: 4).Any()
               || FindFiles(root, "*.csproj", maxDepth: 3).Any(f => AndroidTargetFramework().IsMatch(SafeRead(f)));
    }

    [GeneratedRegex(@"com\.android\.|plugins\.android\.|^\s*android\s*\{", RegexOptions.Multiline)]
    private static partial Regex AndroidGradle();

    [GeneratedRegex(@"<TargetFrameworks?>[^<]*-android", RegexOptions.IgnoreCase)]
    private static partial Regex AndroidTargetFramework();

    [GeneratedRegex(@"^([A-Za-z0-9][A-Za-z0-9_.\-/]*)\s*:(?!=)", RegexOptions.Multiline)]
    private static partial Regex MakeTarget();

    private static void DetectMake(string root, List<ProjectCommand> result)
    {
        var path = new[] { "Makefile", "makefile", "GNUmakefile" }.Select(f => Path.Combine(root, f)).FirstOrDefault(File.Exists);
        if (path is null)
            return;
        foreach (var target in MakeTarget().Matches(SafeRead(path)).Select(m => m.Groups[1].Value).Where(t => !t.Contains('%') && !t.StartsWith('.')).Distinct().Take(15))
            Add(result, $"make {target}", $"make {target}", GroupFromName(target), Path.GetFileName(path));
    }

    private static void DetectPython(string root, List<ProjectCommand> result)
    {
        var pyproject = Path.Combine(root, "pyproject.toml");
        var hasPytest = File.Exists(Path.Combine(root, "pytest.ini")) || (File.Exists(pyproject) && SafeRead(pyproject).Contains("pytest", StringComparison.Ordinal))
                        || Directory.Exists(Path.Combine(root, "tests"));
        var isPython = File.Exists(pyproject) || File.Exists(Path.Combine(root, "requirements.txt")) || File.Exists(Path.Combine(root, "setup.py"));
        if (!isPython)
            return;
        var python = OperatingSystem.IsWindows() ? "python" : "python3";
        var source = File.Exists(pyproject) ? "pyproject.toml" : File.Exists(Path.Combine(root, "requirements.txt")) ? "requirements.txt" : "setup.py";
        if (File.Exists(Path.Combine(root, "requirements.txt")))
            Add(result, "pip install", $"{python} -m pip install -r requirements.txt", CommandGroup.Other, "requirements.txt");
        if (hasPytest)
            Add(result, "pytest", $"{python} -m pytest", CommandGroup.Test, source);
        foreach (var entry in new[] { "main.py", "app.py", "manage.py" }.Where(f => File.Exists(Path.Combine(root, f))))
            Add(result, $"python {entry}", entry == "manage.py" ? $"{python} manage.py runserver" : $"{python} {entry}", CommandGroup.Run, entry);
    }

    private static string SafeRead(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Length > 1_000_000 ? string.Empty : File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static IEnumerable<string> FindFiles(string root, string pattern, int maxDepth)
    {
        var pending = new Queue<(string Dir, int Depth)>();
        pending.Enqueue((root, 0));
        while (pending.Count > 0)
        {
            var (dir, depth) = pending.Dequeue();
            string[] files, dirs;
            try
            {
                files = Directory.GetFiles(dir, pattern);
                dirs = depth < maxDepth ? Directory.GetDirectories(dir) : [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var f in files.Order(StringComparer.OrdinalIgnoreCase))
                yield return f;
            foreach (var d in dirs.Order(StringComparer.OrdinalIgnoreCase))
                if (!FileSearch.DefaultExcludedDirectories.Contains(Path.GetFileName(d)) && !Path.GetFileName(d).StartsWith('.'))
                    pending.Enqueue((d, depth + 1));
        }
    }

    private sealed class CommandsFile
    {
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public List<CommandEntry>? Commands { get; set; }
    }

    private sealed class CommandEntry
    {
        public string? Name { get; set; }
        public string? Command { get; set; }
        public string? Description { get; set; }
        public string? Cwd { get; set; }
        public CommandGroup Group { get; set; } = CommandGroup.Other;
    }
}
