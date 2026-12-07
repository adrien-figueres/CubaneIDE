using System.Diagnostics;

namespace Cubane.Core.Terminal;

/// <summary>
/// Ouvre une commande dans un terminal du système. Utilisé pour les parcours interactifs officiels
/// (connexion d'une CLI) que le terminal intégré, sans pseudo-terminal, ne peut pas encore accueillir.
/// </summary>
public static class ExternalTerminal
{
    /// <summary>Lance la commande ; renvoie un message d'erreur ou null en cas de succès.</summary>
    public static string? Launch(string executable, IReadOnlyList<string> arguments, string workingDirectory, string title)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return LaunchWindows(executable, arguments, workingDirectory, title);
            if (OperatingSystem.IsLinux())
                return LaunchLinux(executable, arguments, workingDirectory);
            return "Ouverture d'un terminal externe non prise en charge sur ce système.";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or ArgumentException)
        {
            return ex.Message;
        }
    }

    private static string? LaunchWindows(string executable, IReadOnlyList<string> arguments, string workingDirectory, string title)
    {
        var resolved = ShellResolver.FindOnPath(executable) ?? throw new IOException("Exécutable introuvable : " + executable);
        using var _ = Process.Start(CreateWindowsStartInfo(resolved, arguments, workingDirectory, title));
        return null;
    }

    /// <summary>Commande PowerShell encodée : chaque valeur est un littéral, sans double interprétation par start/cmd.</summary>
    public static ProcessStartInfo CreateWindowsStartInfo(string executable, IReadOnlyList<string> arguments, string workingDirectory, string title)
    {
        var extension = Path.GetExtension(executable);
        if (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase))
        {
            // Windows PowerShell passe les batchs à cmd : refuser les valeurs dont ce second shell changerait le sens.
            if (new[] { executable }.Concat(arguments).Any(v => v.IndexOfAny(['"', '%', '!', '^', '&', '|', '<', '>', '(', ')', '\r', '\n', '\0']) >= 0))
                throw new ArgumentException("La commande batch contient des caractères non pris en charge pour un lancement sécurisé.");
        }
        static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
        var script = "$Host.UI.RawUI.WindowTitle = " + Literal(title) + "; $cliArgs = @(" +
            string.Join(",", arguments.Select(Literal)) + "); & " + Literal(executable) + " @cliArgs";
        var psi = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = true,
            WorkingDirectory = workingDirectory,
            Arguments = "-NoLogo -NoProfile -NoExit -EncodedCommand " + Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)),
        };
        return psi;
    }

    private static string? LaunchLinux(string executable, IReadOnlyList<string> arguments, string workingDirectory)
    {
        // Émulateurs courants, dans l'ordre de préférence. Chacun a sa propre syntaxe pour « exécuter ».
        (string Name, string[] Prefix)[] terminals =
        [
            ("x-terminal-emulator", ["-e"]),
            ("gnome-terminal", ["--"]),
            ("konsole", ["-e"]),
            ("xfce4-terminal", ["-x"]),
            ("kitty", []),
            ("alacritty", ["-e"]),
            ("xterm", ["-e"]),
        ];

        foreach (var (name, prefix) in terminals)
        {
            var path = ShellResolver.FindOnPath(name);
            if (path is null)
                continue;
            var psi = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = workingDirectory };
            foreach (var p in prefix)
                psi.ArgumentList.Add(p);
            psi.ArgumentList.Add(executable);
            foreach (var a in arguments)
                psi.ArgumentList.Add(a);
            using var _ = Process.Start(psi);
            return null;
        }
        return "Aucun émulateur de terminal trouvé (x-terminal-emulator, gnome-terminal, konsole, xterm…). " +
               $"Lancez manuellement : {executable} {string.Join(' ', arguments)}";
    }

}
