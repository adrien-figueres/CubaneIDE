using System.Text.Json;
using System.Text.Json.Serialization;
using Cubane.Core.Appearance;
using Cubane.Core.Files;

namespace Cubane.Core.Settings;

/// <summary>
/// Charge et enregistre les préférences dans le dossier de configuration de l'utilisateur :
/// %APPDATA%\Cubane sous Windows, $XDG_CONFIG_HOME/cubane (ou ~/.config/cubane) sous Linux.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public SettingsStore(string? directory = null)
    {
        Directory = directory ?? DefaultDirectory();
        FilePath = Path.Combine(Directory, "settings.json");
    }

    public string Directory { get; }
    public string FilePath { get; }

    /// <summary>Message d'erreur si le dernier chargement a échoué (fichier corrompu…), sinon null.</summary>
    public string? LastLoadError { get; private set; }

    /// <summary>Variable d'environnement permettant d'utiliser un autre dossier de configuration (tests, mode portable).</summary>
    public const string ConfigDirectoryVariable = "CUBANE_CONFIG_DIR";

    public static string DefaultDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable(ConfigDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
            return Path.GetFullPath(overridden);

        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Cubane");

        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var root = !string.IsNullOrEmpty(xdg)
            ? xdg
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        return Path.Combine(root, "cubane");
    }

    public AppSettings Load()
    {
        LastLoadError = null;
        if (!File.Exists(FilePath))
            return new AppSettings();

        try
        {
            var json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            return Migrate(settings);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // On ne détruit pas un fichier illisible : il est mis de côté pour diagnostic.
            LastLoadError = $"Préférences illisibles ({ex.Message}). Valeurs par défaut utilisées ; copie conservée en settings.json.bak.";
            try { File.Copy(FilePath, FilePath + ".bak", overwrite: true); } catch (IOException) { }
            return new AppSettings();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        await AtomicFile.WriteAllTextAsync(FilePath, json, ct).ConfigureAwait(false);
    }

    public void Save(AppSettings settings) => SaveAsync(settings).GetAwaiter().GetResult();

    private static AppSettings Migrate(AppSettings settings)
    {
        // La toute première version ne conservait pas la palette précédant « Fêtes 2026 ».
        if (string.Equals(settings.Theme?.Trim(), ThemeCatalog.LegacyHolidaysId, StringComparison.OrdinalIgnoreCase))
            settings.Theme = settings.AutomaticHolidayTheme2026 is null ? ThemeCatalog.DarkId : ThemeCatalog.HolidaysId;
        if (settings.AutomaticHolidayTheme2026 == false)
            settings.SkippedHolidaySeason ??= 2026;
        settings.AutomaticHolidayTheme2026 = null;
        // Version 1 : format initial. Les migrations futures s'ajoutent ici, version par version.
        settings.RecentFolders ??= [];
        settings.OpenFiles ??= [];
        settings.AgentExecutables ??= [];
        settings.TrustedAgentFolders ??= [];
        settings.AgentProviders ??= [];
        settings.DebugBreakpoints ??= [];
        // Version 2 : réglages d'agents par fournisseur (AgentProviders), repris des propriétés à plat.
        if (settings.SchemaVersion < 2 || settings.AgentProviders.Count == 0)
            AgentSettingsRules.MigrateFromSchema1(settings);
        settings.SchemaVersion = AppSettings.CurrentSchemaVersion;
        return settings;
    }
}
