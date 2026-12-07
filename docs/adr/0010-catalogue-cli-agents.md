# ADR 0010 — Catalogue, détection, installation et mises à jour des CLI d'agents

- **Statut** : acceptée le 27/11/2026 : installateurs en terminal externe, recherche de mises à jour par le réseau, validation dans WSL. Tout est implémenté : catalogue, détection, installation guidée, mises à jour, vérification périodique et CLI personnalisées. La logique est testée et les méthodes sont validées sous Linux (WSL Ubuntu 24.04). L'interface n'a pas été vérifiée à l'écran, et rien n'est validé sous Windows natif.
- **Date** : 27 novembre 2026
- **Contexte du cahier des charges** : §3.3.2 (catalogue, installation et mises à jour des CLI), §3.3 (agents), §6 (critères sur le catalogue), [catalogue cible](../agents-cli-catalogue.md)

## Contexte

Le §3.3.2 prévoit cet ordre de réalisation :

1. centraliser le catalogue et la détection ;
2. ajouter les installations guidées et le contrôle manuel des versions ;
3. élargir les fiches validées ;
4. ajouter la vérification périodique facultative et les CLI personnalisées.

Avant ce travail, Cubane connaissait trois fournisseurs codés en dur, Claude Code (intégré), Codex et Gemini (détectés). Pour chacun, il prenait le premier exécutable du PATH.

## Décision (premier lot, implémenté)

### 1. Catalogue livré avec Cubane

Le catalogue est le fichier `src/Cubane.Core/Agents/Catalog/agent-cli-catalog.json`, ressource intégrée à `Cubane.Core` et chargée par `AgentCliCatalog.BuiltIn`. Il est versionné par `schemaVersion` (1) et `catalogVersion`, et indique la date de consultation des sources. **Aucun téléchargement** : le catalogue évolue avec Cubane.

Chaque fiche contient :

- l'identité : identifiant stable, nom, éditeur, priorité A ou B ;
- le lien vers la documentation officielle, obligatoirement en https ;
- le niveau d'intégration : `conversation` ou `detection` ;
- les noms d'exécutables et les arguments de version ;
- un motif d'identification facultatif, et l'indicateur `ambiguousName` pour un nom générique (`agent`, `cn`, `goose`, `amp`, `vibe`, `kilo`) ;
- l'état par plateforme : `verified`, `documented`, `unverified` ou `unsupported` ;
- les emplacements documentés, et ceux propres à l'installateur natif ;
- les prérequis et l'authentification ;
- les méthodes d'installation : type, paquet, lien et `validated`.

La lecture est **stricte**. Une fiche incohérente rend tout le catalogue invalide :

- identifiant mal formé ou en double ;
- lien non https ;
- nom d'exécutable ou argument de version hors d'un motif sûr : pas d'espace, pas de `;`, pas de `$(` ;
- type inconnu ;
- paquet absent pour npm, pipx ou uv.

Un schéma plus récent est refusé.

Le catalogue décrit les **17 outils** de `docs/agents-cli-catalogue.md`. Les identifiants `claude-code`, `codex` et `gemini` sont ceux des réglages `AgentProviders` existants. Seul Claude Code est marqué `conversation`, et seul Claude Code sous Windows est `verified` (ADR 0002). **Aucune méthode d'installation n'est `validated`** : les paquets cités proviennent des sources du 26/11/2026 et ne sont pas encore éprouvés.

### 2. Détection locale (`AgentCliDetector`)

- **Où chercher** :
  - le chemin imposé dans les réglages (`AgentProviders[id].ExecutablePath`) passe en premier ;
  - puis **chaque** correspondance du PATH, et non plus seulement la première ;
  - puis les emplacements documentés de la fiche ;
  - puis les dossiers par défaut des gestionnaires que cite la fiche : `%APPDATA%\npm` sous Windows pour npm, `~/.local/bin` pour pipx et uv.

  Les doublons sont retirés, et 8 candidats au plus sont examinés. Sous Windows, `PATHEXT` est appliqué, sauf `.ps1`, qu'on ne peut pas lancer directement.
