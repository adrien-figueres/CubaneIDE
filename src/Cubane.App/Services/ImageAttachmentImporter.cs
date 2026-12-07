using Avalonia;
using Avalonia.Media.Imaging;
using Cubane.Core.Agents;

namespace Cubane.App.Services;

/// <summary>
/// Prépare une image jointe à un message (ADR 0017) : une copie est rangée dans <see cref="AgentAttachmentStore"/>.
/// Une image d'un format accepté, assez légère et pas trop grande, est copiée telle quelle ; sinon elle est réduite
/// (plus grand côté <see cref="AgentImages.MaxDimension"/>) et convertie en PNG. Le fichier d'origine n'est jamais modifié.
/// </summary>
public sealed class ImageAttachmentImporter(AgentAttachmentStore store)
{
    public AgentAttachmentStore Store { get; } = store;

    /// <summary>Copie ou convertit un fichier image. Lève <see cref="InvalidOperationException"/> avec un message en français.</summary>
    public async Task<string> ImportFileAsync(string path)
    {
        if (!AgentImages.LooksLikeImage(path))
            throw new InvalidOperationException("ce n'est pas une image prise en charge (PNG, JPEG, GIF, WebP, BMP)");
        if (!File.Exists(path))
            throw new InvalidOperationException("fichier introuvable");

        PixelSize size;
        try
        {
            using var probe = new Bitmap(path);
            size = probe.PixelSize;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException($"image illisible ({ex.Message})");
        }

        if (AgentImages.Validate(path) is null && Math.Max(size.Width, size.Height) <= AgentImages.MaxDimension)
            return await Store.ImportAsync(path);

        using var bitmap = new Bitmap(path);
        return await SaveReducedAsync(bitmap);
    }

    /// <summary>Enregistre une image du presse-papiers (capture d'écran…), réduite si besoin, en PNG.</summary>
    public Task<string> ImportBitmapAsync(Bitmap bitmap) => SaveReducedAsync(bitmap);

    private async Task<string> SaveReducedAsync(Bitmap source)
    {
        // Réductions successives jusqu'à passer sous la taille maximale (les captures très détaillées restent lourdes).
        foreach (var limit in new[] { AgentImages.MaxDimension, 1568, 1200, 900 })
        {
            var bytes = Encode(source, limit);
            if (bytes.LongLength <= AgentImages.MaxBytes)
                return await Store.SaveAsync(bytes, ".png");
        }
        throw new InvalidOperationException($"image trop lourde même réduite ({AgentImages.FormatSize(AgentImages.MaxBytes)} au plus)");
    }

    private static byte[] Encode(Bitmap source, int maxDimension)
    {
        var size = source.PixelSize;
        var longest = Math.Max(size.Width, size.Height);
        using var stream = new MemoryStream();
        if (longest <= maxDimension)
        {
            source.Save(stream, PngBitmapEncoderOptions.Default);
        }
        else
        {
            var scale = (double)maxDimension / longest;
            var target = new PixelSize(Math.Max(1, (int)Math.Round(size.Width * scale)), Math.Max(1, (int)Math.Round(size.Height * scale)));
            using var scaled = source.CreateScaledBitmap(target, BitmapInterpolationMode.HighQuality);
            scaled.Save(stream, PngBitmapEncoderOptions.Default);
        }
        return stream.ToArray();
    }

    /// <summary>Vignette d'une image (null si elle est introuvable ou illisible).</summary>
    public static Bitmap? LoadThumbnail(string path, int width = 240)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            using var stream = File.OpenRead(path);
            using var probe = new Bitmap(stream);
            var targetWidth = Math.Min(width, probe.PixelSize.Width);
            stream.Position = 0;
            return Bitmap.DecodeToWidth(stream, Math.Max(1, targetWidth), BitmapInterpolationMode.MediumQuality);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }
}
