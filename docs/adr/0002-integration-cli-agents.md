# ADR 0002 — Intégration des CLI d'agents IA (premier parcours : Claude Code)

- **Statut** : proposée (implémentée ; parcours connecté vérifié sous Windows, voir « Vérifications »)
- **Date** : 26 novembre 2026
- **Contexte du cahier des charges** : §3.3 (agents IA et CLI), §4 (sécurité), §5 étape 2 « Premier parcours IA »

## Décision proposée

1. **Abstraction fournisseur** (`Cubane.Core.Agents`) : `IAgentProvider` expose la détection (installation, version, connexion, modes d'autorisation réellement acceptés), la commande de connexion officielle et l'exécution d'un tour sous forme d'événements communs (`UserPrompt`, `SessionStarted`, `AssistantText`, `ToolCall`, `ToolResult`, `TurnCompleted`, `AgentError`, `AgentNotice`). Les capacités sont déclarées (`AgentCapabilities`) ; une capacité absente est signalée, jamais simulée.
2. **Claude Code en premier**, via sa CLI officielle en mode non interactif :
   `claude -p --output-format stream-json --verbose --permission-mode <mode> --permission-prompts none [--include-partial-messages] [--model M] [--resume ID] [--allowedTools …]`.
   `--include-partial-messages` (ajouté le 27/11/2026, seulement si l'aide de la version installée le mentionne) diffuse le texte de la réponse par morceaux (`stream_event` / `text_delta`) : Cubane les affiche au fil de l'eau sans les enregistrer ; le message `assistant` complet qui suit fait foi. Les morceaux des sous-agents et des entrées d'outils sont ignorés.
   Le message est transmis sur l'entrée standard, pas sur la ligne de commande (pas de problème d'échappement ni de longueur). **Un processus par tour** ; la conversation continue avec `--resume` et l'identifiant de session renvoyé par l'événement `init`.
3. **Authentification** : uniquement celle de la CLI. Cubane lit l'état avec `claude auth status --json` et, à la demande de l'utilisateur, ouvre `claude auth login` dans un **terminal externe** (le terminal intégré n'a pas encore de pseudo-terminal). Cubane ne lit, ne transmet ni ne stocke aucun identifiant.
4. **Contrôle des actions** :
   - modes proposés : ceux qu'annonce `claude --help` parmi `plan`, `manual`/`default`, `dontAsk`, `acceptEdits`, `auto` (avec confirmation). `bypassPermissions` n'est **pas** proposé ;
   - `--permission-prompts none` : une action qui demanderait une approbation est refusée au lieu de bloquer le tour. Les refus (`permission_denials`) sont affichés à la fin du tour, avec la marche à suivre ;
   - liste d'outils autorisés (`--allowedTools`) saisie par l'utilisateur ;
   - **autorisation par dossier** demandée par Cubane avant la première exécution, puisque `-p` saute la demande de confiance de la CLI ;
   - bouton **Arrêter** : arrêt du processus et de ses enfants.
5. **Coûts et limites visibles** : notice permanente dans le panneau ; récapitulatif de chaque tour avec durée, étapes et coût estimé (`total_cost_usd`, présenté comme un équivalent API). Avertissement si `ANTHROPIC_API_KEY` est définie, car la CLI facturerait alors à l'usage. La source des identifiants (`apiKeySource`) est affichée au début de session.
6. **Historique** : un fichier JSON par session dans `<config>/agents/sessions/`, filtré par dossier de projet, limité à `AgentHistoryMaxSessions` (100 par défaut), désactivable (`AgentHistoryEnabled`). Les secrets reconnus (clés Anthropic/OpenAI/GitHub/Google/AWS/Slack, JWT, `Bearer`, clés privées, affectations `password=`/`token:`…) sont masqués à l'écriture (`SecretRedactor`, heuristique).
7. **Codex (OpenAI)** — intégré le 27/11/2026 (`CodexProvider`, `CodexStreamParser`), à la demande de l'utilisateur pour choisir les modèles GPT :
   - commande : `codex exec [--sandbox M | --approve-for-me] [resume] --json --skip-git-repo-check [--model X] [ID] -`. Le message passe sur l'entrée standard (`-`), jamais dans la ligne de commande. Le bac à sable se règle **avant** `resume` (la sous-commande ne l'accepte pas). `--skip-git-repo-check` car Cubane a déjà fait autoriser le dossier, qui n'est pas forcément un dépôt Git ;
   - modes proposés : `read-only` (Lecture seule, par défaut et repli pour tout mode inconnu), `workspace-write` (Modifier le projet) et `--approve-for-me` (Automatique, signalé comme risqué, seulement s'il figure dans `codex exec --help`). `danger-full-access` et `--dangerously-bypass-approvals-and-sandbox` ne sont jamais proposés. En mode non interactif, Codex refuse de lui-même ce qui demanderait une approbation ;
   - flux JSONL : `thread.started` (identifiant de reprise), `item.started/updated/completed` (`agent_message`, `command_execution`, `file_change`, `mcp_tool_call`, `web_search`, `todo_list`, `error`… ; `reasoning` n'est pas affiché ; types inconnus résumés), `turn.completed` (jetons consommés, affichés en fin de tour ; pas de coût), `turn.failed`, `error` (avertissement non bloquant, ex. reconnexion) ;
   - modèles : lus à la détection dans `codex debug models --bundled` (catalogue livré avec la CLI, sans réseau), entrées `visibility = "list"` triées par `priority`. Rien n'est figé dans Cubane ; si la commande échoue, seuls « Par défaut » et « Autre… » restent, avec un avertissement ;
   - connexion : `codex login status` (code 0 = connecté ; seule la méthode, ChatGPT ou clé API, est retenue : la sortie peut contenir un extrait de clé). Avertissement si `OPENAI_API_KEY` ou `CODEX_API_KEY` est définie. « Se connecter » lance `codex login` dans un terminal externe ;
   - réglages : `AgentProviders["codex"]` (`Model`, `PermissionMode`, `ExecutablePath`) ; pas de liste d'outils autorisés (option masquée).
   - *Vérifié avec Codex CLI 0.172.0 sous Windows : aide de `exec` et `exec resume`, `login status`, `debug models --bundled`, noms des événements et champs dans l'exécutable. Non vérifié : un tour réel lancé depuis Cubane (consomme le quota de l'utilisateur), Linux, le lancement par `codex.cmd` (Windows/npm).*

   **Gemini** : détection et version seulement, affiché comme « non intégré ».
8. **Choix du modèle** (`AgentModelCatalog`) : liste « Par défaut » (option `--model` omise), alias `opus`, `sonnet`, `haiku` (« dernière version », résolus par la CLI), versions fixes (`claude-fable-5-2`, `claude-opus-5-5`, `claude-sonnet-5-5`, `claude-haiku-5-5`, `claude-opus-5`, `claude-sonnet-5`, `claude-haiku-4-5` ; liste indicative à tenir à jour, 27/11/2026, à la demande de l’utilisateur) et « Autre… » pour tout autre identifiant. Un identifiant saisi est vérifié (caractères usuels, pas de « - » initial, 100 caractères au plus) avant enregistrement et avant chaque tour. Le modèle est transmis à chaque tour, donc un changement s'applique au message suivant d'une session en cours (reprise avec `--resume`) ; il est enregistré dans `AgentProviders["claude-code"].Model` (miroir `AgentModel`). *Non vérifié avec une CLI installée : la liste d'alias acceptée par la version locale.*
9. **Contexte transmis** : option « Joindre le fichier actif » qui ajoute au message une ligne explicite (chemin relatif et ligne), visible dans le fil. Les sessions sont propres à chaque dossier de projet.

## Vérifications effectuées (Claude Code 2.1.332, Windows 11)

- Options et modes lus dans `claude --help` ; `auth status --json` renvoie `loggedIn`, `authMethod`, `apiProvider`.
- Format du flux observé sur une exécution réelle : `system/init` (session_id, model, permissionMode, apiKeySource, claude_code_version), message `assistant` avec `"error": "authentication_failed"` quand l'utilisateur n'est pas connecté, puis `result` (`is_error`, `total_cost_usd`, `permission_denials`, `terminal_reason`). Dans `result`, « type » n'est pas forcément la première propriété.
- Parcours « non connecté » vérifié dans l'application : erreur affichée avec l'indication de connexion, tour récapitulé, session enregistrée.
- Lancé depuis une session Claude (application de bureau, CLI, SDK), Cubane hérite d'une trentaine de variables de cette session (identifiants de session, jeton de messagerie interne, `CLAUDE_CODE_SIMPLE`, `ANTHROPIC_BASE_URL`…). `CLAUDE_CODE_SIMPLE` force une authentification par clé API seulement : la CLI se déclare alors « non connectée ». Cubane retire les variables propres à la session hôte (`CliProcess.HostSessionVariables`) et **signale** celles qui modifient l'authentification sans les supprimer, car l'utilisateur a pu les définir volontairement.

- Tour réel avec un compte connecté (abonnement Claude, sans clé API), dans l'application : 1er tour avec l'outil `Read` et réponse ; 2e tour repris sur le même identifiant de session (`--resume`), écriture `Write` de `notes.txt` refusée par le mode « demander » avec `--permission-prompts none`, refus listé dans le récapitulatif, fichier non créé. Coût estimé affiché (~0,06–0,08 $ équivalent API). La CLI renvoie le mode `default` quand `manual` est demandé : les deux sont traités comme équivalents.
- Réouverture d'une session enregistrée depuis la vue « Projets et sessions » de la barre latérale.

**Non vérifié** : le bouton de connexion (terminal externe) sous Windows et Linux ; tout le parcours sous Linux.

## Alternatives écartées pour l'instant

- **API Anthropic directe** : facturation à l'usage imposée, contraire au §3.3.
- **Processus persistant (`--input-format stream-json`) avec réponses aux demandes d'autorisation** (`--permission-prompts host`) : permettrait d'approuver chaque action en direct. Plus complexe et dépendant d'un protocole de contrôle à vérifier ; **c'est l'évolution prévue** pour un contrôle fin des actions.
- **Pilotage de l'interface interactive dans un pseudo-terminal** : fragile (analyse d'écran), et pas de pseudo-terminal pour l'instant.

## Risques

- Le format `stream-json` et les noms des modes évoluent selon les versions : la détection lit l'aide de la version installée et le parseur ignore les types inconnus. Les tests utilisent des extraits réels.
- Le masquage des secrets est heuristique : l'historique peut contenir des données sensibles du projet. Il reste local et peut être désactivé.
- `auto` délègue la décision au classifieur de Claude Code : il est proposé avec confirmation et sa description renvoie à la documentation officielle.

## Évolution du 30 novembre 2026 : réflexion résumée et outils de tâches

Constaté sur de vrais tours avec Claude Code 2.1.332 (Windows 11, modèle claude-opus-4-8) lancés comme le fait Cubane (`-p --output-format stream-json …`) :

- les blocs `thinking` arrivent **vides** (signature seule) : il n'y a pas de réflexion à afficher ;
- les outils de liste de tâches (`TodoWrite`, `TaskCreate`, `TaskUpdate`) **ne sont pas proposés** à l'agent, qui écrit alors sa liste en cases à cocher Markdown dans sa réponse ;
- le réglage `showThinkingSummaries` passé par `--settings` reste sans effet dans ce mode.

Décision, à la demande de l'utilisateur :

- **`--thinking-display summarized`** est ajouté à chaque tour : la CLI transmet alors un résumé de la réflexion (souvent en anglais). L'option n'apparaît pas dans `--help` et ne peut donc pas être détectée. **Repli** : si la CLI échoue sans rien produire et que sa sortie d'erreur rejette cette option (« unknown option », « invalid »…), le même tour est relancé sans elle (sans risque : rien n'a été exécuté), un avis l'indique dans le fil, et l'option n'est plus tentée pour ce couple exécutable/version jusqu'au redémarrage de Cubane.
- **`CLAUDE_CODE_ENABLE_TODO_TOOLS=1`** est défini dans l'environnement de la CLI, sauf si l'utilisateur l'a déjà défini : les outils `TaskCreate`/`TaskUpdate` deviennent disponibles. Variable non documentée ; une version qui l'ignore n'en est pas affectée.

