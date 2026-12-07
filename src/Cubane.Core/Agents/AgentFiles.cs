using System.Text;

namespace Cubane.Core.Agents;

/// <summary>Copie locale d'un fichier joint, indépendante du fichier d'origine.</summary>
public sealed record AgentFileAttachment(string Path, string Name, long Size)
{
    public string Label => $"{Name} ({AgentImages.FormatSize(Size)})";
}

public static class AgentFiles
{
    public const long MaxBytes = 20 * 1024 * 1024;
    public const int MaxPerMessage = 10;
    public const int MaxTextBytes = 256 * 1024;

    public static async Task<AgentFileAttachment> ImportAsync(AgentAttachmentStore store, string sourcePath)
    {
        await using var source = File.OpenRead(sourcePath);
        if (source.Length > MaxBytes)
            throw new InvalidOperationException($"Fichier trop volumineux : {AgentImages.FormatSize(MaxBytes)} au plus.");
        // Un dossier par pièce : l'accès CLI ne donne pas accès aux pièces d'autres conversations.
        var folder = store.NewPath("files");
        Directory.CreateDirectory(folder);
        var name = System.IO.Path.GetFileName(sourcePath);
        var target = System.IO.Path.Combine(folder, name);
        try
        {
            await using (var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
            {
                var buffer = new byte[81920];
                long total = 0;
                int count;
                while ((count = await source.ReadAsync(buffer)) > 0)
                {
                    total += count;
                    if (total > MaxBytes) throw new InvalidOperationException("Le fichier dépasse la limite pendant la copie.");
                    await destination.WriteAsync(buffer.AsMemory(0, count));
                }
            }
            return new(target, name, new FileInfo(target).Length);
        }
        catch
        {
            store.Delete([target]);
            if (Directory.Exists(folder)) Directory.Delete(folder);
            throw;
        }
    }

    /// <summary>Texte UTF-8/UTF-16 lisible et borné ; les autres formats restent accessibles par chemin.</summary>
    public static async Task<string?> ReadTextAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length > MaxTextBytes) return null;
        var bytes = new byte[MaxTextBytes + 1];
        var length = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false);
        if (length > MaxTextBytes) return null;
        var offset = 0;
        Encoding encoding = new UTF8Encoding(false, true);
        if (length >= 2 && bytes[0] == 0xff && bytes[1] == 0xfe) { encoding = new UnicodeEncoding(false, false, true); offset = 2; }
        else if (length >= 2 && bytes[0] == 0xfe && bytes[1] == 0xff) { encoding = new UnicodeEncoding(true, false, true); offset = 2; }
        else if (length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf) offset = 3;
        try
        {
            var text = encoding.GetString(bytes, offset, length - offset);
            return text.Any(c => char.IsControl(c) && c is not '\r' and not '\n' and not '\t') ? null : text;
        }
        catch (DecoderFallbackException) { return null; }
    }
}
