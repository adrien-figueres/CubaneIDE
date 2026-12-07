using System.Diagnostics;
using Cubane.Core.Agents;

namespace Cubane.Core.Devices;

/// <summary>Appareil Android connu d'adb (émulateur ou appareil physique).</summary>
public sealed record AndroidDevice(string Serial, string State, string? AvdName, string? Model)
{
    public bool IsEmulator => Serial.StartsWith("emulator-", StringComparison.Ordinal);
    public bool IsOnline => State == "device";
}

/// <summary>État de l'outillage Android : SDK, outils présents, AVD et appareils.</summary>
public sealed record AndroidStatus
{
    public string? SdkPath { get; init; }
    public string? EmulatorPath { get; init; }
    public string? AdbPath { get; init; }
    public IReadOnlyList<string> Avds { get; init; } = [];
    public IReadOnlyList<AndroidDevice> Devices { get; init; } = [];
    /// <summary>Prérequis manquants ou erreurs, en clair, avec la marche à suivre.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];
}

/// <summary>
/// Émulateurs Android : localisation du SDK, liste des AVD et des appareils, lancement et arrêt.
/// L'émulateur s'affiche dans sa propre fenêtre (pas d'incrustation, voir ADR 0004).
/// </summary>
public static class AndroidEmulators
{
    /// <summary>Emplacements candidats du SDK, du plus explicite au plus implicite.</summary>
    public static IEnumerable<string> CandidateSdkPaths(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
            yield return configured;
        foreach (var variable in new[] { "ANDROID_HOME", "ANDROID_SDK_ROOT" })
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value)
                yield return value;
        if (OperatingSystem.IsWindows())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk");
        else if (OperatingSystem.IsMacOS())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Android", "sdk");
        else
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Android", "Sdk");
    }

    public static string? FindSdk(string? configured) => CandidateSdkPaths(configured).FirstOrDefault(Directory.Exists);

    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    public static string? EmulatorPath(string sdk) => ExistingOrNull(Path.Combine(sdk, "emulator", Exe("emulator")));
    public static string? AdbPath(string sdk) => ExistingOrNull(Path.Combine(sdk, "platform-tools", Exe("adb")));

    private static string? ExistingOrNull(string path) => File.Exists(path) ? path : null;

    /// <summary>Lit l'état complet (lance <c>emulator -list-avds</c> et <c>adb devices -l</c>).</summary>
    public static async Task<AndroidStatus> GetStatusAsync(string? configuredSdk, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var sdk = FindSdk(configuredSdk);
        if (sdk is null)
        {
            problems.Add("SDK Android introuvable. Installez Android Studio (ou les outils en ligne de commande), " +
                         "puis définissez ANDROID_HOME ou indiquez le chemin du SDK dans les réglages (AndroidSdkPath).");
            return new AndroidStatus { Problems = problems };
        }

        var emulator = EmulatorPath(sdk);
        var adb = AdbPath(sdk);
        if (emulator is null)
            problems.Add("Outil « emulator » absent du SDK : installez le paquet « Android Emulator » (SDK Manager).");
        if (adb is null)
            problems.Add("Outil « adb » absent du SDK : installez le paquet « Android SDK Platform-Tools » (SDK Manager).");

        IReadOnlyList<string> avds = [];
        if (emulator is not null)
        {
            var r = await CliProcess.RunAsync(emulator, ["-list-avds"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            if (r.TimedOut || r.ExitCode != 0)
                problems.Add($"« emulator -list-avds » a échoué{(r.TimedOut ? " (délai dépassé)" : $" (code {r.ExitCode})")}.");
            else
                avds = ParseAvdList(r.StandardOutput);
            if (avds.Count == 0 && !r.TimedOut && r.ExitCode == 0)
                problems.Add("Aucun appareil virtuel (AVD) : créez-en un dans Android Studio (Device Manager).");
        }

        IReadOnlyList<AndroidDevice> devices = [];
        if (adb is not null)
        {
            var r = await CliProcess.RunAsync(adb, ["devices", "-l"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            if (r.TimedOut || r.ExitCode != 0)
                problems.Add("« adb devices » a échoué : l'état des appareils est inconnu.");
            else
            {
                var parsed = ParseDevices(r.StandardOutput);
                var named = new List<AndroidDevice>();
                foreach (var d in parsed)
                {
                    var name = d.IsEmulator && d.IsOnline ? await GetAvdNameAsync(adb, d.Serial, ct).ConfigureAwait(false) : null;
                    named.Add(d with { AvdName = name });
                }
                devices = named;
            }
        }

        return new AndroidStatus { SdkPath = sdk, EmulatorPath = emulator, AdbPath = adb, Avds = avds, Devices = devices, Problems = problems };
    }

    private static async Task<string?> GetAvdNameAsync(string adb, string serial, CancellationToken ct)
    {
        var r = await CliProcess.RunAsync(adb, ["-s", serial, "emu", "avd", "name"], TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        return r.ExitCode == 0 ? ParseAvdName(r.StandardOutput) : null;
    }

    /// <summary>Lignes de <c>emulator -list-avds</c> (les messages d'information « INFO | … » sont ignorés).</summary>
    public static IReadOnlyList<string> ParseAvdList(string output) =>
        output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.Contains('|') && !l.Contains(' ') && !l.StartsWith("INFO", StringComparison.Ordinal))
            .ToList();

    /// <summary>Sortie de <c>adb devices -l</c>.</summary>
    public static IReadOnlyList<AndroidDevice> ParseDevices(string output)
    {
        var devices = new List<AndroidDevice>();
        foreach (var line in output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.Length == 0 || line.StartsWith("List of devices", StringComparison.Ordinal) || line.StartsWith('*'))
                continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;
            var model = parts.Skip(2).FirstOrDefault(p => p.StartsWith("model:", StringComparison.Ordinal))?["model:".Length..];
            devices.Add(new AndroidDevice(parts[0], parts[1], null, model));
        }
        return devices;
    }

    /// <summary>Première ligne utile de <c>adb emu avd name</c> (suivie de « OK »).</summary>
    public static string? ParseAvdName(string output) =>
        output.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => l != "OK");

    /// <summary>
    /// Lance un AVD dans sa propre fenêtre, sans attendre son démarrage. <paramref name="noSnapshotSave"/> évite
    /// d'enregistrer l'état de l'appareil à l'arrêt.
    /// </summary>
    public static Process Launch(string emulatorPath, string avd, bool noSnapshotSave)
    {
        var psi = new ProcessStartInfo(emulatorPath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(emulatorPath)!,
        };
        psi.ArgumentList.Add("-avd");
        psi.ArgumentList.Add(avd);
        if (noSnapshotSave)
            psi.ArgumentList.Add("-no-snapshot-save");
        return Process.Start(psi) ?? throw new InvalidOperationException("L'émulateur n'a pas pu être lancé.");
    }

    /// <summary>Demande l'arrêt propre d'un émulateur (<c>adb -s SERIE emu kill</c>).</summary>
    public static async Task<bool> StopAsync(string adbPath, string serial, CancellationToken ct = default)
    {
        var r = await CliProcess.RunAsync(adbPath, ["-s", serial, "emu", "kill"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        return !r.TimedOut && r.ExitCode == 0;
    }
}
