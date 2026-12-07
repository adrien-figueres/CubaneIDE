# ADR 0016 — File d'attente des messages pendant un tour

- **Statut** : acceptée, implémentée. Compilation et tests vérifiés sous Linux (WSL). Interface non vérifiée à l'écran.
- **Date** : 1er décembre 2026
- **Contexte** : intégration des CLI d'agents (ADR 0002).

## Contexte

Pendant qu'un agent répond, le bouton d'envoi était remplacé par le bouton d'arrêt : impossible d'écrire la suite sans attendre la fin du tour ou l'interrompre. Chaque tour est un processus de la CLI en mode non interactif (reprise de conversation entre les tours) : on ne peut pas injecter un message dans un tour déjà lancé.

## Décision

- **File par session** (`AgentSession.Queue`, `QueuedTurn`, Cubane.Core) : un message envoyé pendant un tour est mis en file avec les réglages du moment (modèle, mode d'autorisation, outils, fichier actif joint). L'envoi passe toujours par la file ; `RunQueueAsync` l'envoie dès que la session est libre, puis enchaîne tant que des messages s'y ajoutent.
- **Regroupement** : les messages en file à la fin d'un tour partent ensemble en un seul tour (textes joints dans l'ordre, réglages du dernier message), comme dans Claude Code.
- **Arrêt** : ■ interrompt le tour et ne transmet pas la file ; ses messages reviennent dans la saisie, devant le brouillon. Même chose quand un tour est arrêté pour renommer ou supprimer une conversation. La fermeture de Cubane (`CancelAll`) vide la file sans la transmettre.
- **Interface** : la file s'affiche au-dessus de la saisie ; ✕ retire un message et le remet dans la saisie. Pendant un tour, ■ et ↑ sont visibles côte à côte.
- La file n'est pas enregistrée dans l'historique : un message en file est perdu si Cubane s'arrête brutalement pendant le tour.
- Tests : `AgentSessionTests` (envoi à la fin du tour, regroupement, arrêt sans envoi).

## Alternatives écartées

- **Interrompre le tour et renvoyer aussitôt** : perd le travail en cours de l'agent.
- **Entrée en flux continu de la CLI** (`--input-format stream-json`) : propre à une seule CLI, alors que Cubane en pilote plusieurs.