- **Ce qui est lancé** : seulement les arguments de version de la fiche, avec un délai de 10 s par exécutable. Une erreur, un délai dépassé ou un échec de lancement reste attaché à l'installation concernée. **Aucune** installation, connexion ni session n'est lancée.
- **Version** : la première version de forme `MAJEUR.MINEUR.CORRECTIF[-préversion]` trouvée dans la sortie est comparée selon SemVer (`SemanticVersion`, ADR 0009). Si le format n'est pas reconnu, la version est « inconnue », sans approximation. La sortie brute reste affichée.
- **Origine** : elle est déduite du chemin et de la cible des liens symboliques. Les origines possibles sont l'installateur natif (emplacements de la fiche), npm (`node_modules`, `%APPDATA%\npm`, nvm, fnm, volta), pipx, uv (`uv/tools`), Homebrew, winget, Scoop et le gestionnaire du système (`/usr/bin`, `/snap/bin`). Sinon, l'origine est « **inconnue** », jamais devinée.
- **Plusieurs installations** : elles sont toutes listées. Cubane utilise la première : le chemin imposé, sinon la première utilisable dans l'ordre du PATH. « Utiliser celle-ci » impose une installation dans les réglages, à l'enregistrement.
- **Nom générique** : la sortie de version doit contenir le motif d'identification de la fiche. Sinon, l'installation est signalée « homonyme possible ».
- **WSL** : une installation dans WSL n'est pas détectée depuis Windows. C'est indiqué sur chaque fiche.

### 3. Interface

L'onglet **Catalogue** de la fenêtre « Paramètres des agents » propose :

- une recherche par nom, éditeur, identifiant ou exécutable, sans tenir compte de la casse ni des accents ;
- les filtres Tous, Installés, Non installés, Intégrés et Détection seulement ;
- le bouton « Détecter les installations », sur demande seulement ;
- pour chaque fiche, la documentation officielle, le niveau d'intégration, les plateformes, les prérequis, l'authentification et les méthodes officielles, marquées « non encore validée » ;
- les installations trouvées, avec la date de la détection.

L'onglet Fournisseurs existant est inchangé.

## Décision (lots suivants, implémentés)

Choix de l'utilisateur, le 27/11/2026 :

1. les installateurs s'exécutent en **terminal externe** ;
2. la recherche de mises à jour par le réseau est acceptée ;
3. les méthodes sont validées **dans WSL**.

### 4. Installation guidée (`AgentCliOperations`)

- **Ce qui est proposé** : « Installer » n'apparaît que pour une méthode npm, uv ou pipx dont `validatedOn` contient le système courant. Les autres méthodes renvoient à la documentation officielle : installateur natif, Homebrew, script distant, installation manuelle.
- **Le plan** :
  - il est construit **uniquement à partir du catalogue**, avec des arguments structurés ;
  - le nom du paquet est vérifié par un motif strict, et une version demandée doit être SemVer ;
  - aucune commande ne vient d'une sortie d'agent ni d'un résultat de recherche ;
  - npm : `npm install --global <paquet>` ;
  - uv : `uv tool install [--python X.Y] <paquet>` ;
  - pipx : `pipx install [--python X.Y --fetch-missing-python] <paquet>`.

  La version de Python vient de la fiche (`pythonVersion`), quand la documentation officielle l'impose, comme pour Aider (3.12).
- **Avant le lancement**, l'utilisateur confirme après avoir vu :
  - la source et le registre ;
  - la version visée ;
  - la commande ;
  - le gestionnaire résolu dans le PATH ;
  - les prérequis ;
  - les droits nécessaires. Ce sont ceux de l'utilisateur, avec une mise en garde pour `npm --global` sur le Node.js du système Linux.

  Si le gestionnaire manque, Cubane explique comment l'installer.
