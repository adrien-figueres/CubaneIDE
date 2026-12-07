using System.Text;

namespace Cubane.Core.Files;

/// <summary>Fin de ligne dominante d'un fichier texte.</summary>
public enum LineEnding
{
    /// <summary>Windows : \r\n</summary>
    CrLf,
    /// <summary>Unix : \n</summary>
    Lf,
    /// <summary>Ancien Mac OS : \r</summary>
    Cr,
}

/// <summary>Encodages pris en charge par l'éditeur texte.</summary>
public enum TextEncodingKind
{
    Utf8,
    Utf8Bom,
    Utf16LittleEndian,
    Utf16BigEndian,
    Utf32LittleEndian,
    /// <summary>Repli lorsque le contenu n'est pas de l'UTF-8 valide (ISO-8859-1, sans perte d'octets).</summary>
    Latin1,
}

/// <summary>Format détecté d'un fichier texte, réutilisé à l'enregistrement pour ne pas l'altérer.</summary>
public sealed record TextFileFormat(TextEncodingKind Encoding, LineEnding LineEnding, bool HasMixedLineEndings = false)
{
    public static TextFileFormat Default { get; } =
        new(TextEncodingKind.Utf8, OperatingSystem.IsWindows() ? LineEnding.CrLf : LineEnding.Lf);

    public string LineEndingText => LineEnding switch
    {
        LineEnding.CrLf => "\r\n",
        LineEnding.Cr => "\r",
        _ => "\n",
    };

    public string EncodingDisplayName => Encoding switch
    {
        TextEncodingKind.Utf8 => "UTF-8",
        TextEncodingKind.Utf8Bom => "UTF-8 avec BOM",
        TextEncodingKind.Utf16LittleEndian => "UTF-16 LE",
        TextEncodingKind.Utf16BigEndian => "UTF-16 BE",
        TextEncodingKind.Utf32LittleEndian => "UTF-32 LE",
        TextEncodingKind.Latin1 => "ISO-8859-1",
        _ => Encoding.ToString(),
    };

    public string LineEndingDisplayName => LineEnding switch
    {
        LineEnding.CrLf => "CRLF",
        LineEnding.Cr => "CR",
        _ => "LF",
    } + (HasMixedLineEndings ? " (mixte)" : string.Empty);

    /// <summary>Encodage .NET correspondant ; le préambule (BOM) est émis uniquement si le format en comporte un.</summary>
    public Encoding CreateEncoding() => Encoding switch
    {
        TextEncodingKind.Utf8 => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
        TextEncodingKind.Utf8Bom => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
        TextEncodingKind.Utf16LittleEndian => new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
        TextEncodingKind.Utf16BigEndian => new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
        TextEncodingKind.Utf32LittleEndian => new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
        // Stricte : un caractère non représentable lève une exception au lieu d'être remplacé par « ? ».
        TextEncodingKind.Latin1 => System.Text.Encoding.GetEncoding("iso-8859-1", EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback),
        _ => throw new ArgumentOutOfRangeException(),
    };
}
