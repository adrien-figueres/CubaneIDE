using System.Text;
using Cubane.Core.Files;

namespace Cubane.Core.Tests;

public class TextFileServiceTests
{
    [Theory]
    [InlineData("a\r\nb\r\nc", LineEnding.CrLf, false)]
    [InlineData("a\nb\nc", LineEnding.Lf, false)]
    [InlineData("a\rb\rc", LineEnding.Cr, false)]
    [InlineData("a\r\nb\nc\r\n", LineEnding.CrLf, true)]
    public void DetectLineEnding_FindsDominantAndMixed(string text, LineEnding expected, bool mixed)
    {
        var (dominant, isMixed) = TextFileService.DetectLineEnding(text);
        Assert.Equal(expected, dominant);
        Assert.Equal(mixed, isMixed);
    }

    [Fact]
    public void DetectLineEnding_NoNewline_UsesPlatformDefault()
    {
        var (dominant, mixed) = TextFileService.DetectLineEnding("une seule ligne");
        Assert.Equal(TextFileFormat.Default.LineEnding, dominant);
        Assert.False(mixed);
    }

    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, 0x68, 0xC3, 0xA9 }, TextEncodingKind.Utf8Bom, "hé")]
    [InlineData(new byte[] { 0x68, 0xC3, 0xA9 }, TextEncodingKind.Utf8, "hé")]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x68, 0x00, 0xE9, 0x00 }, TextEncodingKind.Utf16LittleEndian, "hé")]
    [InlineData(new byte[] { 0xFE, 0xFF, 0x00, 0x68, 0x00, 0xE9 }, TextEncodingKind.Utf16BigEndian, "hé")]
    [InlineData(new byte[] { 0x68, 0xE9 }, TextEncodingKind.Latin1, "hé")] // octet isolé invalide en UTF-8
    public void Decode_DetectsEncoding(byte[] bytes, TextEncodingKind expected, string text)
    {
        var decoded = TextFileService.Decode(bytes);
        Assert.NotNull(decoded);
        Assert.Equal(expected, decoded.Value.Encoding);
        Assert.Equal(text, decoded.Value.Text);
    }

    [Fact]
    public void Decode_NullByte_IsBinary()
    {
        Assert.Null(TextFileService.Decode(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x00, 0x01 }));
    }

    [Fact]
    public async Task LoadAsync_BinaryFile_IsNotOpenedAsText()
    {
        using var dir = new TempDirectory();
        var path = dir.File("image.bin");
        await File.WriteAllBytesAsync(path, [0x00, 0x01, 0x02, 0x03, 0xFF]);

        var result = await TextFileService.LoadAsync(path);

        Assert.IsType<FileLoadResult.Binary>(result);
    }

    [Fact]
    public async Task LoadAsync_TooLarge_IsReported()
    {
        using var dir = new TempDirectory();
        var path = dir.File("big.txt");
        await File.WriteAllTextAsync(path, new string('x', 100));

        var result = await TextFileService.LoadAsync(path, maxBytes: 10);

        Assert.IsType<FileLoadResult.TooLarge>(result);
    }

    [Theory]
    [InlineData(TextEncodingKind.Utf8, LineEnding.Lf)]
    [InlineData(TextEncodingKind.Utf8Bom, LineEnding.CrLf)]
    [InlineData(TextEncodingKind.Utf16LittleEndian, LineEnding.CrLf)]
    [InlineData(TextEncodingKind.Utf16BigEndian, LineEnding.Lf)]
    [InlineData(TextEncodingKind.Utf32LittleEndian, LineEnding.CrLf)]
    [InlineData(TextEncodingKind.Latin1, LineEnding.Cr)]
    public async Task SaveThenLoad_PreservesFormatAndContent(TextEncodingKind encoding, LineEnding lineEnding)
    {
        using var dir = new TempDirectory();
        var path = dir.File("fichier.txt");
        var format = new TextFileFormat(encoding, lineEnding);

        await TextFileService.SaveAsync(path, "première ligne\ndeuxième ligne\n", format);
        var result = Assert.IsType<FileLoadResult.Text>(await TextFileService.LoadAsync(path));

        Assert.Equal("première ligne\ndeuxième ligne\n", result.Content);
        Assert.Equal(encoding, result.Format.Encoding);
        Assert.Equal(lineEnding, result.Format.LineEnding);
        Assert.False(result.Format.HasMixedLineEndings);
    }

    [Fact]
    public async Task Save_WritesExactLineEndingsAndNoBomForUtf8()
    {
        using var dir = new TempDirectory();
        var path = dir.File("crlf.txt");

        await TextFileService.SaveAsync(path, "a\nb", new TextFileFormat(TextEncodingKind.Utf8, LineEnding.CrLf));

        Assert.Equal("a\r\nb"u8.ToArray(), await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Save_Latin1WithUnrepresentableCharacter_DoesNotSilentlyLoseData()
    {
        using var dir = new TempDirectory();
        var path = dir.File("latin1.txt");
        await File.WriteAllTextAsync(path, "original");

        // « € » n'existe pas en ISO-8859-1 : l'enregistrement doit échouer sans toucher au fichier.
        await Assert.ThrowsAsync<EncoderFallbackException>(() =>
            TextFileService.SaveAsync(path, "€", new TextFileFormat(TextEncodingKind.Latin1, LineEnding.Lf)));
        Assert.Equal("original", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task Save_ReplacesExistingFileWithoutLeavingTemporaryFiles()
    {
        using var dir = new TempDirectory();
        var path = dir.File("existant.txt");
        await File.WriteAllTextAsync(path, "ancien contenu plus long");

        var stamp = await TextFileService.SaveAsync(path, "nouveau", new TextFileFormat(TextEncodingKind.Utf8, LineEnding.Lf));

        Assert.Equal("nouveau", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(dir.Path));
        Assert.Equal(FileStamp.Of(path), stamp);
    }
}
