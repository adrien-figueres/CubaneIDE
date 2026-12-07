# ADR 0012 — Suivi des sous-agents, tâches et commandes lancés par les agents

- **Statut** : acceptée, implémentée et vérifiée sous Windows (rendu sur bureau invisible) ; Linux non vérifié
- **Date** : 27 novembre 2026
- **Contexte du cahier des charges** : §1 « Extensible et observable », §3.4 « suivi de leur progression et consultation de leurs résultats »

## Contexte

L'utilisateur veut voir quelque part les agents ou tâches lancés par un agent. Pendant un tour, Claude Code peut déléguer à des **sous-agents** (outil `Agent`, anciennement `Task`), tenir une **liste de tâches** (`TodoWrite`, ou `TaskCreate`/`TaskUpdate` selon la version) et lancer des **commandes en arrière-plan** (`Bash` avec `run_in_background`). Tout cela passe déjà dans le flux `stream-json`, mais Cubane le rangeait à plat dans le volet d'activité. Les appels des sous-agents se mélangeaient à ceux de l'agent principal. L'utilisateur a choisi d'afficher ce suivi à deux endroits : dans la conversation et dans une vue globale.

## Décision

- **Rattachement** : `ToolCallEvent` et `ToolResultEvent` reçoivent un champ facultatif `ParentToolUseId`, lu dans le champ `parent_tool_use_id` de la CLI. Il est enregistré dans l'historique ; un historique ancien se relit sans ce champ (agent principal). Dans le volet d'activité, l'outil d'un sous-agent s'intitule « ↳ Sous-agent · Outil ».
- **Modèle** (`Cubane.Core.Agents.AgentWork`) : fonction pure qui reconstitue, à partir des événements d'une session :
  - les sous-agents **du dernier tour** : description, type, état, nombre d'actions et dernière action, durée ;
  - les commandes en arrière-plan du dernier tour ;
  - la **dernière** liste de tâches de l'agent principal, sur toute la session (les listes des sous-agents sont ignorées).
- **États honnêtes** : un sous-agent sans résultat est « En cours » tant que le tour tourne, puis « Interrompu ». Un sous-agent ou une commande lancés en arrière-plan sont marqués « fin non suivie », car la CLI ne rapporte pas leur fin dans le flux du tour. Une commande arrêtée par `KillShell`/`KillBash`/`TaskStop` est « Arrêtée ». Chaque état est écrit en toutes lettres et doublé d'un symbole, sans dépendre de la couleur.
- **Dans la conversation** : un volet replié par défaut, au-dessus de la saisie. Il n'apparaît que si la session affichée a lancé quelque chose. Son en-tête résume l'état (« 1 sous-agent en cours sur 2 · 2/5 tâches · 1 commande en arrière-plan ») et la tâche en cours. Déplié, il montre le détail (240 px au plus, avec défilement).
- **Vue globale « Activité des agents »** : dans la barre d'activité (Ctrl+Maj+Y, menu Affichage). Elle regroupe les sessions chargées dont un tour tourne ou qui ont lancé des travaux, tours en cours d'abord. Cliquer sur une session l'affiche. Un point sur l'icône signale un agent en cours. Le bouton « N agents en cours » de la barre d'état ouvre cette vue et compte aussi les sous-agents en cours.
- **Rafraîchissement** : le calcul est refait au plus une fois par passage du répartiteur, et les textes de réponse ne le déclenchent pas. Les durées avancent chaque seconde tant qu'un sous-agent tourne. Les lignes sont mises à jour en place.

## Limites

- La vue globale ne montre que les sessions chargées en mémoire : les tours en cours et la session affichée. Une session terminée et quittée disparaît de la vue ; son suivi réapparaît quand on la rouvre.
- La fin d'un sous-agent ou d'une commande en arrière-plan n'est pas suivie au-delà du tour. Les sous-agents imbriqués (un sous-agent qui en lance un autre) sont comptés comme des actions de leur parent.
- Les noms d'outils et le format des résultats (`ID: …`, `Task #N`) suivent Claude Code 2.1.x. Une évolution du format dégrade le suivi (tâches ou identifiants absents) sans casser le fil. Les autres fournisseurs n'alimentent ce suivi que s'ils produisent des événements équivalents.
- Ne sont pas prévus : le pilotage (arrêter un seul sous-agent) et la persistance du repli du volet.

## Validation