- **Exécution** : un terminal externe (`ExternalTerminal`), dans le dossier personnel. Cubane affiche « Installateur lancé… : ce n'est pas encore une réussite ». Le bouton **Vérifier le résultat** relance la détection et compare avec l'état d'avant. Trois résultats sont possibles :
  - réussite, avec le chemin et la version ;
  - toujours introuvable, avec l'explication sur le PATH et le redémarrage ;
  - version inchangée.

  Une seule opération à la fois par outil (`TryBegin`).
- **Mise à jour** : elle utilise **le gestionnaire qui a installé l'exécutable sélectionné**, d'après son origine détectée. Une origine inconnue ou native, ou une méthode absente du catalogue, est refusée, avec un lien vers les instructions officielles : jamais de changement implicite de gestionnaire. Les commandes sont :
  - npm : `npm install --global <paquet>@latest` ;
  - uv : `uv tool install [--python X.Y] <paquet>@latest`, parce que `uv tool upgrade` garde la contrainte de version de l'installation, ce que la validation a montré ;
  - pipx : `pipx upgrade <paquet>`.

  La mise à jour est **différée** si une session de conversation de ce fournisseur a un tour en cours ; la liste des sessions est affichée. Après réussite, Cubane précise que les prochains tours utiliseront la nouvelle version et qu'il n'a touché ni aux réglages, ni aux identifiants, ni à l'historique. Pour revenir en arrière, il faut réinstaller une version précise avec le même gestionnaire.

### 5. Recherche de mises à jour (`AgentCliUpdateChecker`, `CliUpdateCheckStore`)

- **Déclenchement** : sur un clic, par outil ou pour tout le catalogue installé. « Détecter » (local) et « Rechercher les mises à jour » (réseau) sont deux boutons distincts.
- **Source** : le canal de l'origine de chaque installation.
  - npm : `https://registry.npmjs.org/<paquet>`, en-tête abrégé `application/vnd.npm.install-v1+json`, étiquette `latest` ;
  - uv et pipx : `https://pypi.org/pypi/<paquet>/json`, `info.version` ; « X.Y » est lu comme « X.Y.0 ».

  Seul le nom du paquet est transmis, avec l'agent HTTP générique `Cubane/0.1`. Délai : 15 s.
- **États** : « À jour », « Mise à jour disponible », « Version locale inconnue », « Vérification impossible » et « Non pris en charge » (origine native ou inconnue, Homebrew…).
  - La comparaison suit SemVer, préversions comprises.
  - Une version locale plus récente donne « À jour », avec la mention « aucune rétrogradation proposée ».
  - Une erreur réseau, un délai dépassé, une réponse illisible ou une version publiée non reconnue donnent « Vérification impossible », **jamais « À jour »**.
- **Historique** : le fichier `agents/cli-update-checks.json` (schéma 1, écriture atomique) garde par installation :
  - la version locale et la dernière version ;
  - le canal et la source ;
  - la date et l'état.

  Après un échec, le dernier résultat réussi reste affiché comme **ancien**. Un fichier illisible n'est jamais écrasé.
- **Vérification périodique** : désactivée par défaut (`AgentCliUpdateCheckEnabled`).
  - Intervalle au choix : chaque jour, chaque semaine, toutes les deux semaines ou chaque mois (`AgentCliUpdateCheckIntervalHours`, de 24 à 720) ;
  - date du dernier passage affichée (`AgentCliUpdateCheckLastRun`) ;
  - seulement quand Cubane est ouvert : un contrôle 2 min après le démarrage, puis toutes les 30 min, qui ne lance la recherche que si elle est due ;
  - elle détecte puis recherche, **sans rien installer**, et signale les mises à jour dans la barre d'état ;
  - une date enregistrée dans le futur (horloge reculée) ne bloque pas la recherche.

