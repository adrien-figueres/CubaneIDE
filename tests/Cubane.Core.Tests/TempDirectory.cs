namespace Cubane.Core.Tests;

/// <summary>Dossier temporaire propre à un test, supprimé à la fin.</summary>
public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cubane-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        // Git marque ses objets en lecture seule sous Windows. Ne traiter que ce dossier de test vérifié.
        var full = System.IO.Path.GetFullPath(Path);
        var temp = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(System.IO.Path.GetTempPath())) + System.IO.Path.DirectorySeparatorChar;
        if (!full.StartsWith(temp, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            !System.IO.Path.GetFileName(full).StartsWith("cubane-tests-", StringComparison.Ordinal)) throw new InvalidOperationException("Dossier temporaire hors du périmètre de test.");
        if (OperatingSystem.IsWindows() && Directory.Exists(full))
            foreach (var file in Directory.EnumerateFiles(full, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                System.IO.File.SetAttributes(file, System.IO.File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
    }
}
