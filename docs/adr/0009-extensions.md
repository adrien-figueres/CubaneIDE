# ADR 0009 — Extensions : manifeste, chargement, permissions et gestion

- **Statut** : abandonnée — fonctionnalité retirée de Cubane le 30 novembre 2026 (code, fenêtre, extension d'exemple et tests supprimés ; `SemanticVersion`, utilisé par le catalogue des CLI d'agents, a été déplacé dans `Cubane.Core.Versioning`). Ce document reste comme trace de la conception. Elle avait été implémentée et vérifiée sous Windows le 27 novembre 2026.
- **Date** : 27 novembre 2026
- **Contexte du cahier des charges** : §3.7 (API versionnée ; installation, activation, désactivation, mise à jour et désinstallation ; origine, version et permissions affichées ; isolation et compatibilité à définir avant d'ouvrir aux tiers), §4 (consentement, pas de promesse d'isolation non vérifiée), §5 étape 6, §6 (« installer et désactiver une extension compatible après avoir pris connaissance de son origine et des permissions déclarées »).

## Décision

### 1. Une première API déclarative

La version 1 de l'API ne charge **aucun code** d'extension dans le processus de Cubane. Une extension est un dossier qui contient un manifeste `cubane-extension.json` et, éventuellement, des fichiers de documentation ou de données. Elle **déclare** des contributions, que Cubane applique lui-même.

Pourquoi : charger des assemblages .NET tiers dans Cubane leur donnerait tous les droits de l'application, sans isolation ni possibilité de les décharger proprement. Une API déclarative peut être stabilisée, validée et testée. Elle garde ouvert le choix du modèle d'exécution du code (voir § « Questions ouvertes »).

### 2. Format du manifeste (`manifestVersion` 1)

```jsonc
{
  "manifestVersion": 1,              // format du fichier ; seul 1 est accepté
  "id": "editeur.nom",               // identité : minuscules, chiffres, tirets, ≥ 2 parties séparées par « . » ; sert de nom de dossier
  "name": "Lua (exemple)",           // nom affiché (80 caractères au plus)
  "version": "1.0.0",                // SemVer 2.0 obligatoire (préversions acceptées, comparaison numérique)
  "publisher": "Exemple Cubane",     // auteur déclaré (non vérifié)
  "description": "…",                // facultatif
  "homepage": "https://…",           // facultatif, http(s) seulement, affiché comme « non vérifié »
  "license": "MIT",                  // facultatif
  "apiVersion": 1,                   // compatibilité : version de l'API d'extensions visée
  "minCubaneVersion": "0.1.0",       // compatibilité : facultatif
  "permissions": ["process.run"],    // permissions déclarées
  "contributes": {                   // points d'extension
    "languageServers": [
      { "languageId": "lua", "name": "Lua", "fileExtensions": [".lua"],
        "commands": ["lua-language-server"], "installHint": "…" }
    ]
  }
}
```

Commentaires et virgules finales acceptés, 256 Kio au plus. Règles de validation (`Cubane.Core/Extensions/ExtensionManifest.cs`) :