- **Consigne de liste de tâches** (`--append-system-prompt`, option documentée et détectée dans l'aide, `TaskListHint`) : à partir de trois étapes ou de plusieurs fichiers, l'agent est invité à créer une tâche par étape avec `TaskCreate`, à les faire avancer avec `TaskUpdate`, et à ne pas écrire de cases à cocher dans sa réponse ; pas de tâches pour une question ou une action unique. Sans cette consigne, l'agent n'a utilisé les outils de tâches dans aucun des quatre essais réels (il écrivait une liste Markdown) ; une première formulation qui laissait une échappatoire (« pour une demande simple, n'en crée pas ») n'a pas suffi.

Limites : la consigne change le comportement de l'agent. Sur l'essai réel de cinq fichiers, il a créé les cinq tâches et les a fait avancer une à une, mais il a écrit les fichiers l'un après l'autre au lieu de les écrire en parallèle : 74 s au lieu d'environ 40 s, avec davantage d'appels d'outils et donc de jetons. L'agent reste libre de ne pas suivre la consigne. Elle se désactive dans Paramètres des agents > Général > « Plan de l'agent » (réglage `AgentTaskListHint`, activé par défaut, y compris pour un fichier de préférences antérieur) ; le changement vaut à partir du message suivant. La réflexion résumée et la variable des outils de tâches ne dépendent pas de ce réglage. Essai réel avec le réglage désactivé, même demande de cinq fichiers : aucune tâche créée, cinq écritures directes en 40 s (22 appels d'outils avec la consigne, 5 sans) ; Cubane n'affiche alors pas de carte de plan, seulement la ligne de réflexion. Ces deux réglages reposent sur un comportement non documenté qui peut changer. Validation : `ClaudeThinkingDisplayTests` (fausse CLI sous Linux : option refusée puis mémorisée, option acceptée, variable transmise) et un tour réel via `ClaudeCodeProvider` qui reçoit bien un `ThinkingEvent` non vide.
