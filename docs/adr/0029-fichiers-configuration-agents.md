# ADR 0029 — Édition documentée des fichiers des agents

- **Statut** : acceptée, implémentée. Compilation, tests Core et parcours graphique Windows sur bureau invisible vérifiés ; rendus sombre, clair et fenêtre étroite examinés. Prise en compte par les CLI réelles et interface Linux non vérifiées. WSL inaccessible pendant la validation.
- **Date** : 4 décembre 2026
- **Contexte** : permettre à l’utilisateur de configurer les fichiers natifs des agents depuis Cubane, en s’appuyant sur leurs documentations officielles.

## Parcours

**Affichage › Paramètres des agents › Fichiers des agents › Configurer les fichiers des agents…** ouvre un éditeur indépendant. Il utilise initialement le dossier de travail de la conversation affichée, ou celui de l’éditeur. Le sélecteur de dossier permet de cibler un autre projet ou un sous-dossier.

Pour Claude Code, Codex et Gemini CLI, un catalogue distingue les fichiers du projet de ceux du profil utilisateur. Il présente leur rôle, leur chemin exact, un lien vers la documentation officielle et quelques règles de priorité. La consultation ne crée aucun fichier. Les réglages administrés et fichiers d’authentification ne sont pas proposés.

Les instructions Markdown disposent d’un modèle et d’un formulaire (contexte, conventions, compilation, tests, contraintes) qui ajoute uniquement les sections renseignées au brouillon. Aucune commande ni connaissance du projet n’est inventée. L’utilisateur peut modifier le texte librement. Les modèles JSON sont des objets vides et le modèle TOML contient seulement des commentaires : aucun modèle, permission, hook ou commande n’est activé par défaut.

## Emplacements et sources

Documentations consultées le **04/12/2026** ; catalogue livré avec Cubane, sans récupération réseau au démarrage.

