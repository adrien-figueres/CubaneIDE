# ADR 0008 — Automatisation : tâches planifiées, agenda et workflows

- **Statut** : abandonnée — fonctionnalité retirée de Cubane le 28 novembre 2026 (code, vues et tests supprimés). Ce document reste comme trace de la conception.
- **Date** : 27 novembre 2026
- **Contexte du cahier des charges** : §3.5 (tâches planifiées et agenda), §3.6 (workflows visuels), §4 (sécurité, observabilité), §5 étape 5, §6 (critères sur les tâches et les workflows)

## Contexte

L'étape 5 doit permettre de créer une tâche planifiée, de voir sa prochaine exécution et de retrouver son résultat ou une erreur explicite, puis de construire et d'exécuter un workflow simple (déclencheur → action → sortie consultable). Cubane dispose déjà de l'exécution de commandes par le shell du système (`Projects/CommandRun`, ADR 0005) et des tours d'agents non interactifs (`IAgentProvider`, ADR 0002) : l'automatisation les réutilise au lieu de créer d'autres mécanismes.

## Décision

### 1. Modèle de tâche (`Cubane.Core.Scheduling`)

Une **tâche** (`ScheduledTask`) comprend :

- un identifiant, un nom, un état activé ou désactivé ;
- une **planification** (`Schedule`) :
  - `Once` : une date et une heure locales ;
  - `Interval` : toutes les N minutes, au moins 1 ;
  - `Daily` : chaque jour à HH:mm ;
  - `Weekly` : certains jours de la semaine à HH:mm ;
  - plus un **fuseau horaire** explicite (identifiant IANA ou Windows, fuseau local par défaut) ;
- une **action** (`TaskAction`) :
  - `Command` : ligne de commande et dossier de projet ;
  - `Agent` : fournisseur, dossier de projet et prompt ;
  - `Workflow` : identifiant du workflow ;
- des **politiques** :
  - exécutions manquées : `Skip` (par défaut) ou `RunOnce` ;
  - chevauchement : une exécution encore en cours fait **ignorer** l'échéance suivante, qui est journalisée « Ignorée (exécution précédente en cours) » ;
  - délai maximal d'exécution (30 min par défaut).

**Calcul de la prochaine exécution** (`ScheduleCalculator.Next(schedule, after)`) :

- le calcul se fait dans le fuseau de la tâche, puis le résultat est converti en `DateTimeOffset` ;
- une heure qui n'existe pas (passage à l'heure d'été) est décalée de la durée du saut ;
- une heure ambiguë (retour à l'heure d'hiver) donne la première occurrence, jamais deux exécutions ;
- un `Interval` est calculé à partir de l'heure de création, en temps absolu : il ne dérive pas et ne dépend pas de l'heure d'été.

**Échéances traitées** : chaque tâche mémorise la dernière échéance traitée (`LastDueAt`). À chaque passage du planificateur (toutes les 15 s) :

- les échéances comprises entre `LastDueAt` et maintenant sont calculées ;
- une échéance de moins de 2 minutes est exécutée normalement ;
- une échéance plus ancienne, ou un paquet de plusieurs échéances, est une **exécution manquée** : Cubane fermé, ordinateur en veille ou horloge modifiée ;
- selon la politique, les échéances manquées sont journalisées « Manquée » ou rattrapées par **une seule** exécution « Rattrapage ».

Ce mécanisme traite de la même façon le redémarrage de Cubane, la sortie de veille et un changement d'horloge, sans détecter la veille elle-même.

### 2. Mode d'exécution : seulement quand Cubane est ouvert

Le planificateur tourne **dans le processus de Cubane**. Les tâches s'exécutent seulement quand l'application est ouverte, et l'interface l'affiche en permanence (« Exécution seulement quand Cubane est ouvert »).

Un service système a été écarté pour cette étape :

