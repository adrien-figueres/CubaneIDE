using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace Cubane.Core.Text.Syntax;

/// <summary>Langage reconnu pour la coloration syntaxique : identifiant, nom affiché et portée TextMate de sa grammaire.</summary>
public sealed record SyntaxLanguage(string Id, string DisplayName, string ScopeName);

/// <summary>
/// Grammaires TextMate de l'éditeur : celles de TextMateSharp (reprises de VS Code), complétées par des grammaires
/// écrites pour Cubane (Kotlin, TOML, Protocol Buffers, GraphQL, HCL, Scala, Haskell, Zig, Elixir, CSV/TSV) et par des correspondances de noms de fichiers
/// (Dockerfile, Makefile, .env…) et d'extensions (.slnx, .resx, .vue…) que TextMateSharp ne connaît pas.
/// Choix du langage, comme pour les icônes : nom de fichier, puis extension la plus longue (« build.gradle.kts » avant « kts »).
/// </summary>
public sealed class SyntaxRegistry : IRegistryOptions
{
    private sealed record OwnGrammar(string Id, string DisplayName, string ScopeName, string Resource);

    private const string ResourcePrefix = "Cubane.Core.Text.Syntax.Grammars.";

    private static readonly OwnGrammar[] OwnGrammars =
    [
        new("kotlin", "Kotlin", "source.kotlin", "kotlin.tmLanguage.json"),
        new("toml", "TOML", "source.toml", "toml.tmLanguage.json"),
        new("proto", "Protocol Buffers", "source.proto", "proto.tmLanguage.json"),
        new("graphql", "GraphQL", "source.graphql", "graphql.tmLanguage.json"),
        new("hcl", "HCL", "source.hcl", "hcl.tmLanguage.json"),
        new("scala", "Scala", "source.scala", "scala.tmLanguage.json"),
        new("haskell", "Haskell", "source.haskell", "haskell.tmLanguage.json"),
        new("zig", "Zig", "source.zig", "zig.tmLanguage.json"),
        new("elixir", "Elixir", "source.elixir", "elixir.tmLanguage.json"),
        new("csv", "CSV", "text.csv", "csv.tmLanguage.json"),
        new("tsv", "TSV", "text.tsv", "tsv.tmLanguage.json"),
    ];