`AgentWorkTests` (8 tests) couvre la lecture du parent, la compatibilité de l'historique, les états des sous-agents, la limite au dernier tour, les commandes en arrière-plan, `TodoWrite`, `TaskCreate`/`TaskUpdate` et les entrées malformées. Suite complète : 480 tests réussis, 1 ignoré (WSL). Le rendu a été vérifié par captures sur bureau invisible, avec deux sessions simulées en cours : thèmes sombre et clair, largeurs 1280 et 760, volet replié et déplié. L'arrêt des tours fait passer les sous-agents sans résultat à « Interrompu ».

## Évolution du 28 novembre 2026

La vue latérale globale et le bouton de la barre d’état sont remplacés par une notification en haut à gauche : cloche avec compteur des agents en cours. Un clic, Ctrl+Maj+Y ou Affichage > Activité des agents ouvre le même menu déroulant, sans changer le panneau latéral. Le menu montre les activités des conversations chargées, avec les tours en cours en premier, les sous-agents, tâches et commandes et leurs états. Chaque carte est accessible au clavier ; cliquer sur une activité ferme le menu et affiche directement sa conversation. Sans activité, un message explicite apparaît. Une ancienne préférence de vue « work » revient aux conversations. Les limites de suivi et de chargement des sessions restent celles décrites ci-dessus.
## Évolution du 30 novembre 2026 : plan et réflexion visibles dans le fil

L'utilisateur veut voir, comme dans Claude, les étapes que l'agent se fixe et ce qu'il est en train de faire après un prompt.

- **Plan du tour** : `AgentPlanTracker` (Core) suit la liste de tâches de l'agent principal événement par événement (`TodoWrite`, `TaskCreate`/`TaskUpdate`, et désormais la liste de tâches de Codex). Quand elle est écrite ou modifiée pendant un tour, une carte « Plan de l'agent · 2/5 » apparaît sous la ligne « En réflexion… » de ce tour, **toujours visible, sans dépliage** : une ligne par étape, symbole et état (info-bulle et nom accessible), étape en cours en gras sous sa forme active, étapes terminées barrées. Pendant le tour, l'en-tête de la carte indique aussi « Étape 2/5 · … » ; quand tout est fait, « Terminé ». Chaque tour garde le plan tel qu'il était à sa fin ; une étape restée « en cours » à la fin du tour n'est plus mise en avant (ni gras ni couleur d'accent). `AgentWork.Build` utilise le même suivi. Dans le volet au-dessus de la saisie, une fois le tour fini, une tâche laissée « en cours » n'est plus annoncée (« En cours : … » et point animé retirés, plus de mise en avant) : `AgentWorkSnapshot.TurnRunning` conditionne `CurrentTodo` et `HasActivity`.
- **Réflexion** : nouvel événement `ThinkingEvent` (discriminant `thinking` dans l'historique), lu dans les blocs `thinking` de Claude Code et `reasoning` de Codex, pour l'agent principal seulement. Il est rangé dans le volet d'activité (« Réflexion », en italique, sans les marques Markdown de gras ou de titre) et, pendant le tour, la première ligne de la dernière réflexion s'affiche sous « En réflexion… ». C'est le texte que la CLI transmet (souvent un résumé) ; un bloc vide ou masqué (`redacted_thinking`) n'affiche rien et rien n'est reconstitué, conformément au §3.3.1.

Limites : la CLI n'écrit un plan que si l'agent choisit de tenir une liste de tâches (tâches en plusieurs étapes) ; sinon seule l'activité habituelle apparaît. La réflexion n'arrive qu'en fin de bloc (pas d'affichage progressif) et peut être absente selon le modèle. `AgentPlanTests` (10 tests) couvre le suivi, la lecture de la réflexion et les libellés. Rendu vérifié par captures Avalonia sans affichage (Skia, sous WSL) avec une session simulée : thèmes sombre et clair, largeurs 1100 et 600, tour en cours, volet déplié et tours terminés. Essais avec la vraie CLI (Claude Code 2.1.332) : la réflexion n'est transmise qu'avec l'option `--thinking-display summarized` et les outils de tâches qu'avec la variable `CLAUDE_CODE_ENABLE_TODO_TOOLS` ; Cubane les active, avec repli (voir l'évolution du 30/11/2026 de l'ADR 0002). Sans consigne, l'agent n'utilisait pas les outils de tâches ; avec la consigne ajoutée par Cubane (ADR 0002), un tour réel de cinq fichiers a produit cinq tâches suivies jusqu'au bout. Rejoué dans Cubane, ce tour réel affiche la réflexion, « Étape 3/5 · … » pendant le travail, puis les cinq étapes cochées et « Terminé ».
