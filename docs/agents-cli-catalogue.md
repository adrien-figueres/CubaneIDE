# Catalogue cible des agents CLI

Document de travail associé au §3.3.2 du [cahier des charges](../CAHIER_DES_CHARGES.md). Sources officielles consultées le 26 novembre 2026. Les méthodes et compatibilités évoluent : les vérifier avant de publier une fiche exécutable dans Cubane.

## État réel et objectif

Actuellement, Cubane intègre les sessions Claude Code. Les 17 outils ci-dessous figurent dans le catalogue livré avec Cubane (`src/Cubane.Core/Agents/Catalog/agent-cli-catalog.json`, ADR 0010) : ils y sont détectés (chemin, version, origine). Les méthodes npm, uv et pipx validées sous Linux peuvent être installées et mises à jour depuis Cubane ; l'intégration conversationnelle reste propre à Claude Code. La priorité est une proposition de réalisation : A = premier lot, B = extension du catalogue. Tous les agents restent dans la cible ; cette classification ne constitue pas une exclusion.

| Agent | Priorité | Entrée ou distribution à examiner | Source officielle |
|---|---|---|---|
| Claude Code — Anthropic | A | Installateur natif et gestionnaires documentés ; distinguer auto-mise à jour et installation gérée | [Installation et mises à jour](https://code.claude.com/docs/en/setup) |
| Codex — OpenAI | A | Installateur et distributions officielles ; préserver le canal d'installation | [Dépôt officiel](https://github.com/openai/codex) |
| Gemini CLI — Google | A | Paquet npm `@google/gemini-cli` ; vérifier les droits d'accès actuels selon le compte | [Installation](https://github.com/google-gemini/gemini-cli/blob/main/docs/get-started/installation.mdx) |
| GitHub Copilot CLI | A | Paquet npm `@github/copilot` ou gestionnaire système officiel | [Installation](https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli/install-copilot-cli) |
| OpenCode — Anomaly | A | Distribution npm `opencode-ai` et autres méthodes officielles | [Documentation](https://opencode.ai/docs/) |
| Qwen Code | A | Paquet npm `@qwen-code/qwen-code` ou distribution autonome officielle | [Démarrage](https://github.com/QwenLM/qwen-code/blob/main/docs/users/quickstart.md) |
| Aider | A | Distribution Python `aider-chat`, avec environnement d'outil isolé selon le parcours officiel | [Installation](https://aider.chat/docs/install.html) |
| Cline CLI | B | Paquet npm `cline` ; distinguer la CLI des extensions d'éditeur | [Installation](https://github.com/cline/cline/blob/main/docs/getting-started/installing-cline.mdx) |
| Continue CLI | B | Paquet npm `@continuedev/cli` ; commande `cn` | [Démarrage](https://docs.continue.dev/cli/quickstart) |
| Kilo CLI | B | Paquet npm `@kilocode/cli` ou binaires officiels ; tenir compte des changements de génération | [Installation](https://github.com/Kilo-Org/kilocode/blob/main/packages/kilo-docs/markdoc/partials/install-cli.md) |
| Mistral Vibe | B | Distribution Python `mistral-vibe` avec uv ; prérequis Python à vérifier | [Installation](https://docs.mistral.ai/vibe/code/cli) |
| Crush — Charm | B | Paquet npm `@charmland/crush` et distributions du dépôt officiel | [Dépôt officiel](https://github.com/charmbracelet/crush) |
| Goose — AAIF (issu de Block) | B | CLI et versions publiées dans le dépôt ; distinguer le client desktop | [Dépôt officiel](https://github.com/aaif-goose/goose) |
| Amp | B | Installateur officiel et parcours de compte ; disponibilité selon environnement à valider | [CLI](https://ampcode.com/docs/cli) |
| Cursor Agent CLI | B | Installateur officiel ; commande `agent`, à distinguer du lanceur de l'éditeur | [Installation et mises à jour](https://cursor.com/docs/cli/installation) |
| Factory Droid | B | CLI `droid` ; installateur et distributions du fournisseur | [Référence officielle](https://github.com/Factory-AI/factory/blob/main/docs/reference/cli-reference.mdx) |
| Kiro CLI | B | CLI `kiro-cli` ; méthodes et mises à jour dépendantes de la plateforme | [Installation](https://kiro.dev/docs/cli/installation/) |

## Fiche à valider pour chaque agent

Une fiche exploitable devra fournir : identifiant stable, nom, éditeur, source et date de vérification ; noms d'exécutables et arguments de version ; systèmes et architectures testés ; prérequis ; méthodes d'installation ; origine de l'installation détectée ; source des versions disponibles et règle de comparaison ; commande de mise à jour adaptée ; connexion ; capacités conversationnelles validées ; limites et conditions d'usage.

Un paquet cité ne suffit pas à valider sa compatibilité avec Windows et Linux. Les versions publiées dans un registre sont une piste de vérification, pas nécessairement la version adaptée à une installation native ou à un autre canal. Les mises à jour doivent tenir compte de cette distinction.

## Ajout de nouveaux outils

Étendre ce catalogue à chaque nouvelle CLI publique pertinente, avec une source officielle identifiable. Proposer une entrée personnalisée pour les outils internes ou encore absents. Ne pas créer une fiche par modèle pris en charge par un même agent : la sélection du modèle appartient aux capacités du fournisseur.

Avant d'activer une installation depuis Cubane, valider au minimum un parcours installation → détection → contrôle de version → mise à jour → nouvelle détection, pour chaque méthode et plateforme annoncées. Pour les conversations, valider séparément le format des événements, les permissions, l'interruption et la reprise lorsqu'elles sont proposées.
