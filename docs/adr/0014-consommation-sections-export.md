# ADR 0014 — Jauge de consommation, sections de conversations et export

- **Statut** : acceptée, implémentée. Compilation et tests vérifiés sous Linux (WSL). Rendu, menus et rangement vérifiés dans la fenêtre de Cubane en rendu sans affichage (Avalonia Headless, WSL, configuration temporaire, thèmes sombre et clair). Non vérifié sous Windows ni avec un tour réel de CLI.
- **Date** : 30 novembre 2026
- **Contexte du cahier des charges** : §3.3 et §3.4 (suivi des agents, organisation des sessions par projet)

## Contexte

L'utilisateur demande trois choses :

1. une petite jauge ronde des jetons consommés, avec une estimation, la limite d'usage et des détails, dont les conversations qui consomment le plus ;
2. des sections dans les projets, pour y ranger les conversations ;
3. l'export des réponses des agents, pour garder une trace de ce qui a été fait.

Données disponibles dans les flux des CLI :

- **Claude Code** (`stream-json`). `result` porte `usage` (entrée, sortie, lecture et écriture du cache) et `modelUsage[*].contextWindow`. Chaque message `assistant` porte `message.usage`, d'où la taille du contexte. `rate_limit_event` porte `rate_limit_info` : `status` (`allowed`, `allowed_warning`, `rejected`), `resetsAt` (secondes Unix), `rateLimitType` (`five_hour`, `seven_day`…) et, seulement à l'approche de la limite, `utilization`. Ce format a été lu dans le binaire installé ; aucune documentation publique ne le garantit.
- **Codex** (`exec --json`). `turn.completed` porte `usage`, où `input_tokens` inclut `cached_input_tokens`. Codex ne communique aucune limite d'usage.

## Décision

### Consommation

- `TurnCompletedEvent` reçoit :
  - `Usage` (`TokenUsage` : entrée, sortie, cache lu, cache écrit) ;
  - `ContextTokens`, la taille du contexte au dernier appel du tour ;
  - `ContextWindow`.
