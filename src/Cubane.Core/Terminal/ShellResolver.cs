namespace Cubane.Core.Terminal;

/// <summary>Commande de lancement d'un shell.</summary>
public sealed record ShellCommand(string Executable, string Arguments, string DisplayName);

/// <summary>Choisit le shell du terminal intégré selon la plateforme et les préférences.</summary>
public static class ShellResolver
{
    public static ShellCommand Resolve(string? configuredShell, string? configuredArguments)
    {
        if (!string.IsNullOrWhiteSpace(configuredShell))
        {
            var exe = FindOnPath(configuredShell) ?? configuredShell;
            return new ShellCommand(exe, configuredArguments ?? string.Empty, Path.GetFileNameWithoutExtension(configuredShell));
        }

        if (OperatingSystem.IsWindows())
        {
            // PowerShell lit les commandes sur l'entrée standard (« -Command - ») en l'absence de pseudo-terminal.
            // Il décode cette entrée avec la page de code de la console (OEM par défaut) : on passe la console
            // masquée en UTF-8 (chcp 65001) avant son démarrage pour que les caractères accentués soient transmis intacts.
            var comSpec = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
            var pwsh = FindOnPath("pwsh.exe");
            if (pwsh is not null)
                return new ShellCommand(comSpec, Utf8Wrapper(pwsh, "-NoLogo -NoProfile -Command -"), "PowerShell");
            var powershell = FindOnPath("powershell.exe");
            if (powershell is not null)
                return new ShellCommand(comSpec, Utf8Wrapper(powershell, "-NoLogo -NoProfile -Command -"), "Windows PowerShell");
            return new ShellCommand(comSpec, "/D /Q /K chcp 65001 >nul", "cmd");
        }

        var shell = Environment.GetEnvironmentVariable("SHELL");
        if (string.IsNullOrWhiteSpace(shell) || !File.Exists(shell))
            shell = File.Exists("/bin/bash") ? "/bin/bash" : "/bin/sh";
        return new ShellCommand(shell, string.Empty, Path.GetFileName(shell));
    }

    private static string Utf8Wrapper(string executable, string arguments) =>
        $"/D /S /C \"chcp 65001 >nul && \"{executable}\" {arguments}\"";

    public static string? FindOnPath(string fileName)
    {
        if (Path.IsPathRooted(fileName))
            return File.Exists(fileName) ? fileName : null;

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var extensions = OperatingSystem.IsWindows() && !Path.HasExtension(fileName)
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [string.Empty];

        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var ext in extensions)
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim('"'), fileName + ext);
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch (ArgumentException)
                {
                    // Entrée de PATH invalide : ignorée.
                }
            }
        }
        return null;
    }
}
