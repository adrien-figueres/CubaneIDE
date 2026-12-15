namespace Cubane.Core.Agents;

/// <summary>
/// Suivi du bas du fil (cahier des charges §3.3.1) : les nouveaux messages ne font défiler le fil que si l'utilisateur
/// est déjà en bas ; sinon sa position de lecture est conservée et un bouton propose de revenir aux messages récents.
/// </summary>
public sealed class ThreadFollow
{
    /// <summary>Marge (en pixels) sous laquelle on considère le fil comme lu jusqu'en bas.</summary>
    public const double Tolerance = 24;

    /// <summary>Vrai tant que le fil doit suivre les nouveaux messages.</summary>
    public bool Following { get; private set; } = true;

    /// <summary>Messages arrivés pendant que l'utilisateur lisait plus haut.</summary>
    public int NewMessages { get; private set; }

    /// <summary>Le bouton de retour n'apparaît que lorsque l'utilisateur est remonté.</summary>
    public bool ShowJump => !Following;

    public static bool IsAtBottom(double offset, double viewport, double extent) =>
        extent <= viewport || offset + viewport >= extent - Tolerance;

    /// <summary>L'utilisateur a fait défiler le fil (ou sa taille a changé alors qu'il ne suivait pas).</summary>
    public void OnScrolled(double offset, double viewport, double extent)
    {
        Following = IsAtBottom(offset, viewport, extent);
        if (Following)
            NewMessages = 0;
    }

    /// <summary>
    /// Changement signalé par la zone de défilement (position, taille visible, taille du contenu et leurs variations).
    /// Retourne vrai s'il faut aller en bas. Un ajustement de mise en page ne décale la position que d'au plus la
    /// variation de taille ; au-delà, le déplacement vient de l'utilisateur (molette, barre, clavier).
    /// </summary>
    public bool OnScrollChanged(double offset, double viewport, double extent, double offsetDelta, double viewportDelta, double extentDelta)
    {
        var layoutDelta = Math.Abs(viewportDelta) + Math.Abs(extentDelta);
        // La hauteur estimée du fil virtualisé peut augmenter fortement quand on remonte.
        // Seuls un contenu raccourci ou une vue agrandie expliquent un recul automatique.
        var backwardAdjustment = Math.Max(0, -extentDelta) + Math.Max(0, viewportDelta);
        var userMove = offsetDelta < -backwardAdjustment - 1 || offsetDelta > layoutDelta + 1;
        if (!userMove && layoutDelta > 0 && Following)
            return true;
        if (offsetDelta != 0)
            OnScrolled(offset, viewport, extent);
        return false;
    }

    /// <summary>
    /// Des messages ont été ajoutés. Retourne vrai si le fil doit défiler jusqu'en bas : il suivait déjà, ou
    /// <paramref name="force"/> (ouverture d'une session, envoi d'une demande par l'utilisateur).
    /// </summary>
    public bool OnAppended(int count, bool force)
    {
        if (force)
            JumpToLatest();
        else if (!Following)
            NewMessages += Math.Max(0, count);
        return Following;
    }

    /// <summary>Retour aux messages récents : le fil suit à nouveau.</summary>
    public void JumpToLatest()
    {
        Following = true;
        NewMessages = 0;
    }

    public string JumpText => NewMessages switch
    {
        0 => "Messages récents",
        1 => "1 nouveau message",
        var n => $"{n} nouveaux messages",
    };
}
