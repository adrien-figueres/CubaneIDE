namespace Cubane.Core.Files;

/// <summary>Déclaration des capacités ; ne change jamais le choix par défaut de l'utilisateur.</summary>
public static class WindowsFileAssociations
{
    public const string SuggestedExtensions = ".txt .ini .json .jsonc .log .md .csv .tsv .xml .yaml .yml .toml .cfg .conf .config .properties .cs .csproj .sln .xaml .axaml .js .jsx .ts .tsx .html .htm .css .scss .py .java .kt .kts .c .h .cpp .hpp .rs .go .php .sql .sh .ps1 .bat .cmd";
    public const string ProgId = "Cubane.TextFile";
    public const string CapabilitiesPath = @"Software\Cubane\Capabilities";
    public const string SettingsUri = "ms-settings:defaultapps?registeredAppUser=Cubane";

    public static string[] ParseExtensions(string input)
    {
        var extensions = input.Split([' ', '\t', '\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal).ToArray();
        if (extensions.Length == 0 || extensions.Length > 200 || extensions.Any(e => e.Length is < 2 or > 32
                || !e[1..].All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '+')))
            throw new ArgumentException("Indiquez de 1 à 200 extensions simples, par exemple .txt .ini .json.");
        return extensions;
    }

    public static IReadOnlyList<AssociationValue> CreateRegistration(string executable, string extensions)
    {
        if (!Path.IsPathFullyQualified(executable) || !executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || executable.IndexOfAny(['"', '\r', '\n', '\0']) >= 0)
            throw new ArgumentException("Le chemin de Cubane.exe doit être absolu.");
        var parsed = ParseExtensions(extensions);
        var command = $"\"{executable}\" \"%1\"";
        var icon = $"\"{executable}\",0";
        List<AssociationValue> values =
        [
            new(@"Software\RegisteredApplications", "Cubane", CapabilitiesPath),
            new(CapabilitiesPath, "ApplicationName", "Cubane"),
            new(CapabilitiesPath, "ApplicationDescription", "Éditeur de texte et environnement de développement Cubane"),
            new(CapabilitiesPath, "ApplicationIcon", icon),
            new($@"Software\Classes\{ProgId}", "", "Fichier texte Cubane"),
            new($@"Software\Classes\{ProgId}\DefaultIcon", "", icon),
            new($@"Software\Classes\{ProgId}\shell\open\command", "", command),
            new(@"Software\Classes\Applications\Cubane.exe", "FriendlyAppName", "Cubane"),
            new(@"Software\Classes\Applications\Cubane.exe\shell\open\command", "", command),
        ];
        foreach (var extension in parsed)
        {
            values.Add(new(CapabilitiesPath + @"\FileAssociations", extension, ProgId));
            values.Add(new($@"Software\Classes\{extension}\OpenWithProgids", ProgId, ""));
            values.Add(new(@"Software\Classes\Applications\Cubane.exe\SupportedTypes", extension, ""));
        }
        return values;
    }
}

public sealed record AssociationValue(string Key, string Name, string Value);