- **Erreurs** (extension refusée) : JSON invalide (avec ligne et colonne), champ obligatoire absent ou trop long, identifiant ou version invalide, permission inconnue, point d'extension inconnu ou pas encore disponible, contribution qui exige une permission non déclarée, langage déclaré deux fois, extension de fichier contenant un chemin.
- **Avertissements** (affichés, installation possible) : propriété inconnue au premier niveau, permission déclarée deux fois ou utilisée par aucune contribution, extension sans contribution.
- **Compatibilité** (distincte de la validité) : `apiVersion` doit être pris en charge par Cubane (aujourd'hui `1`) et `minCubaneVersion` ne doit pas dépasser la version de Cubane. Une extension incompatible n'est ni installable ni chargée ; la raison est affichée.

Règle de stabilité proposée : `apiVersion` change seulement en cas de rupture. Un ajout compatible (nouveau point d'extension, nouveau champ facultatif) n'en change pas. Une extension qui utilise un point d'extension absent de la version de Cubane installée est refusée explicitement, et non chargée à moitié.

### 3. Permissions déclarées

| Permission | Signification | Utilisée en v1 |
|---|---|---|
| `process.run` | Lancer des programmes de l'ordinateur, avec les droits de l'utilisateur | oui (`languageServers`) |
| `workspace.read` | Lire le projet ouvert | réservée |
| `workspace.write` | Modifier le projet ouvert | réservée |
| `network` | Accéder au réseau | réservée |

Les permissions sont **déclaratives** : elles servent à informer avant l'installation et à refuser une contribution qui en exige une non déclarée. Elles ne sont **pas** un bac à sable (voir § 5).

### 4. Points d'extension de la première version

- **Implémenté : `languageServers`**. Ajoute un serveur LSP (identifiant de langage, nom, extensions de fichier, commandes essayées dans l'ordre, aide à l'installation) au catalogue de l'ADR 0005. Il exige `process.run`. Une extension **ne peut pas remplacer** un langage par défaut ou un langage déjà apporté par une autre extension. Elle ne peut pas non plus prendre une extension de fichier déjà associée : la contribution, ou l'extension de fichier en double, est ignorée et signalée. Le réglage utilisateur `LanguageServers` reste prioritaire pour ce langage (une chaîne vide le désactive).
- **Réservés, refusés explicitement s'ils sont utilisés** : `editor`, `languages` (grammaires), `themes`, `agentProviders`, `previews`, `commands` (`workflowNodes` a été retiré le 28/11/2026 avec les workflows, voir l'ADR 0008). Ils correspondent aux domaines cités au §3.7 et seront ouverts un par un, chacun avec son schéma et ses tests.

### 5. Chargement et isolation : ce qui n'est PAS isolé

- Cubane lit les manifestes au démarrage et après chaque changement dans la fenêtre Extensions, puis met à jour le catalogue des serveurs de langage. Les serveurs de langage sont alors redémarrés.
- Aucun code d'extension n'est exécuté dans le processus de Cubane.
- **Non isolé** : un programme lancé au titre de `process.run` (le serveur de langage) tourne avec **tous les droits de l'utilisateur**. Il peut lire et modifier tous ses fichiers, accéder au réseau et lancer d'autres programmes. Cubane ne le confine pas et ne surveille pas ce qu'il fait. C'est déjà le cas des serveurs de langage par défaut ; l'extension ajoute seulement le choix de la commande.
- **Non vérifié** : l'auteur, le site et la licence sont ceux du manifeste. Aucune signature n'est vérifiée. Cubane affiche l'empreinte SHA-256 de l'archive et une empreinte du contenu, pour comparaison avec celles publiées par l'auteur.
- **Protégé** : l'archive est extraite sans chemins absolus, sans `..`, sans liens symboliques, et dans des limites de taille (5 000 fichiers, 100 Mio décompressés). Un dossier source contenant un lien symbolique est refusé, de même qu'un dossier sans `cubane-extension.json` à sa racine, et cela avant toute copie. Ce qui est installé est **la copie vérifiée** affichée à l'écran, pas la source relue après confirmation. Un dossier copié à la main dans le répertoire des extensions reste désactivé tant que l'utilisateur ne l'active pas, après une confirmation qui rappelle les permissions déclarées.

### 6. Stockage

Dans le dossier de configuration (`%APPDATA%\Cubane`, `~/.config/cubane`, ou `CUBANE_CONFIG_DIR`) :

- `extensions/<id>/` : copie installée, propriété de Cubane ;
- `extensions/state.json` : état activé ou désactivé, origine (chemin, dossier ou archive), empreinte et date d'installation (schéma 1, écriture atomique). Un fichier illisible est copié en `state.json.bak` et toutes les extensions sont traitées comme désactivées ;
- `extensions/.staging/` : préparations en cours, nettoyées à l'ouverture de la fenêtre ;
- `extension-data/<id>/` : réservé aux données d'une extension, **jamais supprimé** par la désinstallation.

### 7. Installation, mise à jour, activation, désactivation, désinstallation

- **Installation** depuis un dossier ou une archive `.zip` locale. Il n'y a pas de téléchargement. Cubane copie le paquet dans `.staging`, lit et valide le manifeste, puis affiche une **vérification avant installation** : nom, version, identité, origine, empreintes, avertissement « origine non vérifiée », permissions avec leur signification, contributions, erreurs et avertissements. Le bouton Installer n'est utilisable qu'après avoir coché « J'ai pris connaissance de l'origine et des permissions déclarées ». Une nouvelle extension est activée.
- **Mise à jour** : même parcours, avec l'intitulé « Mettre à jour X : 1.0.0 → 1.1.0 ». Un retour à une version plus ancienne est signalé. L'état activé ou désactivé est conservé. Le remplacement passe par un renommage, et l'ancienne version est restaurée si la mise en place échoue.
- **Activation et désactivation** : enregistrées immédiatement dans `state.json`. Une extension désactivée n'apporte plus rien ; ses serveurs de langage sont arrêtés au redémarrage des serveurs, qui suit le changement.
- **Désinstallation** : confirmation, puis suppression de la seule copie installée (sans suivre les liens) et de son état. La source d'origine, `extension-data/<id>/` et `settings.json` ne sont pas touchés.

## Questions ouvertes (propositions)

- **Isolation du code d'extension** — proposition : quand des extensions pourront exécuter du code, le faire **hors processus**, avec un protocole JSON-RPC sur l'entrée et la sortie standard (comme LSP). Cela permet d'arrêter l'extension, d'expliciter les messages autorisés et d'envisager un confinement par plateforme (AppContainer ou job objects sous Windows, bubblewrap ou Landlock sous Linux), **à vérifier avant d'être promis**. Charger des assemblages .NET (`AssemblyLoadContext`) est écarté pour les extensions tierces : un contexte de chargement n'isole rien.
- **Signature et provenance** — proposition : signature détachée (par exemple minisign ou Sigstore) vérifiée contre des clés que l'utilisateur approuve. En attendant, seules les empreintes sont affichées.
- **Catalogue public, mises à jour en ligne, compatibilité avec d'autres écosystèmes** (extensions VS Code, Open VSX) : non décidés. Rien n'est téléchargé aujourd'hui.
- **Application des permissions réservées** (`workspace.*`, `network`) : elles n'auront de sens qu'avec une exécution hors processus qui passe par Cubane.

## Alternatives écartées pour l'instant

- **Assemblages .NET chargés dans Cubane** : aucun moyen d'isoler ni de décharger proprement, et des droits complets.
- **Scripts (Lua, JavaScript) embarqués** : il faudrait un moteur de plus et un bac à sable, pour un besoin pas encore établi.
- **Format VS Code (`package.json`)** : son modèle d'API (extensions Node.js, API `vscode`) ne correspond pas à Cubane. La compatibilité reste une décision ouverte.

## Risques et limites connues

- Les permissions informent mais ne confinent pas ; une extension honnête dans sa déclaration peut lancer un programme malveillant.
- Un seul point d'extension est disponible : l'API est stable dans sa forme (manifeste, versions, permissions, cycle de vie), mais son contenu est encore réduit.
- Validation Linux non faite (chemins, liens symboliques, attributs Unix des archives).
