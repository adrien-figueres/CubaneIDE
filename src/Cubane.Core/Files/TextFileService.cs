using System.Text;

namespace Cubane.Core.Files;

/// <summary>Résultat de lecture d'un fichier.</summary>
public abstract record FileLoadResult(string Path)
{
    /// <summary>Fichier lisible comme texte. <see cref="Text"/> est normalisé en \n ; le format d'origine est conservé.</summary>
    public sealed record Text(string Path, string Content, TextFileFormat Format, FileStamp Stamp) : FileLoadResult(Path);

    /// <summary>Fichier binaire ou non pris en charge : il n'est pas ouvert en édition, pour ne pas le corrompre.</summary>
    public sealed record Binary(string Path, long Length) : FileLoadResult(Path);

    /// <summary>Fichier trop volumineux pour l'éditeur texte du socle.</summary>
    public sealed record TooLarge(string Path, long Length, long Limit) : FileLoadResult(Path);
}

/// <summary>Empreinte disque utilisée pour détecter les modifications externes.</summary>
public readonly record struct FileStamp(DateTime LastWriteUtc, long Length)
{
    public static FileStamp Of(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? new FileStamp(info.LastWriteTimeUtc, info.Length) : default;
    }
}

/// <summary>
/// Lecture et écriture de fichiers texte en préservant l'encodage et les fins de ligne.
/// Les écritures passent par un fichier temporaire puis un remplacement, pour éviter un fichier tronqué en cas d'interruption.
/// </summary>
public static class TextFileService
{
    /// <summary>Taille maximale ouverte dans l'éditeur texte (limite provisoire du socle, à mesurer).</summary>
    public const long DefaultMaxEditableBytes = 50L * 1024 * 1024;

    private const int BinarySniffLength = 8 * 1024;

    public static async Task<FileLoadResult> LoadAsync(string path, long maxBytes = DefaultMaxEditableBytes, CancellationToken ct = default)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException("Fichier introuvable.", path);
        if (info.Length > maxBytes)
            return new FileLoadResult.TooLarge(path, info.Length, maxBytes);

        var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        var stamp = FileStamp.Of(path);
        var decoded = Decode(bytes);
        if (decoded is null)
            return new FileLoadResult.Binary(path, bytes.LongLength);

        var (text, encoding) = decoded.Value;
        var (lineEnding, mixed) = DetectLineEnding(text);
        return new FileLoadResult.Text(path, NormalizeLineEndings(text), new TextFileFormat(encoding, lineEnding, mixed), stamp);
    }

    /// <summary>Écrit <paramref name="content"/> (fins de ligne quelconques) en appliquant le format demandé.</summary>
    public static async Task<FileStamp> SaveAsync(string path, string content, TextFileFormat format, CancellationToken ct = default)
    {
        var text = NormalizeLineEndings(content);
        if (format.LineEnding != LineEnding.Lf)
            text = text.Replace("\n", format.LineEndingText, StringComparison.Ordinal);

        var encoding = format.CreateEncoding();
        var bytes = Encode(text, encoding);
        await AtomicFile.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);
        return FileStamp.Of(path);
    }

    private static byte[] Encode(string text, Encoding encoding)
    {
        var preamble = encoding.Preamble;
        if (preamble.IsEmpty) return encoding.GetBytes(text);
        var bytes = new byte[checked(preamble.Length + encoding.GetByteCount(text))];
        preamble.CopyTo(bytes);
        encoding.GetBytes(text, bytes.AsSpan(preamble.Length));

        return bytes;
    }

    /// <summary>Décode les octets, ou renvoie null si le contenu semble binaire.</summary>
    internal static (string Text, TextEncodingKind Encoding)? Decode(ReadOnlySpan<byte> bytes)
    {
        // Les BOM sont prioritaires (UTF-32 LE avant UTF-16 LE, car son BOM commence pareil).
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE, 0x00, 0x00]))
            return TryDecode(bytes[4..], new UTF32Encoding(false, false, true), TextEncodingKind.Utf32LittleEndian);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            return TryDecode(bytes[3..], new UTF8Encoding(false, true), TextEncodingKind.Utf8Bom);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
            return TryDecode(bytes[2..], new UnicodeEncoding(false, false, true), TextEncodingKind.Utf16LittleEndian);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
            return TryDecode(bytes[2..], new UnicodeEncoding(true, false, true), TextEncodingKind.Utf16BigEndian);

        if (LooksBinary(bytes))
            return null;

        return TryDecode(bytes, new UTF8Encoding(false, true), TextEncodingKind.Utf8)
            ?? (Encoding.Latin1.GetString(bytes), TextEncodingKind.Latin1);
    }

    private static (string, TextEncodingKind)? TryDecode(ReadOnlySpan<byte> bytes, Encoding encoding, TextEncodingKind kind)
    {
        try
        {
            return (encoding.GetString(bytes), kind);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>Heuristique : un octet nul ou une forte proportion de caractères de contrôle indique un binaire.</summary>
    internal static bool LooksBinary(ReadOnlySpan<byte> bytes)
    {
        var sample = bytes[..Math.Min(bytes.Length, BinarySniffLength)];
        if (sample.IsEmpty)
            return false;

        var control = 0;
        foreach (var b in sample)
        {
            if (b == 0)
                return true;
            if (b < 0x20 && b is not ((byte)'\t' or (byte)'\n' or (byte)'\r' or 0x0C or 0x1B))
                control++;
        }
        return control * 10 > sample.Length; // plus de 10 % de caractères de contrôle
    }

    internal static (LineEnding Dominant, bool Mixed) DetectLineEnding(string text)
    {
        int crlf = 0, lf = 0, cr = 0;
        for (var i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '\r' when i + 1 < text.Length && text[i + 1] == '\n':
                    crlf++;
                    i++;
                    break;
                case '\r':
                    cr++;
                    break;
                case '\n':
                    lf++;
                    break;
            }
        }

        var kinds = (crlf > 0 ? 1 : 0) + (lf > 0 ? 1 : 0) + (cr > 0 ? 1 : 0);
        if (kinds == 0)
            return (TextFileFormat.Default.LineEnding, false);

        var dominant = crlf >= lf && crlf >= cr ? LineEnding.CrLf : lf >= cr ? LineEnding.Lf : LineEnding.Cr;
        return (dominant, kinds > 1);
    }

    internal static string NormalizeLineEndings(string text) =>
        text.Contains('\r') ? text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n') : text;
}
