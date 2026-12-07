namespace Cubane.Core.Agents;

/// <summary>
/// Fournisseur d'agent IA s'appuyant sur une CLI officielle. Cubane n'enregistre aucun identifiant :
/// l'authentification reste celle de la CLI, effectuée par l'utilisateur selon le parcours officiel.
/// </summary>
public interface IAgentProvider
{
    string Id { get; }
    string DisplayName { get; }

    /// <summary>Faux si la CLI est seulement détectée et pas encore intégrée à Cubane.</summary>
    bool IsIntegrated { get; }

    AgentCapabilities Capabilities { get; }

    /// <summary>Indication d'installation à afficher si la CLI est absente.</summary>
    string InstallHint { get; }

    /// <summary>Précisions sur la facturation, les limites et la connexion, affichées à l'utilisateur.</summary>
    string UsageNotice { get; }

    Task<ProviderDetection> DetectAsync(CancellationToken ct = default);

    /// <summary>Commande de connexion officielle, à lancer dans un terminal externe (null si non prise en charge).</summary>
    (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection);

    /// <summary>Exécute un tour et produit les événements au fil de l'eau. L'annulation interrompt le processus.</summary>
    IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request, CancellationToken ct = default);
}