    /// <summary>Noms de fichiers exacts (en minuscules) → identifiant de langage.</summary>
    private static readonly Dictionary<string, string> FileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["dockerfile"] = "dockerfile",
        ["containerfile"] = "dockerfile",
        ["makefile"] = "makefile",
        ["gnumakefile"] = "makefile",
        ["bsdmakefile"] = "makefile",
        ["gemfile"] = "ruby",
        ["rakefile"] = "ruby",
        ["podfile"] = "ruby",
        ["vagrantfile"] = "ruby",
        ["guardfile"] = "ruby",
        ["brewfile"] = "ruby",
        ["fastfile"] = "ruby",
        ["appfile"] = "ruby",
        ["jenkinsfile"] = "groovy",
        ["cargo.lock"] = "toml",
        ["poetry.lock"] = "toml",
        ["uv.lock"] = "toml",
        ["mix.lock"] = "elixir",
        ["pipfile"] = "toml",
        ["pipfile.lock"] = "json",
        ["composer.lock"] = "json",
        [".env"] = "properties",
        [".npmrc"] = "properties",
        [".yarnrc"] = "yaml",
        [".dockerignore"] = "ignore",
        [".npmignore"] = "ignore",
        [".prettierignore"] = "ignore",
        [".eslintignore"] = "ignore",
        [".vscodeignore"] = "ignore",
        [".helmignore"] = "ignore",
        [".gcloudignore"] = "ignore",
        [".prettierrc"] = "json",
        [".stylelintrc"] = "json",
        [".clang-format"] = "yaml",
        [".clang-tidy"] = "yaml",
        ["gradlew"] = "shellscript",
        ["mvnw"] = "shellscript",
    };

    /// <summary>Débuts de noms de fichiers : « Dockerfile.dev », « .env.local »…</summary>
    private static readonly (string Prefix, string Id)[] FileNamePrefixes =
    [
        ("dockerfile.", "dockerfile"),
        ("containerfile.", "dockerfile"),
        (".env.", "properties"),
    ];

    /// <summary>Extensions (avec le point, en minuscules) que TextMateSharp ne connaît pas → identifiant de langage.</summary>
    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".kt"] = "kotlin",
        [".kts"] = "kotlin",
        [".toml"] = "toml",
        [".proto"] = "proto",
        [".graphql"] = "graphql",
        [".graphqls"] = "graphql",
        [".gql"] = "graphql",
        [".tf"] = "hcl",
        [".tfvars"] = "hcl",
        [".hcl"] = "hcl",
        [".nomad"] = "hcl",
        [".scala"] = "scala",
        [".sc"] = "scala",
        [".sbt"] = "scala",
        [".hs"] = "haskell",
        [".lhs"] = "haskell",
        [".hs-boot"] = "haskell",
        [".hsig"] = "haskell",
        [".zig"] = "zig",
        [".zon"] = "zig",
        [".ex"] = "elixir",
        [".exs"] = "elixir",
        [".csv"] = "csv",
        [".tsv"] = "tsv",
        [".tab"] = "tsv",
        // XML sous d'autres extensions (.NET, Android, Apple…).
        [".slnx"] = "xml",
        [".resx"] = "xml",
        [".config"] = "xml",
        [".manifest"] = "xml",
        [".appxmanifest"] = "xml",
        [".vsixmanifest"] = "xml",
        [".vsct"] = "xml",
        [".ruleset"] = "xml",
        [".runsettings"] = "xml",
        [".ps1xml"] = "xml",
        [".plist"] = "xml",
        [".kml"] = "xml",
        [".gpx"] = "xml",
        [".xsl"] = "xsl",
        // Composants web : la grammaire HTML colore le gabarit, les scripts et les styles.
        [".vue"] = "html",
        [".svelte"] = "html",
        [".astro"] = "html",
        [".mts"] = "typescript",
        [".cts"] = "typescript",
        [".jsonl"] = "json",
        [".ndjson"] = "json",
        [".code-workspace"] = "jsonc",
        [".env"] = "properties",
        [".gradle"] = "groovy",
        [".mdx"] = "markdown",
        [".zsh-theme"] = "shellscript",
        [".fish"] = "shellscript",
    };

    private readonly RegistryOptions _builtin;
    private readonly Dictionary<string, Language> _builtinLanguages;

    public SyntaxRegistry(ThemeName defaultTheme = ThemeName.DarkPlus)
    {
        _builtin = new RegistryOptions(defaultTheme);
        _builtinLanguages = new Dictionary<string, Language>(StringComparer.Ordinal);
        foreach (var language in _builtin.GetAvailableLanguages())
            _builtinLanguages.TryAdd(language.Id, language);
    }

    /// <summary>Langages fournis par Cubane en plus de ceux de TextMateSharp.</summary>
    public static IReadOnlyList<SyntaxLanguage> OwnLanguages { get; } =
        OwnGrammars.Select(g => new SyntaxLanguage(g.Id, g.DisplayName, g.ScopeName)).ToArray();

    /// <summary>Thème de couleurs intégré (Dark+, Light+…).</summary>
    public IRawTheme LoadTheme(ThemeName name) => _builtin.LoadTheme(name);

    /// <summary>Langage d'un fichier d'après son nom, ou null (texte brut).</summary>
    public SyntaxLanguage? ForFile(string? path)
    {
        var name = Path.GetFileName(path ?? string.Empty).ToLowerInvariant();
        if (name.Length == 0)
            return null;
        if (FileNames.TryGetValue(name, out var byName))
            return ById(byName);
        foreach (var (prefix, id) in FileNamePrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length)
                return ById(id);
        }
        // « build.gradle.kts » : « .gradle.kts », puis « .kts ».
        for (var dot = name.IndexOf('.'); dot >= 0; dot = name.IndexOf('.', dot + 1))
        {
            var extension = name[dot..];
            if (extension.Length < 2)
                continue;
            if (Extensions.TryGetValue(extension, out var byExtension))
                return ById(byExtension);
            if (BuiltinByExtension(extension) is { } builtin)
                return ById(builtin.Id);
        }
        return null;
    }

    /// <summary>Langage d'après son identifiant (« kotlin », « xml »…), ou null s'il est inconnu.</summary>
    public SyntaxLanguage? ById(string id)
    {
        if (Array.Find(OwnGrammars, g => g.Id == id) is { } own)
            return new SyntaxLanguage(own.Id, own.DisplayName, own.ScopeName);
        if (!_builtinLanguages.TryGetValue(id, out var language))
            return null;
        string? scope;
        try
        {
            scope = _builtin.GetScopeByLanguageId(id);
        }
        catch (Exception)
        {
            scope = null;
        }
        if (string.IsNullOrEmpty(scope))
            return null;
        var display = language.Aliases is { Count: > 0 } aliases ? aliases[0] : language.Id;
        return new SyntaxLanguage(language.Id, display, scope);
    }

    private Language? BuiltinByExtension(string extension)
    {
        try
        {
            return _builtin.GetLanguageByExtension(extension);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Texte d'une grammaire fournie par Cubane, d'après sa portée ; null si la portée n'en fait pas partie.</summary>
    internal static Stream? OpenOwnGrammar(string scopeName)
    {
        var grammar = Array.Find(OwnGrammars, g => g.ScopeName == scopeName);
        return grammar is null ? null : typeof(SyntaxRegistry).Assembly.GetManifestResourceStream(ResourcePrefix + grammar.Resource)
            ?? throw new InvalidOperationException($"Ressource introuvable : {ResourcePrefix + grammar.Resource}");
    }

    // ───────────── IRegistryOptions (lu par TextMate) ─────────────

    public IRawGrammar GetGrammar(string scopeName)
    {
        using var stream = OpenOwnGrammar(scopeName);
        if (stream is null)
            return _builtin.GetGrammar(scopeName);
        using var reader = new StreamReader(stream);
        return GrammarReader.ReadGrammarSync(reader);
    }

    public ICollection<string> GetInjections(string scopeName) => _builtin.GetInjections(scopeName);

    public IRawTheme GetTheme(string scopeName) => _builtin.GetTheme(scopeName);

    public IRawTheme GetDefaultTheme() => _builtin.GetDefaultTheme();
}
