# ADR 0021 — Préfixe automatique des conversations et récapitulatif des développements

- **Statut** : acceptée, implémentée. Compilation et tests vérifiés sous Linux (WSL). Fenêtre du récapitulatif et aperçu du préfixe vérifiés sous Windows sur bureau invisible (`tools/RecapSmoke`, historique temporaire, thèmes sombre et clair). Non vérifié avec un tour réel de CLI.
- **Date** : 1 décembre 2026
- **Contexte du cahier des charges** : §3.3 et §3.4 (suivi des agents, organisation des sessions), §8

## Contexte

L'utilisateur demande :

1. de pouvoir **préfixer automatiquement** les conversations ;
2. un **récapitulatif quotidien et hebdomadaire** des développements effectués, pour que les développeurs gardent le fil lorsqu'ils mènent plusieurs travaux en parallèle.

« Préfixer les conversations » est compris comme préfixer leur **titre** (ex. « [API] Corriger le build »), qui sert à les retrouver dans la liste, l'activité, l'export et le récapitulatif. Le texte envoyé à l'agent n'est pas modifié.

## Décision

### Préfixe

- Un **modèle général** (`AppSettings.ConversationTitlePrefix`, Paramètres des agents) et, par projet, un modèle propre (`ProjectConversationPrefixes`, clic droit sur le projet › Préfixe des conversations…). Pour un projet, trois états : suivre le réglage général (clé absente), aucun préfixe (valeur vide), préfixe propre.
- Variables : `{projet}`, `{section}`, `{agent}`, `{date}` (2026-12-01), `{jour}` (01/12), `{semaine}` (S49, semaine ISO), `{heure}` (14h05). Une variable inconnue ou une accolade non refermée est refusée à la saisie. Modèle de 40 caractères au plus ; préfixe développé borné à 60.
- Le préfixe est développé **à l'envoi du premier message** (`AgentSession.TitlePrefix`), au moment où le titre est tiré du message : les conversations déjà nommées ou renommées à la main ne sont jamais renommées. Une conversation enfant prend la section de sa conversation principale.
- Un espace sépare le préfixe du titre, sauf si le préfixe finit par `-`, `_` ou `/` (« JIRA-42 »). Le préfixe n'est pas ajouté deux fois. Une variable vide ne laisse ni crochets vides ni séparateur en tête (« [{section}] » sans section → aucun préfixe).
- Oublier un projet retire aussi son préfixe.

### Récapitulatif

- `DevelopmentRecap` (Cubane.Core) découpe chaque conversation de l'historique en tours (une demande et ce qui suit) et garde ceux dont la **demande** a été envoyée dans la période : journée (minuit à minuit, heure locale) ou semaine du lundi au dimanche.
- Regroupement par projet (le plus actif d'abord, « Hors projet » en dernier), puis par conversation (titre, agent, section, conversation parente, temps d'activité). Pour chaque demande : heure, première ligne de la demande, première phrase de la dernière réponse (un titre Markdown est sauté), marque d'échec (✗) ou de tour sans fin enregistrée (⏸, interrompu ou en cours), nombre de fichiers, actions en échec ou refusées. Puis les fichiers touchés (dernier état : créé puis modifié reste « créé »).
- En tête, « En bref » : projets, conversations, demandes, demandes **à reprendre**, temps d'activité des agents, fichiers, jetons et coût estimé. La semaine ajoute un tableau **jour par jour**.
- Au plus 25 demandes et 20 fichiers listés par conversation ; le reste est compté. Le Markdown passe par `SecretRedactor`.
- Accès : Affichage › Récapitulatif des développements… (Ctrl+Maj+R) pour tous les projets ; clic droit sur un projet (ou sur « Hors projet ») pour ce seul groupe. La fenêtre non modale propose Journée / Semaine, période précédente ou suivante (Alt+← / Alt+→, pas au-delà d'aujourd'hui), Aujourd'hui, **Copier** (Markdown, pour un point d'équipe ou un ticket) et **Enregistrer…** (.md ou .txt, nom proposé « Récapitulatif 2026-12-01.md » ou « Récapitulatif 2026-S49.md »).
- L'historique est lu en arrière-plan ; les sections sont relevées sur le fil de l'interface avant la lecture.

## Limites

- Le récapitulatif ne voit que l'historique local : rien si l'historique est désactivé, rien des conversations supprimées ou élaguées (limite du nombre de sessions conservées), ni du travail fait hors de Cubane ou à la main.
- Les fichiers sont ceux relevés par Cubane après chaque tour (option « suivre les fichiers modifiés ») ; l'attribution peut être incertaine si plusieurs conversations travaillaient dans le même dossier (ADR 0003).
- Un tour qui chevauche minuit compte pour le jour de sa demande.
- Le titre d'une conversation affiché dans le récapitulatif est son titre actuel.
- Pas de génération automatique planifiée ni d'envoi : le récapitulatif est produit à la demande (local d'abord).

## Alternatives écartées

- **Préfixer le message envoyé à l'agent** : modifierait la consigne et consommerait des jetons, sans aider à retrouver les conversations.
- **Renommer les conversations existantes à l'enregistrement du réglage** : écraserait des titres choisis à la main.
- **Faire rédiger le récapitulatif par un agent** : coûteux, non déterministe et dépendant d'un fournisseur ; le récapitulatif local peut toutefois être copié et transmis à un agent pour une synthèse rédigée.
- **Format JSON** : l'export de conversations (ADR 0014) le propose déjà pour les outils ; le récapitulatif vise la lecture humaine.
