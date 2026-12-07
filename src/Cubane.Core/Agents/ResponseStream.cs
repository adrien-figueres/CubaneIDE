using System.Text;

namespace Cubane.Core.Agents;

/// <summary>
/// Réponse de l'agent en cours de rédaction (cahier des charges §3.3.1, affichage progressif) : les morceaux reçus
/// s'ajoutent au texte déjà affiché dans la même réponse, puis le texte complet de la CLI remplace les morceaux.
/// </summary>
public sealed class ResponseStream
{
    private readonly StringBuilder _partial = new();
    private string _existing = string.Empty;

    /// <summary>Vrai entre le premier morceau d'un texte et l'arrivée de sa version complète.</summary>
    public bool IsActive { get; private set; }

    /// <summary>Commence un texte ; <paramref name="existing"/> est ce que la réponse affichait déjà.</summary>
    public void Begin(string existing)
    {
        _existing = existing;
        _partial.Clear();
        IsActive = true;
    }

    /// <summary>Ajoute un morceau et retourne le texte complet à afficher.</summary>
    public string Append(string delta)
    {
        _partial.Append(delta);
        return ThreadText.JoinResponse(_existing, _partial.ToString());
    }

    /// <summary>Texte complet reçu : il remplace les morceaux. Retourne le texte final de la réponse.</summary>
    public string Complete(string fullText)
    {
        var result = ThreadText.JoinResponse(_existing, fullText);
        End();
        return result;
    }

    /// <summary>Fin du texte sans version complète (outil appelé, tour arrêté) : ce qui est affiché reste.</summary>
    public void End()
    {
        IsActive = false;
        _partial.Clear();
        _existing = string.Empty;
    }
}