### 6. CLI personnalisées (`CustomAgentCli`, clé `CustomAgentClis` de `settings.json`)

- **Ajout** : « Ajouter une CLI personnalisée… » demande le nom, le chemin complet de l'exécutable, les arguments de version (lettres, chiffres et tirets, 4 au plus) et une documentation https facultative. Les valeurs sont validées avant l'ajout. L'identifiant est `custom-<nom>`, sans collision possible. 50 CLI au plus.
- **Fiche** : « CLI personnalisée (source non vérifiée) », niveau détection seulement, sans méthode d'installation ni recherche de mises à jour, avec le bouton « Ouvrir dans un terminal ». Le retrait demande une confirmation et ne supprime aucun fichier. Les changements s'appliquent à l'enregistrement de la fenêtre.

### 7. Validation réelle dans WSL (`tools/wsl-validate-cli.sh`, test opt-in `CliInstallValidation`)

**Environnement** : Ubuntu 24.04 sous WSL, sans sudo.

- Node.js LTS (v26.13.1, npm 11.20.0) et uv 0.13.10 sont installés pour l'utilisateur à partir des archives officielles, après vérification de leur empreinte SHA-256.
- pipx 1.19.1 est installé par uv, avec un Python géré.
- Le PATH est **nettoyé des dossiers Windows**, puisque WSL ajoute `/mnt/c/…` avec les CLI Windows.

**Parcours**, avec le code de Cubane.Core :

1. désinstallation ;
2. installation de la **version stable précédente**, par le plan de Cubane ;
3. détection : chemin, version exacte et origine attendue ;
4. recherche réseau, qui doit donner « Mise à jour disponible » ;
5. plan de mise à jour ;
6. nouvelle détection, qui doit donner une réussite avec une nouvelle version ;
7. nouvelle recherche, qui doit donner « À jour ».

Les commandes sont lancées sans terminal, puisque le terminal externe n'en est que l'hôte.

Les résultats sont dans le tableau ci-dessous. Une méthode validée reçoit `"validatedOn": ["linux"]` dans le catalogue.

| Outil | Méthode | Version précédente → dernière | Résultat |
|---|---|---|---|
| Claude Code | npm `@anthropic-ai/claude-code` | 2.1.331 → 2.1.332 | validée |
| Codex | npm `@openai/codex` | 0.171.0 → 0.172.0 | validée |
| Gemini CLI | npm `@google/gemini-cli` | 0.71.0 → 0.71.1 | validée |
| GitHub Copilot CLI | npm `@github/copilot` | 1.0.115 → 1.0.116 | validée |
| OpenCode | npm `opencode-ai` | 1.19.5 → 1.19.6 | validée |
| Qwen Code | npm `@qwen-code/qwen-code` | 0.28.6 → 0.28.7 | validée |
| Aider | uv `aider-chat` (Python 3.12) | 0.86.1 → 0.86.2 | validée |
| Aider | pipx `aider-chat` (Python 3.12) | 0.86.1 → 0.86.2 | validée |
| Continue CLI | npm `@continuedev/cli` | 1.5.46 → 1.5.47 | validée ; `cn` est un nom générique et sa sortie de version (« 1.5.46 ») ne permet pas de confirmer l'outil : l'avertissement « homonyme possible » reste affiché |
| Kilo CLI | npm `@kilocode/cli` | 7.8.38 → 7.8.40 | validée ; exécutable `kilo`, même remarque sur l'identification |
| Crush | npm `@charmland/crush` | 0.102.0 → 0.103.0 | validée |
| Cline CLI | npm `cline` | 3.0.75 → 3.0.76 | **non validée** : l'installation réussit, mais `npm install --global cline@latest` échoue (`MODULE_NOT_FOUND` dans le script du paquet) |
| Mistral Vibe | uv `mistral-vibe` | 3.1.4 → 3.1.5 | **non validée** : uv choisit Python 3.15, et la compilation de `tree-sitter` échoue faute de compilateur. La documentation officielle n'impose pas de version de Python, donc Cubane n'en impose pas |