- Les limites et la taille du contexte en cours de tour arrivent par des événements **transitoires** (`UsageLimitEvent`, `ContextUsageEvent`), jamais écrits dans l'historique.
- La dernière limite connue par fournisseur et par fenêtre est conservée dans `agents/usage-limits.json`. Une utilisation connue est gardée tant qu'un nouvel événement de la même fenêtre n'en apporte pas d'autre. Une limite dont la réinitialisation est passée est ignorée.
- **Jauge du rail** (sous la cloche d'activité). Elle choisit, dans l'ordre :
  1. la limite annoncée par la CLI la plus avancée ;
  2. sinon le budget personnel (`UsageTokenBudget`, jetons sur 5 heures, saisi dans le panneau) ;
  3. sinon le remplissage du contexte de la conversation affichée.

  Elle passe en couleur d'avertissement à partir de 80 % ou si la limite est atteinte.
- **Panneau** (clic sur la jauge). Il présente :
  - les limites d'usage, avec la réinitialisation et une projection au rythme actuel ;
  - la conversation affichée (jetons, coût, contexte) ;
  - les périodes (5 h, aujourd'hui, 7 jours, tout l'historique) et le rythme récent ;
  - les conversations qui consomment le plus sur 7 jours (clic : ouvre la conversation) ;
  - la consommation par projet, par agent, et sur les 7 derniers jours ;
  - le budget personnel.

  Les statistiques sont calculées en arrière-plan sur l'historique local (`UsageStatistics` dans `Cubane.Core`).
- **Projection.** Pour la fenêtre de 5 heures, elle se fonde sur le rythme des 5 dernières heures. Pour une fenêtre plus longue, elle utilise le rythme moyen depuis le début de cette fenêtre, sinon une semaine se projetterait sur quelques heures intenses.
- Les coûts sont des **équivalents API** fournis par la CLI. Le récapitulatif de chaque tour indique désormais les jetons et le remplissage du contexte.

### Sections

- Les sections sont stockées dans un fichier à part, `agents/sections.json`, par projet (clé : le chemin du projet, ou `*standalone` pour « Hors projet »). L'historique des conversations n'est ni modifié ni réécrit.
- Seules les **conversations principales** se rangent ; leurs enfants les suivent. Une section peut rester vide. Elle se replie, se renomme, se déplace (Monter, Descendre) et se supprime : ses conversations redeviennent « sans section », rien n'est supprimé. Au plus 50 sections par projet, noms de 60 caractères au plus, uniques dans le projet (casse ignorée).
- Les rattachements à des conversations disparues sont élagués à l'actualisation. La conversation affichée est épargnée, même encore vide, pour qu'une conversation créée depuis le « + » d'une section y reste.

### Export

- L'export porte sur une conversation (avec ou sans ses enfants), une section ou un projet entier.
- Deux contenus sont proposés :
  - **Rapport complet** : synthèse (tours, jetons, coût, fichiers touchés), puis pour chaque tour la demande, la réponse, les outils et leurs échecs, les fichiers modifiés et le récapitulatif ;
  - **Réponses seulement**.
- Le format suit l'extension choisie : Markdown (`.md`, `.txt`) ou JSON structuré (`.json`).
- La réflexion n'est pas exportée. Le texte passe par `SecretRedactor`.
- Un bloc de code laissé ouvert par l'agent est refermé, pour ne pas avaler la suite du document.
- Écriture atomique ; le dialogue système demande confirmation avant d'écraser un fichier existant.

### Évolution du 01/12/2026 : sous-sections et icônes

- **Sous-sections.** `ConversationSection.ParentId` (omis pour le premier niveau) imbrique les sections sur `MaxDepth` = 3 niveaux. La limite de 50 sections par projet compte les sous-sections. L'ordre de la liste reste l'ordre d'affichage entre sœurs ; `Tree` produit l'arbre en profondeur d'abord. Un parent disparu, ou une boucle de parents (fichier modifié à la main), remet la section au premier niveau sans erreur.
- Les noms sont uniques **parmi les sections sœurs** (deux sections peuvent avoir chacune une sous-section « Tests »).
- Supprimer une section ne supprime rien d'autre : ses sous-sections et ses conversations **remontent d'un niveau** (au premier niveau, les conversations redeviennent « sans section »).
- « Déplacer vers… » place une section, avec ses sous-sections et ses conversations, dans une autre section ou au premier niveau : pas dans elle-même ni dans ses descendants, profondeur et nom compatibles. Monter et Descendre agissent entre sœurs.
- Replier une section masque ses sous-sections ; le compteur d'une section inclut ses sous-sections ; l'export d'une section les inclut et indique le chemin (« Front › Bugs »).
- **Icônes.** Une icône est un texte : `glyph:<id>` pour une icône au trait du catalogue `ItemIcons` (Cubane.Core, tracés SVG 24×24), sinon un émoji (2 caractères visibles au plus). Vide : icône par défaut. Celle d'une section est dans `sections.json` (`Icon`), celle d'un projet dans les préférences (`ProjectIcons`, oubliée avec le projet). Le groupe « Hors projet » garde son icône. Le choix se fait dans un sélecteur (menu contextuel › Changer l'icône…).

## Piège rencontré

`SecretRedactor`, appliqué au JSON de l'historique, masque toute valeur de 6 caractères ou plus dont la clé contient « token ». Des champs comme `CacheReadTokens: 340000` rendaient donc l'historique illisible, et les conversations disparaissaient de la liste.

Les champs JSON s'appellent donc `Input`, `Output`, `CacheRead`, `CacheWrite` et `ContextSize`, et les totaux calculés ne sont pas sérialisés. Un test d'aller-retour avec de grandes valeurs protège ce point.

## Limites

- La part consommée d'une limite n'est connue que lorsque Claude Code la communique, c'est-à-dire près de la limite. Sinon, le panneau affiche l'état et l'heure de réinitialisation.
- Codex n'annonce aucune limite.
- L'usage fait **hors de Cubane** (CLI dans un terminal, autre machine) n'est pas compté dans les statistiques.
- Le format de `rate_limit_event` n'est pas documenté publiquement et peut changer.
- L'export de la conversation affichée en cours de tour ne contient que ce qui est déjà enregistré.

## Alternatives écartées

- **Interroger un point d'accès d'usage du fournisseur** : il exigerait des identifiants hors des CLI, ce que Cubane évite (ADR 0002).
- **Ranger les sections dans chaque conversation** : chaque déplacement aurait réécrit l'historique, et supprimer une section aurait exigé de modifier toutes ses conversations.
- **Export HTML ou PDF** : le Markdown se lit partout et se convertit facilement ; le JSON sert aux outils.
