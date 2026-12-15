using Avalonia.Media.Imaging;
using Cubane.App.Services;

namespace Cubane.App.ViewModels;

/// <summary>Image jointe à un message : dans la saisie avant l'envoi, ou dans la bulle de la demande (ADR 0017).</summary>
public sealed class AttachedImageViewModel
{
    private readonly Lazy<Bitmap?> _thumbnail;

    public AttachedImageViewModel(string path, int thumbnailWidth = 240)
    {
        Path = path;
        _thumbnail = new(() => ImageAttachmentImporter.LoadThumbnail(path, thumbnailWidth));
    }

    /// <summary>Copie rangée par Cubane (jamais le fichier d'origine de l'utilisateur).</summary>
    public string Path { get; }
    public Bitmap? Thumbnail => _thumbnail.Value;
    public bool HasThumbnail => Thumbnail is not null;
    public bool IsMissing => Thumbnail is null;

    public string ToolTip
    {
        get
        {
            if (IsMissing)
                return $"Image introuvable ou illisible : {Path}";
            var size = "taille inconnue";
            try
            {
                size = Cubane.Core.Agents.AgentImages.FormatSize(new FileInfo(Path).Length);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return $"Image jointe ({size}) — cliquer pour l'ouvrir";
        }
    }

    public string AccessibleName => IsMissing ? "Image jointe introuvable" : "Image jointe";
}