Les méthodes non lancées par Cubane (installateurs natifs, Homebrew, distributions manuelles) ne sont pas concernées. Rien n'est validé sous Windows natif.

**Constats** :

- **Node.js** : le Node.js officiel demande `libatomic1`, absent d'une Ubuntu minimale. Le script en extrait une copie utilisateur avec `apt-get download`, sans droits administrateur.
- **Aider** : sans version de Python imposée, uv choisit Python 3.15, et la compilation de `tree-sitter` échoue faute de compilateur. Python 3.12 est ce qu'impose la documentation d'Aider.
- **uv** : `uv tool upgrade` ne dépasse pas une version épinglée à l'installation.

## Alternatives écartées

- **Catalogue téléchargé** : il pourrait être mis à jour sans nouvelle version de Cubane, mais il faudrait le signer et décider d'une source de confiance. C'est reporté, comme pour les extensions (ADR 0009).
- **Détection automatique au démarrage** : elle lancerait jusqu'à 17 exécutables de noms parfois génériques sans action de l'utilisateur. Elle est remplacée par la détection sur demande.

## Limites

- L'origine se déduit du chemin. Une installation déplacée ou personnalisée est « inconnue ».
- Deux entrées du PATH qui désignent le même dossier par un lien symbolique, comme `/bin` et `/usr/bin` sur les systèmes à `/usr` fusionné, peuvent apparaître deux fois.
- L'onglet Catalogue n'a pas été vérifié dans l'interface (pas d'exécution sur le bureau de l'utilisateur). Il est compilé et ses comportements de `Cubane.Core` sont testés.
- Aucune méthode n'est validée sous Windows natif : le bouton « Installer » n'y apparaît pas. Il faudra un parcours réel sous Windows avant de compléter `validatedOn`.
- « Installateur lancé » n'est jamais présenté comme une réussite : seule une nouvelle détection l'établit. Cubane ne sait pas quand la commande se termine dans le terminal externe.
- Le magasin des vérifications peut être écrit à la fois par la fenêtre des paramètres et par la recherche périodique. Le dernier écrit l'emporte ; l'écriture est atomique.


## Évolution du 04/12/2026 — Téléchargement sous Windows

Le catalogue distinguait seulement les méthodes éprouvées (`validatedOn`) et les autres, ce qui masquait toute installation sur Windows. `documentedOn` autorise désormais explicitement une méthode officielle sur une plateforme sans prétendre que le parcours complet y a été testé. La confirmation et la fiche signalent cette différence. Les plateformes non prises en charge restent refusées.

Claude Code, Codex et Gemini proposent leur installation npm sous Windows. Sources consultées le 04/12/2026 : [Claude Code](https://code.claude.com/docs/en/setup#install-with-npm), [Codex](https://github.com/openai/codex#installing-and-running-codex-cli), [Gemini CLI](https://geminicli.com/docs/get-started/installation/). Node.js/npm restent des prérequis externes (Claude : Node 22+, Gemini : Node 20+). Les méthodes Linux éprouvées restent disponibles.

Le bouton « Télécharger et installer » prépare une commande structurée, après une nouvelle détection pour éviter de remplacer une installation utilisable. La source, la commande, les prérequis et les droits sont confirmés avant ouverture du terminal externe. « Vérifier le résultat » reste nécessaire. « Téléchargement officiel… » ouvre les instructions de l’éditeur pour toutes les fiches ; Cubane ne télécharge ni n’exécute de script distant lui-même. Les mises à jour d’une installation npm documentée utilisent également npm, sans changer de gestionnaire.

Les tests couvrent les trois paquets Windows, la distinction documenté/testé, l’absence du gestionnaire, les plateformes refusées et la lecture stricte de `documentedOn`. Le parcours réel d’installation Windows et la validation graphique restent à effectuer.