| Agent | Instructions proposées | Configuration proposée | Sources |
|---|---|---|---|
| Claude Code | Projet : `CLAUDE.md`, `.claude/CLAUDE.md`, `CLAUDE.local.md` ; utilisateur : `CLAUDE.md` | Projet : `.claude/settings.json`, `.claude/settings.local.json` ; utilisateur : `settings.json` | [Instructions](https://code.claude.com/docs/en/memory), [réglages](https://code.claude.com/docs/en/settings) |
| Codex | Projet et utilisateur : `AGENTS.md`, `AGENTS.override.md` | Projet : `.codex/config.toml` ; utilisateur : `config.toml` | [Instructions](https://developers.openai.com/codex/guides/agents-md), [réglages](https://developers.openai.com/codex/config-basic) |
| Gemini CLI | Projet et utilisateur : `GEMINI.md` | Projet : `.gemini/settings.json` ; utilisateur : `settings.json` | [Instructions](https://geminicli.com/docs/cli/gemini-md/), [réglages](https://geminicli.com/docs/reference/configuration/) |

Les racines utilisateur sont `~/.claude`, `~/.codex`, `~/.gemini`. Les variables héritées par Cubane sont respectées : `CLAUDE_CONFIG_DIR` et `CODEX_HOME` désignent directement les deux premières racines ; `GEMINI_CLI_HOME` désigne le parent de `.gemini`. Un chemin relatif dans ces variables est refusé pour éviter un emplacement ambigu.

Les différences restent explicites : un `AGENTS.override.md` non vide remplace `AGENTS.md` au même niveau pour Codex ; Gemini peut changer le nom de ses instructions via `context.fileName` ; les versions récentes de Claude peuvent aussi lire `AGENTS.md`, selon les fichiers présents et ses réglages. Cubane n’essaie pas de calculer la configuration effective complète. Les options de modèle et d’autorisation déjà passées par Cubane à la CLI peuvent être prioritaires sur les fichiers.

## Enregistrement et protection des données

- Brouillons distincts en mémoire par chemin pendant l’ouverture de la fenêtre. Changer de fichier ou d’agent ne les efface pas ; quitter demande confirmation s’ils sont modifiés.
- Enregistrement séparé de celui des préférences Cubane : le chemin, la portée et la création ou le remplacement sont confirmés explicitement. Annuler les préférences Cubane ne revient pas sur les fichiers déjà enregistrés.
- Édition limitée à 1 Mio. Décodage avec le service texte existant, préservation de l’encodage et des fins de ligne dominantes ; uniformisation des fins mixtes annoncée à la confirmation.
- Vérification SHA-256 du contenu disque avant écriture ; apparition, disparition ou modification depuis le chargement refuse l’enregistrement en conservant le brouillon. Création sans remplacement ; remplacement par fichier temporaire voisin, avec les primitives existantes de remplacement atomique. Aucune promesse de verrouillage contre les processus externes entre la dernière vérification et le remplacement.
- Liens symboliques et jonctions dans le chemin refusés ; aucun lien ni import Markdown n’est suivi par cet éditeur. Un fichier binaire n’est pas édité.
- Refus lorsqu’un tampon de ce fichier est modifié dans l’éditeur principal, qu’un agent Cubane travaille dans son dossier, ou qu’un agent du fournisseur concerné est actif lors d’une modification de profil utilisateur. Contrôle rejoué après confirmation. Les CLI lancées hors de Cubane ne sont pas suivies.
- Validation d’un objet JSON : JSON strict pour Claude ; commentaires tolérés pour Gemini, sans virgules finales, conformément à son [chargement officiel](https://github.com/google-gemini/gemini-cli/blob/main/packages/cli/src/config/settings.ts). Aucun objet n’est régénéré : clés inconnues, ordre et commentaires valides restent dans le texte. Les schémas de clés et la syntaxe TOML ne sont pas validés ; l’interface le précise.

## Limites

L’utilisateur doit ouvrir une nouvelle conversation pour vérifier la prise en compte ; aucun rechargement effectif d’une CLI en cours n’est affirmé. Gemini reste seulement détecté par Cubane. Les profils WSL, les noms personnalisés d’instructions, les imports, les règles de sous-dossiers et les politiques administrées ne sont pas inventoriés automatiquement. Aucune modification de `.gitignore`, installation ni commande d’agent n’est effectuée. Les fichiers restent des fichiers locaux natifs des agents, distincts des préférences Cubane.

Tests `AgentConfigurationTests` : catalogue et racines, variables d’environnement, consultation sans création, génération de sections, JSON strict ou commenté selon le fournisseur, clés inconnues, fichiers anciens, encodages, confirmation, conflits de contenu, apparition/disparition, limites et refus des liens lorsque la plateforme permet leur création.

Validation graphique reproductible : `powershell -NoProfile -ExecutionPolicy Bypass -File tools/Invoke-HiddenDesktop.ps1 dotnet run --project tools/AgentConfigurationSmoke --configuration Release`. Le programme utilise des profils temporaires pour les trois fournisseurs, teste lecture, brouillons, garde de tampon, confirmation et création, validation JSON et rendus à 1040 et 640 px. Captures dans `artifacts/agent-files-*.png`.

## Évolution du 04/12/2026 — Dossiers `.claude` des projets

Le clic droit sur un projet propose **Dossier .claude du projet…**. Le même bouton figure pour Claude Code dans l’éditeur des fichiers des agents, avec le dossier de projet choisi. Cette fenêtre consulte un niveau à la fois et permet de créer explicitement `.claude`, puis ses sous-dossiers, sans créer de structure à la simple ouverture.

La référence est la [documentation officielle du répertoire `.claude`](https://code.claude.com/docs/en/claude-directory), consultée le 04/12/2026 : les dossiers de règles, compétences, commandes et sous-agents peuvent être créés comme tout autre sous-dossier. Aucun dossier optionnel n’est créé automatiquement. Les fichiers supplémentaires sont éditables même lorsqu’ils ne font pas partie du catalogue initial ; leurs emplacements et formats restent à vérifier auprès de Claude Code.

- **Navigation** : double-clic, Entrée ou **Ouvrir / Modifier**, commande **Dossier parent**, et **Actualiser**. Un niveau contient au plus 1 000 entrées affichées, avec signalement de troncature ; aucune récursion ni lecture des contenus pour la liste.
- **Créations** : **Nouveau dossier…** demande un nom simple et valide la destination ; **Nouveau fichier…** ouvre un brouillon dans l’éditeur déjà livré. Le fichier est réellement créé seulement à l’enregistrement confirmé. Les collisions de noms ne remplacent jamais silencieusement l’existant.
- **Édition** : les fichiers Markdown bénéficient du formulaire existant ; les réglages natifs `settings.json` et `settings.local.json` conservent leur validation. Les autres fichiers texte sont édités sans supposer un schéma de configuration, sans modèle Markdown ajouté aux scripts et sans exécution. Le YAML de frontmatter des règles, compétences ou sous-agents n’est pas validé.
- **Protection** : tous les chemins restent dans le `.claude` du projet, noms simples portables, refus des liens et jonctions. Les liens présents sont visibles mais ne peuvent pas être parcourus ni édités. Les contrôles d’agents actifs, de tampon non enregistré, d’empreinte disque et d’encodage sont réutilisés ; la création d’un dossier est aussi soumise au contrôle d’agent actif. L’éditeur d’un fichier ainsi ouvert garde son projet et sa cible fixes.
- Les brouillons de l’éditeur parent restent conservés ; après retour de l’explorateur, un fichier du catalogue sans brouillon modifié est relu. Un brouillon modifié garde ses protections de conflit. Aucune suppression, aucun renommage, installation ou commande n’est introduit dans ce parcours.

Validation : `ClaudeProjectDirectoryTests` (navigation sans création, limites, confinement des chemins, noms, collisions, sous-dossiers et liens si permis) et extension de `tools/AgentConfigurationSmoke` (garde d’agent actif, création de `.claude` et `rules`, création puis modification confirmée d’un fichier existant, navigation parent, rendus sombre, clair et étroit). Captures `artifacts/claude-project-*.png`. Fonctionnement graphique Windows vérifié sur bureau invisible ; interface Linux et prise en compte réelle par Claude Code non vérifiées.
