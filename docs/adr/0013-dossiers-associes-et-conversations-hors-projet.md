# ADR 0013 — Dossiers associés et conversations hors projet

- **Statut** : acceptée, implémentée ; compilation et tests vérifiés sous Linux (WSL). Rendu inspecté hors écran (Avalonia Headless) ; Windows non vérifié en exécution.
- **Date** : 28 novembre 2026
- **Contexte du cahier des charges** : §3.4 « Associer une session […] à un ou plusieurs espaces de travail selon les capacités retenues »

## Contexte

L'utilisateur demande de pouvoir associer plusieurs dossiers à une conversation et de ne pas être obligé de la rattacher à un projet : une conversation doit pouvoir être lancée dans un projet ou non. Jusqu'ici, une conversation avait exactement un dossier (`WorkingDirectory`), qui était aussi son projet, et aucune conversation n'était possible sans dossier ouvert.

Claude Code et Codex acceptent tous deux `--add-dir <dossier>` (options lues dans l'aide de la version installée) : des dossiers accessibles en plus du dossier courant de la CLI. Une CLI a toujours besoin d'un dossier courant.

## Décision

- **Dossier principal et dossiers associés.** `AgentSessionRecord` garde `WorkingDirectory` (dossier courant de la CLI) et reçoit `AdditionalDirectories` (facultatif). Les dossiers associés sont transmis à chaque tour avec une option `--add-dir` par dossier ; pour Codex, avant `resume`, comme le bac à sable. Ajout et retrait depuis l'en-tête de la conversation (« + Dossier », « × » sur une puce) et, pour toute conversation de la liste, affichée ou non, depuis le sous-menu « Dossiers associés » de son menu contextuel (« Associer un dossier… », un « Retirer » par dossier) ; pris en compte au message suivant, sans changer la date d'activité. Au plus 20 dossiers associés ; un dossier inexistant, relatif ou déjà présent est refusé. Retirer un dossier ne supprime aucun fichier.
- **Dossiers associés au projet.** Le sous-menu « Dossiers du projet » du menu contextuel d'un projet associe un dossier au projet lui-même (réglage `ProjectFolders`, clé : dossier du projet). Toutes les conversations du projet, actuelles et futures, le reçoivent à chaque tour après leurs propres dossiers, sans doublon ; les conversations hors projet n'en reçoivent pas. L'en-tête de la conversation l'affiche comme une puce sans « × » : il se retire depuis le menu du projet. L'infobulle d'une conversation de la liste liste ses dossiers associés puis ceux du projet. Mêmes règles de validation et même limite de 20 dossiers ; l'associer aussi à une conversation du projet est refusé. Retirer le projet de Cubane oublie ses dossiers associés. Aucun fichier n'est supprimé.
- **Conversation hors projet.** Champ `IsStandalone`. Une telle conversation n'appartient à aucun projet ; son dossier principal est un dossier de travail propre géré par Cubane : `<config>/agents/conversations/<id>`. Ce dossier n'est créé qu'au premier message, et il est recréé s'il a disparu. Il est exempté de l'autorisation par dossier, car Cubane l'a créé. Les dossiers associés sont possibles, comme pour une conversation de projet. Les conversations enfants reprennent l'état hors projet et une copie des dossiers du parent.
- **Navigation.** Un groupe « Hors projet » est toujours présent dans la vue Projets et sessions et dans la puce « Projet » de la saisie. Son « + » crée une conversation hors projet ; il n'a pas de dossier à ouvrir dans l'éditeur. Sans projet ouvert, Ctrl+Maj+N, le bouton de nouvelle conversation et le panneau Agents proposent directement une conversation hors projet, au lieu d'exiger l'ouverture d'un dossier. Changer de fournisseur ou supprimer la conversation affichée reste hors projet si elle l'était. La transmission de contexte propose aussi les conversations hors projet. À chaque changement de projet ouvert ou de conversation affichée, Cubane déplie une fois le groupe concerné, les conversations parentes et la section qui la contiennent. Un repli mémorisé auparavant, au démarrage par exemple, ne la cache donc plus. Un repli fait ensuite par l'utilisateur est respecté (complète l'ADR 0011).
- **Sécurité et concurrence.** Avant l'envoi, Cubane demande l'autorisation de tous les dossiers pas encore autorisés, en une seule fois, et à l'ajout d'un dossier. L'avertissement de travail concurrent et le relevé des fichiers modifiés couvrent tous les dossiers : chemins relatifs dans le dossier principal, chemins complets dans les dossiers associés. Le fichier actif est joint s'il appartient à l'un des dossiers.
- **Capacité absente signalée.** Si la CLI installée n'annonce pas `--add-dir`, seul le dossier principal est transmis et le fil le signale, ainsi que l'infobulle de « + Dossier ». Un dossier associé disparu est signalé dans le fil et n'est pas transmis.
- **Compatibilité.** Schéma 1 inchangé : les deux champs sont facultatifs (`IsStandalone` n'est écrit que s'il est vrai). Un ancien historique est une conversation de projet sans dossier associé. Aucun historique n'est réécrit.
- La logique est dans `Cubane.Core` (`ConversationFolders`, `AgentSession`, `WorkspaceActivity`, fournisseurs), testée dans `ConversationFoldersTests` ; les dossiers du projet sont dans `ProjectEntries`, testés dans `ProjectEntriesTests`.

## Alternatives écartées

- **Conversation sans aucun dossier courant** : impossible, les CLI en exigent un. Le dossier personnel de l'utilisateur donnerait à l'agent accès à tout son profil.
- **Dossier hors projet partagé par toutes les conversations** : les agents se marcheraient dessus et les fichiers d'une conversation seraient visibles des autres.
- **Choisir un dossier associé comme dossier principal d'une conversation hors projet** : cela revient à une conversation de projet ; la distinction resterait floue.

## Limites

- Les fichiers d'instructions des dossiers associés (`CLAUDE.md`, `AGENTS.md`) ne sont pas forcément lus par la CLI : seuls ceux du dossier principal le sont par défaut.
- Supprimer une conversation hors projet conserve son dossier de travail et les fichiers que l'agent y a créés ; la confirmation l'indique. Aucun nettoyage automatique.
- Le sélecteur de dossier du système n'a pas été exercé (simulé lors de la vérification). Le parcours complet avec une CLI réelle n'a pas été exécuté.