- **Windows** : il faudrait un Planificateur de tâches (`schtasks` ou l'API COM) qui lance un exécutable Cubane sans interface. Cela pose plusieurs problèmes :
  - les droits ;
  - la session ouverte ou non ;
  - « exécuter même si l'utilisateur n'est pas connecté », qui demande un mot de passe stocké par Windows ;
  - l'exécution sur batterie ;
  - le réveil de l'ordinateur.
- **Linux** : il faudrait un minuteur systemd utilisateur (`systemd --user`, `loginctl enable-linger` pour tourner hors session) ou cron. Ni l'un ni l'autre n'est garanti sur toutes les distributions : conteneurs, WSL et distributions sans systemd. Les variables d'environnement graphiques et l'agent de trousseau n'y sont pas disponibles, ce qui peut casser l'authentification des CLI d'agents.
- Dans les deux cas, il faudrait un **exécuteur sans interface** (`cubane --run-task ID`), un verrou entre ce processus et l'application ouverte, et une **autorisation explicite** avant l'installation, comme le demande le §3.5. Ces éléments sont reportés. Le modèle `ExecutionMode` ne prévoit pour l'instant que `WhileAppOpen`. Son identifiant est enregistré pour que l'ajout d'un mode `SystemService` ne casse pas le format.

**Veille** : un ordinateur en veille n'exécute rien. Au réveil, l'échéance passée est traitée comme manquée. Cubane ne réveille pas l'ordinateur et ne l'empêche pas de se mettre en veille.

**Fermeture** : à la fermeture de Cubane, les exécutions en cours sont arrêtées et journalisées « Interrompue (fermeture de Cubane) ». Au démarrage, une exécution restée « En cours » dans le journal, après un arrêt brutal, devient « Interrompue ».

### 3. Autorisations, journalisation, arrêt

- **Commande** : la ligne de commande est saisie par l'utilisateur à la création de la tâche. Créer la tâche vaut autorisation pour cette ligne précise. Modifier la ligne de commande est une nouvelle autorisation par la même personne. Aucune ligne n'est construite à partir d'une sortie d'agent ou d'un fichier du projet.
- **Agent** : le tour utilise le mode d'autorisation et les outils autorisés réglés pour ce fournisseur (`AgentProviders`). Il est refusé avec une erreur explicite dans trois cas :
  - le dossier n'est pas dans `TrustedAgentFolders` (dossiers déjà autorisés dans la conversation) ;
  - la CLI n'est pas intégrée ;
  - la CLI n'est pas connectée.

  Comme dans la conversation, `--permission-prompts none` refuse les actions qui demanderaient une approbation, et les refus figurent dans le résultat. Le mode `bypassPermissions` reste interdit.
- **Journal** : chaque exécution a une entrée avec :
  - la date prévue, le début, la fin, l'origine (planifiée, manuelle, rattrapage) et l'état ;
  - le code de sortie, la sortie et l'erreur.

  La sortie est tronquée à 64 Kio et passée par `SecretRedactor`. Le journal garde les 50 dernières exécutions par tâche.
- **Arrêt** : bouton Arrêter sur une exécution en cours (arbre de processus, comme les commandes de projet). Désactiver une tâche n'arrête pas l'exécution en cours, mais empêche les suivantes.

### 4. Persistance

Fichiers JSON versionnés dans le dossier de configuration (`CUBANE_CONFIG_DIR` respecté), sous `automation/` :

| Fichier | Contenu |
|---|---|
| `automation/tasks.json` | `{ "schemaVersion": 1, "tasks": [ … ] }` avec la définition et l'état (`lastDueAt`) |
| `automation/task-runs.json` | `{ "schemaVersion": 1, "runs": [ … ] }`, 50 exécutions au plus par tâche |
| `automation/workflows/<id>.json` | un workflow (format ci-dessous) |
| `automation/workflow-runs/<id>.json` | 20 dernières exécutions d'un workflow, étape par étape |

Les fichiers sont écrits de façon atomique (`AtomicFile`). Un fichier illisible n'est **jamais écrasé** :

- il est signalé avec la ligne de l'erreur JSON ;
- une copie `.bak` est conservée ;
- la liste concernée est en lecture seule jusqu'à correction : Cubane refuse d'enregistrer par-dessus.

Une version de schéma supérieure à celle que Cubane connaît est refusée avec un message explicite, au lieu d'être réécrite dans l'ancien format.

### 5. Modèle de workflow (`Cubane.Core.Workflows`)

Un workflow est un **graphe orienté acyclique** de nœuds reliés : un déclencheur, puis des actions, puis une sortie.

```json
{
  "schemaVersion": 1,
  "id": "a1b2…",
  "name": "Tests du matin",
  "nodes": [
    { "id": "n1", "type": "trigger.manual", "name": "Démarrage", "x": 40, "y": 80, "parameters": {} },
    { "id": "n2", "type": "action.command", "name": "Tests", "x": 260, "y": 80,
      "parameters": { "command": "dotnet test", "workingDirectory": "D:\\projet", "timeoutSeconds": "600", "retries": "0" } },
    { "id": "n3", "type": "output", "name": "Résultat", "x": 480, "y": 80, "parameters": { "template": "{{input}}" } }
  ],
  "connections": [ { "from": "n1", "to": "n2" }, { "from": "n2", "to": "n3" } ],
  "settings": { "timeoutSeconds": 3600 }
}
```

**Types de nœuds (version 1)** :

| Type | Rôle | Paramètres |
|---|---|---|
| `trigger.manual` | lancement par le bouton Exécuter | — |
| `trigger.schedule` | lancement par une tâche planifiée (action `Workflow`) ; l'éditeur crée la tâche à la demande | — |
| `action.command` | commande du shell du système | `command`, `workingDirectory`, `timeoutSeconds`, `retries`, `retryDelaySeconds`, `continueOnError` |
| `action.agent` | un tour d'agent | `provider`, `workingDirectory`, `prompt` (modèle de texte), `timeoutSeconds` |
| `condition` | branche `true` / `false` | `value` (modèle), `operator` (`equals`, `notEquals`, `contains`, `notContains`, `isEmpty`, `isNotEmpty`, `matches`), `compare` |
| `transform` | transformation de texte | `operation` (`template`, `trim`, `firstLine`, `lastLine`, `extract` par expression régulière, `replace`), `template`, `pattern`, `replacement` |
| `output` | sortie consultable du workflow | `template` (par défaut `{{input}}`) |

**Données entre étapes** :

- chaque étape produit un texte (`output`) et, pour une commande, un code de sortie ;
- les modèles de texte acceptent :
  - `{{input}}` : la sortie de l'étape précédente ;
  - `{{nodes.<id>.output}}` et `{{nodes.<id>.exitCode}}` ;
  - `{{trigger.time}}` et `{{workflow.name}}`.

  Une référence inconnue est une erreur de validation, pas une chaîne vide silencieuse.
- **Les lignes de commande ne sont pas des modèles** : un texte produit par une étape, par exemple une réponse d'agent, n'est jamais inséré dans une commande du shell (risque d'injection). La commande reçoit l'entrée de l'étape précédente sur son **entrée standard** et dans la variable d'environnement `CUBANE_INPUT`, plafonnée à 32 Kio.

**Validation** (`WorkflowValidator`), avant tout enregistrement exécutable et avant chaque lancement :

- exactement un déclencheur, sans connexion entrante ;
- identifiants uniques et types connus ;
- connexions vers des nœuds existants ;
- ports `true`/`false` seulement sur une condition ;
- au plus une connexion par port de sortie ;
- **aucun cycle**, ce qui interdit les boucles ;
- tous les nœuds atteignables depuis le déclencheur ;
- paramètres obligatoires présents, nombres valides, expression régulière compilable ;
- au moins une sortie, et au plus 100 nœuds.

Un workflow invalide peut être enregistré comme brouillon, mais pas lancé. Les erreurs sont affichées par nœud.

**Exécution** (`WorkflowEngine`) :

- parcours depuis le déclencheur selon les connexions. Une condition ne suit qu'une branche ; les nœuds non atteints sont marqués « Non exécuté » ;
- une seule exécution à la fois par workflow ; une demande pendant une exécution est refusée avec un message ;
- délais : un délai par étape (`timeoutSeconds`, 10 min par défaut) et un délai global (`settings.timeoutSeconds`, 1 h par défaut) ;
- **nouvelles tentatives** : `retries` (0 à 5) avec `retryDelaySeconds`, pour les commandes et les agents ;
- échec d'une étape : le workflow s'arrête en « Échec ». L'erreur nomme l'étape et la cause (« Étape « Tests » : code de sortie 1 »), sauf si `continueOnError` est activé ;
- arrêt : bouton Arrêter. L'étape en cours est annulée (arbre de processus) et le workflow devient « Arrêté » ;
- **reprise** : pas de reprise au milieu d'un workflow interrompu. On relance depuis le début, et l'exécution interrompue reste consultable ;
- **inspection** : pour chaque étape, l'état, la durée, les tentatives, l'entrée, la sortie et l'erreur, masquées par `SecretRedactor` et tronquées à 64 Kio. La sortie du nœud `output` est la **sortie du workflow**.

**Actions d'agent** : `Cubane.Core` définit `IAgentActionRunner`. L'implémentation (`AgentActionRunner`) lance un tour avec le fournisseur demandé, sans reprise de conversation, et renvoie le texte final ou une erreur explicite. Elle ne dépend d'aucune interface ; l'application lui fournit les fournisseurs et les réglages.

### 6. Interface (`Cubane.App`)

- Barre d'activité : **Tâches planifiées** (agenda) et **Workflows**, qui étaient désactivés jusqu'ici, deviennent des vues de la barre latérale.
- **Vue Tâches** :
  - liste des tâches avec leur état, leur prochaine exécution (date, heure et fuseau) et le résultat de la dernière exécution ;
  - boutons Nouvelle tâche, Exécuter maintenant, Arrêter, Activer/Désactiver, Modifier et Supprimer, la suppression demandant confirmation ;
  - un **agenda** des 7 prochains jours (exécutions prévues) et des exécutions passées ;
  - un clic sur une exécution ouvre son résultat ou son erreur.
- **Éditeur de tâche** : fenêtre avec le nom, la planification, le fuseau, l'action, les politiques et un aperçu des 5 prochaines exécutions, recalculé à la saisie. Les erreurs sont affichées avant l'enregistrement.
- **Éditeur de workflow** : fenêtre avec trois zones :
  - une palette de nœuds ;
  - une **toile** où les nœuds sont des cartes déplaçables, reliées par des flèches ;
  - les paramètres du nœud sélectionné.

  On relie deux nœuds avec « Relier à… » sur le nœud de départ, en choisissant le port pour une condition. Boutons Enregistrer, Valider, Exécuter, Arrêter, Importer et Exporter. Le volet « Exécution » montre les étapes de la dernière exécution, ou d'une exécution choisie dans l'historique, avec leurs entrées, sorties et erreurs. La sortie du workflow est mise en évidence.

## Alternatives écartées pour l'instant

- **Service système** (Planificateur de tâches Windows, minuteurs systemd ou cron) : voir §2. C'est l'évolution prévue, avec un exécuteur sans interface et une autorisation explicite.
- **Expressions cron** : puissantes mais peu lisibles pour l'usage courant. Les quatre formes couvrent les besoins du §6. Un type `Cron` pourra s'ajouter au schéma.
- **Moteur de workflows existant** (n8n, Elsa, Temporal…) : soit un serveur à exécuter, soit une dépendance lourde. Le besoin actuel, un graphe acyclique de quelques nœuds, tient dans un petit moteur testable.
- **Boucles et sous-workflows** : exclus de la version 1 pour garantir la terminaison (prévention des exécutions incontrôlées du §3.6).
- **Insertion de texte dans les lignes de commande** : écartée pour la sécurité (voir §5).
- **Toile libre avec connexions tracées à la souris** : les cartes se déplacent à la souris, mais les connexions se créent par une commande explicite, plus accessible au clavier. Le tracé à la souris est une amélioration possible.

## Risques et limites

- Rien ne s'exécute quand Cubane est fermé ou l'ordinateur en veille. Cette limite est affichée dans l'interface ; les échéances concernées sont journalisées ou rattrapées selon la politique.
- Les fuseaux dépendent de la base du système : ICU sous Linux, registre et ICU sous Windows. Un fuseau inconnu sur la machine rend la tâche inactive, avec une erreur explicite.
- Une action d'agent consomme le quota ou l'abonnement de l'utilisateur. Le coût estimé est repris dans le résultat quand la CLI le fournit.
- Le masquage des secrets reste heuristique (ADR 0002).
- Une ligne de commande planifiée s'exécute avec les droits de l'utilisateur, sans isolation.
