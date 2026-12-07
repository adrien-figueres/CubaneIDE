# Cubane IDE

**Chargements plus fluides.** Une jauge animée en bas à droite signale les chargements des dossiers, de l’explorateur et des conversations. Les lectures disque correspondantes se font en arrière-plan. La liste des projets utilise les seuls en-têtes des historiques, mis en cache et invalidés après enregistrement ou changement de taille/date sur disque ; elle ne recharge plus tous les échanges pour chaque projet. L’explorateur conserve ses nœuds ouverts et actualise seulement le dossier concerné par un changement disque. Les sélections rapides de conversations respectent le dernier choix. La jauge est indéterminée : elle ne prétend pas mesurer un pourcentage. Voir [ADR 0032](docs/adr/0032-chargements-fluides.md).

**Scripts du projet.** Dans **Commandes du projet** (Ctrl+Maj+B), la rubrique **Scripts du projet** liste les fichiers `.ps1`, `.bat` et `.sh` du dossier ouvert et de ses sous-dossiers. Cliquez sur un chemin pour consulter son code dans l’éditeur, sans l’exécuter. Les scripts créés par les agents apparaissent avec les autres : leur auteur n’est pas présumé. La liste se recharge à l’ouverture de la vue et avec **Actualiser**. Les liens, dépendances et dossiers générés connus (dont `bin`, `obj`, `node_modules` et `dist`) sont ignorés ; limites de 50 000 entrées, 500 scripts et 32 niveaux, avec indication d’un relevé partiel. Les scripts restent découverts sur disque, hors de `.cubane/commands.json`.

**Documents et rapports en direct.** Dans le panneau de droite, l’onglet **Documents** liste les fichiers Markdown (`.md`, `.markdown`) et HTML (`.html`, `.htm`, `.xhtml`) des dossiers de la conversation, y compris hors projet. La liste est triée par modification récente et actualisée toutes les 3 secondes ; le document sélectionné se recharge automatiquement sans changer votre choix. **Source** affiche le texte brut et **Ouvrir le fichier** rejoint l’éditeur. Pour un rapport SonarQube avant compilation, demandez à l’agent de l’enregistrer dans un dossier suivi, par exemple `rapports/audit.md` : il apparaîtra dès sa création. Cette consultation ne lance ni audit ni build. L’aperçu HTML est statique et isolé (sans scripts, formulaires, ressources réseau ou images locales) ; WebView2 sous Windows ou WebKitGTK 4.1 sous Linux est requis, avec repli sur la source si sa création échoue. Aperçus limités à 512 Kio ; catalogue limité à 50 000 entrées et 500 documents, sans liens ni dépendances lourdes. Les fichiers de `bin`/`obj` ne sont pas listés. Voir [ADR 0031](docs/adr/0031-documents-en-direct.md).

**Télécharger les agents IA CLI.** Affichage › Paramètres des agents › **Catalogue** : sélectionnez l’agent puis **Télécharger et installer avec npm** (Claude Code, Codex et Gemini sous Windows), ou **Téléchargement officiel…** pour ouvrir les instructions de l’éditeur. Node.js/npm doivent être installés ; les prérequis sont affichés. Après confirmation de la source et de la commande, suivez le terminal externe puis cliquez sur **Vérifier le résultat**. Les méthodes Windows sont documentées par les éditeurs, sans validation complète sur une machine Windows dans Cubane.

**Dossier `.claude` des projets.** Clic droit sur un projet › **Dossier .claude du projet…**, ou bouton du même nom dans l’éditeur des fichiers des agents. Créez `.claude` s’il manque, puis parcourez ses sous-dossiers, créez des dossiers (`rules`, `skills`, `commands`, `agents`…) et préparez ou modifiez leurs fichiers. Double-clic ou Entrée ouvre un dossier ou un fichier. Un nouveau fichier est créé uniquement après confirmation dans son éditeur ; les fichiers existants gardent les protections de conflit et de tampon non enregistré. Les liens ne sont pas suivis, les fichiers binaires ne sont pas édités. Voir [ADR 0029](docs/adr/0029-fichiers-configuration-agents.md).

**Configurer les fichiers des agents.** Affichage › Paramètres des agents › **Fichiers des agents** › **Configurer les fichiers des agents…** : choisissez Claude Code, Codex ou Gemini CLI, puis le fichier et sa portée (projet ou utilisateur). L’éditeur propose les instructions `CLAUDE.md`, `AGENTS.md`, `GEMINI.md`, les variantes locales et de priorité documentées, ainsi que `settings.json` et `config.toml`. Un formulaire aide à rédiger les consignes ; les documentations officielles sont accessibles pour chaque fichier. Le chemin exact est affiché avant confirmation d’enregistrement ; les conflits disque et les tampons non enregistrés sont protégés. Les fichiers s’enregistrent séparément des préférences Cubane. Syntaxe JSON contrôlée, clés et TOML à vérifier auprès de la CLI ; ouvrez une nouvelle conversation pour vérifier leur prise en compte. Voir [ADR 0029](docs/adr/0029-fichiers-configuration-agents.md).

**Fichiers joints aux conversations.** Le bouton **＋ Fichier**, le collage de fichiers et le glisser-déposer ajoutent jusqu’à 10 fichiers par message, de 20 Mio chacun. Leurs copies suivent le brouillon, la file d’attente et l’historique ; les originaux sont préservés. Cliquez sur une pièce pour consulter son texte avant l’envoi ou depuis le fil. Le texte UTF-8/UTF-16 pris en charge jusqu’à 256 Kio est transmis directement ; les autres contenus sont accessibles aux outils de lecture de l’agent si sa CLI accepte les dossiers supplémentaires. Les limites et erreurs sont indiquées dans le fil. Voir [ADR 0028](docs/adr/0028-fichiers-joints.md).

**Ouvrir des fichiers avec Cubane par défaut (Windows).** Depuis `dist/Cubane/Cubane.exe`, ouvrez **Fichier > Applications par défaut…**, adaptez les extensions proposées (.txt, .ini, .json, etc.) puis validez. Dans les paramètres Windows, choisissez Cubane pour les extensions souhaitées. Cubane devient aussi disponible dans **Ouvrir avec**. Aucun choix par défaut n'est modifié automatiquement. Conservez Cubane à son emplacement et relancez cette commande après un déplacement. Les inscriptions sont additives. Voir [ADR 0027](docs/adr/0027-associations-fichiers-windows.md).

Au démarrage, un écran de chargement affiche l’icône Cubane qui rebondit, avec une ombre animée. Il accompagne la préparation de l’interface et la restauration de la session, puis se ferme automatiquement, sans durée d’attente imposée.

**Mode incognito** (Ctrl+Maj+I, bouton œil de la barre supérieure ou **Affichage > Mode incognito**) : pour partager son écran, les noms des projets, sections, conversations et dossiers sont remplacés à l'affichage par 20 lettres aléatoires (même masque pour un même nom, nouveaux masques à chaque lancement). Les onglets de l'éditeur, l'explorateur et la recherche de fichiers masquent aussi chaque dossier et fichier de leurs chemins. Rien n'est renommé ; le contenu des messages et des fichiers reste visible. Réglage `IncognitoMode` de `settings.json`.

Le crédit « Crée par Adrien FIGUERES » figure dans **À propos de Cubane** (menu Aide ou Paramètres).

L'interface reprend les principes visuels de [shadcn/ui](https://ui.shadcn.com/) dans les composants Avalonia : thèmes Cubane sombre et clair en tons zinc, boutons principaux contrastés, bordures fines, focus clavier visible et icônes au trait. L'accueil propose des cartes qui préparent un prompt sans l'envoyer ; les commandes de saisie passent à la ligne lorsque le panneau se rétrécit. Les autres thèmes restent disponibles dans **Affichage > Thème**. La barre supérieure comporte des commandes rapides (recherche, nouvelle session, code) ; les menus utilisent des lignes aérées, des icônes au trait et des raccourcis atténués.

Environnement de développement gratuit, multiplateforme (Windows et Linux), pensé pour développer des projets et, à terme, orchestrer des agents IA et des workflows. Le cadrage complet se trouve dans [CAHIER_DES_CHARGES.md](CAHIER_DES_CHARGES.md).

> **État : prototype — étapes 1 (socle), 2 (premier parcours IA via Claude Code), 3 (travail simultané), 4 (développement et aperçu) ; les étapes 5 (automatisation) et 6 (extensions) ont été retirées.** Pile technique proposée dans [docs/adr/0001-pile-technique.md](docs/adr/0001-pile-technique.md) — .NET 10 + Avalonia 12 + AvaloniaEdit. Intégration des CLI d'agents : [docs/adr/0002-integration-cli-agents.md](docs/adr/0002-integration-cli-agents.md). Travail simultané : [docs/adr/0003-travail-simultane.md](docs/adr/0003-travail-simultane.md). Développement et aperçu : [docs/adr/0005-developpement-et-apercu.md](docs/adr/0005-developpement-et-apercu.md).

**Nouveau thème Aurore — Verre.** Dans **Affichage > Thème**, choisissez **Aurore — Verre** pour un espace bleu nuit aux halos cyan et violets : panneaux translucides, reflets irisés, saisie en verre satiné, bulles lumineuses et menus assortis. Changement immédiat, mémorisé par le sélecteur habituel (`Theme: "Aurora"`). Le code conserve un fond opaque pour sa lisibilité. Les lumières sont dessinées dans l’application, sans dépendre de la transparence du bureau Windows. Voir [ADR 0004](docs/adr/0004-themes-visuels.md).

## Prérequis

- [SDK .NET 10](https://dotnet.microsoft.com/download) (Windows ou Linux)
- Linux : bibliothèques graphiques usuelles (X11 ; `libICE`, `libSM`, `libfontconfig`). Non encore testé, voir les limites.
- Aperçu web : runtime **Microsoft Edge WebView2** sous Windows (présent sur Windows 10 et 11 à jour, sinon programme d'installation « Evergreen ») ; **WebKitGTK 4.1** sous Linux (paquet `libwebkit2gtk-4.1-0` ou `webkit2gtk4.1` selon la distribution). Sans moteur, le volet affiche le prérequis, et l'ouverture dans le navigateur externe reste possible.
- Émulateurs Android (facultatif) : SDK Android avec les composants **Android Emulator** et **Platform-Tools**, et au moins un appareil virtuel (AVD) créé avec Android Studio ou `avdmanager`.
- Services de langage (facultatif) : un serveur LSP par langage, installé par vos soins (voir plus bas).
- Pour les agents (facultatif) : [Claude Code](https://docs.anthropic.com/en/docs/claude-code) installé et connecté à votre compte, et/ou [Codex](https://github.com/openai/codex) (OpenAI) installé et connecté (`codex login`). Gemini CLI est seulement détecté pour l'instant.

## Commandes

```sh
dotnet build                              # compiler toute la solution
dotnet test                               # tests unitaires de Cubane.Core
dotnet run --project src/Cubane.App       # lancer Cubane
dotnet run --project src/Cubane.App -- <dossier|fichier>   # ouvrir directement un dossier ou un fichier
```

Installeur Windows pour d'autres postes : `powershell -NoProfile -ExecutionPolicy Bypass -File tools\Build-Installer.ps1` produit `dist\installeur\Cubane-Setup-<version>.exe`, soit environ 37 Mo. L'application est autonome (.NET inclus) et s'installe sans droits administrateur sur Windows 10 et 11 x64, avec un raccourci dans le menu Démarrer, un raccourci sur le bureau en option, et la désinstallation. Le script demande Inno Setup 6 (`winget install JRSoftware.InnoSetup`) ; la définition de l'installeur est dans `installer\Cubane.iss`.

Variable d'environnement `CUBANE_CONFIG_DIR` : utilise un autre dossier de préférences et d'historique (tests, mode portable).

Réglages des agents : fenêtre **Paramètres des agents…** (menu Affichage, menu Paramètres de la barre d'activité, ou bouton ⚙ de l'en-tête de la conversation). Pour chaque fournisseur (Claude Code, Codex, Gemini) : état détecté (installation, version, connexion, avertissements), Vérifier, Se connecter (parcours officiel en terminal externe), chemin de l'exécutable (détection automatique ou chemin imposé, Parcourir, Réinitialiser) et, pour Claude Code, mode d'autorisation par défaut (seulement les modes annoncés par la CLI installée ; `auto` avec avertissement et confirmation ; `bypassPermissions` jamais proposé), modèle (liste « Par défaut », Opus, Sonnet, Haiku en « dernière version » — alias résolus par la CLI —, versions fixes Fable 5.2, Opus 5.5, Sonnet 5.5, Haiku 5.5, Opus 5, Sonnet 5, Haiku 4.5, ou « Autre… » avec un identifiant saisi, vérifié avant enregistrement) et outils autorisés ; les capacités absentes sont affichées comme indisponibles. Onglet **Catalogue** : 17 CLI d'agents, avec recherche et filtres : Installés, Non installés, Mise à jour disponible, Intégrés, Détection seulement. Chaque fiche donne l'éditeur, la documentation officielle, le niveau d'intégration, les plateformes, les prérequis et les méthodes officielles. **Détecter** (local) cherche chaque outil dans le PATH et aux emplacements documentés, lit sa version et déduit son origine (npm, uv, pipx, installateur natif… ou inconnue). « Utiliser celle-ci » choisit entre plusieurs installations. **Télécharger et installer** apparaît pour une méthode npm, uv ou pipx validée ou explicitement documentée sur votre système, et seulement si aucune installation utilisable n'est détectée (sinon : « Mettre à jour »). Un exécutable trouvé dont la commande de version échoue est signalé « Trouvé, mais inutilisable ». Cubane affiche la source, la commande et les droits, ouvre la commande dans un terminal externe après confirmation, puis « Vérifier le résultat » relance la détection. **Rechercher les mises à jour** (réseau, ne transmet que le nom du paquet) interroge le registre npm ou PyPI selon l'origine de l'installation. Le résultat est l'un de cinq états : À jour, Mise à jour disponible, Version locale inconnue, Vérification impossible, Non pris en charge. La date, le canal et la source sont affichés, et le dernier résultat reste visible, marqué ancien, si le réseau échoue. **Mettre à jour** utilise le gestionnaire de l'installation, jamais un autre, et attend la fin des tours en cours de ce fournisseur. La recherche automatique est facultative et désactivée par défaut : chaque jour, chaque semaine… ; elle ne fait que signaler. **Ajouter une CLI personnalisée…** : nom, exécutable, arguments de version, documentation ; détection et ouverture dans un terminal seulement. Réglages : `AgentCliUpdateCheckEnabled`, `AgentCliUpdateCheckIntervalHours`, `AgentCliUpdateCheckLastRun`, `CustomAgentClis` ; historique des vérifications dans `agents/cli-update-checks.json`. Voir [docs/adr/0010-catalogue-cli-agents.md](docs/adr/0010-catalogue-cli-agents.md). Onglet Général : fournisseur par défaut, historique (activé, nombre maximal de sessions, ouverture du dossier) et dossiers autorisés (retrait avec confirmation). Dans `settings.json` (schéma 2), les réglages par fournisseur sont dans `AgentProviders` (`ExecutablePath`, `PermissionMode`, `Model`, `AllowedTools`, clé = identifiant du fournisseur) ; les anciennes clés `AgentExecutables`, `AgentPermissionMode`, `AgentModel`, `AgentAllowedTools` sont migrées automatiquement et restent synchronisées (miroir pour Claude Code). Autres clés : `AgentHistoryEnabled`, `AgentHistoryMaxSessions`, `TrustedAgentFolders`.

## Disposition et explorateur Android

Quand un fichier est ouvert, **le code occupe le centre** et **la conversation apparaît à droite**, avec un séparateur ajustable. Le code garde au moins 60 % de l’espace disponible après la barre latérale. Ctrl+E masque ou réaffiche le code ; le bouton Code du rail de gauche permet de l’agrandir. Quand le code est masqué, la conversation occupe tout l’espace de travail.

Pour un projet Android Gradle conventionnel, l’explorateur propose **Android / Projet**. La vue Android regroupe les modules, `manifests`, `kotlin + java` (avec les sources de test et variantes identifiées), les packages compacts, `res` et les **Scripts Gradle**. La vue Projet conserve l’arborescence physique complète. Les groupes logiques ne peuvent être renommés, déplacés ou supprimés ; choisissez un dossier réel ou la vue Projet pour créer un élément. Cette projection repose sur les dossiers conventionnels, sans synchronisation Gradle : les chemins personnalisés et modules externes nécessitent la vue Projet. Voir [ADR 0021](docs/adr/0021-explorateur-android-et-code-central.md).

## Développement et aperçu (étape 4)

**Vérifier le résultat d'un tour.** Après un tour d'agent, utilisez **Vérifier le résultat…** dans sa carte d'activité, ou **Vérifications…** depuis sa fenêtre Modifications. Choisissez le dossier puis une commande de Compilation ou de Tests/contrôles détectée ou définie dans `.cubane/commands.json`. La commande exacte, son dossier et sa source sont affichés ; **Exécuter la vérification** la lance explicitement, **Arrêter** interrompt son exécution. Le résultat conserve date, durée, code de sortie et journal, avec diagnostics ouvrables dans l'éditeur (formats `fichier(ligne,colonne): error/warning` et `fichier:ligne:colonne: error/warning`). Les résultats restent attachés au tour choisi même si vous changez de conversation. Les vues ouvertes gardent cette session en mémoire ; fermez-les avant de supprimer la conversation.

Les résultats **Cubane** correspondent aux commandes réellement lancées depuis cette vue. Les vérifications reconnues dans les événements de la **CLI** restent des annonces du fournisseur ; sans code de sortie structuré, leur résultat est non confirmé. Les instantanés **LSP** capturent seulement les diagnostics déjà disponibles des documents suivis, éventuellement non enregistrés : aucun serveur n'est relancé et l'absence de diagnostic ne valide pas le projet. Un code de sortie zéro signifie que la commande s'est terminée sans échec, pas que tous les tests attendus ont été exécutés.

Les contrôles portent sur le disque : un agent actif dans le dossier ou un tampon non enregistré bloque le lancement. Cubane indique si les fichiers capturés du tour correspondaient au disque au lancement, si le projet a changé pendant le contrôle et, à la sélection/actualisation d'un résultat, si son état suivi est devenu ancien. L'empreinte utilise les exclusions et limites des relevés (50 000 fichiers, contenu jusqu'à 512 Kio par fichier, métadonnées sinon) ; un périmètre incomplet est signalé. Les journaux sont masqués avec les règles existantes et limités à environ 128 000 caractères (début et fin), avec 200 diagnostics au plus. Les résultats suivent les options d'historique de la conversation ; une exécution inachevée après réouverture est indiquée comme non confirmée. Aucune vérification n'est lancée automatiquement. Voir [ADR 0024](docs/adr/0024-verifications-des-tours.md).

**Activité du code en direct.** Sous l'activité de chaque tour, une carte visible sans dépliage liste les lectures, écritures, créations/suppressions annoncées et commandes connues de Claude Code/Codex. Chaque ligne affiche sa source et son état : en cours, terminée ou en échec **selon la CLI**, ou fin non confirmée. Un appel de `Write` est présenté comme une écriture, car il peut remplacer un fichier existant ; les effets d'une commande shell ne sont pas déduits de son texte. Les sous-agents sont identifiés lorsque le fournisseur transmet leur parent. Le bouton **Code** rejoint le fichier et la position annoncée lorsqu'ils appartiennent aux dossiers de la conversation ; cette position peut avoir changé depuis l'annonce.

Avec le suivi des fichiers activé, Cubane regroupe les signaux disque environ toutes les 500 ms et vérifie l'état des fichiers concernés (empreinte jusqu'à 512 Kio, sinon taille/date). Ces lignes portent la source **Disque**, sans prétendre identifier leur auteur. La source **Bilan** correspond au relevé avant/après de fin de tour. Deux sessions qui déclarent cibler le même fichier, dont au moins une en écriture, reçoivent toutes deux une alerte de ciblage simultané ; cela ne verrouille pas le fichier. Les six éléments les plus récents sont visibles directement, le détail en montre jusqu'à 200. La surveillance est bornée à 256 constats par tour ; exclusions, erreurs et pertes de notifications sont signalées, et le bilan final reste la référence dans son périmètre suivi. Les événements disponibles restent consultables après réouverture lorsque l'historique est activé. Voir [ADR 0023](docs/adr/0023-suivi-code-en-direct.md).

**Modifications des agents.** Après un tour ayant touché des fichiers, cliquez sur **Voir les modifications…** dans son bilan. Une arborescence regroupe les fichiers par dossiers, avec icônes, nombre de fichiers et états Créé / Modifié / Supprimé. Recherchez un nom ou un chemin, ou filtrez par type de modification. Le panneau se redimensionne sur grand écran ; en fenêtre étroite, il passe au-dessus du code. Sélectionnez un fichier pour voir ses différences en vue unifiée ou **Côte à côte**, avec en-têtes Avant/Après, gouttières de numéros séparées et texte sélectionnable. `−` rouge désigne une suppression, `+` vert un ajout ; les flèches parcourent les blocs avec un compteur. **Tout le contexte** développe les lignes inchangées. Les onglets **Avant** et **Après** donnent les états capturés en lecture seule. Sélectionnez une ligne puis utilisez **Ouvrir la ligne dans le code**, Entrée ou un double-clic. La navigation est refusée si le fichier a changé depuis le relevé ou si un tampon non enregistré est ouvert ; un fichier supprimé reste consultable dans l'état Avant. Voir [ADR 0026](docs/adr/0026-lisibilite-differences.md).

Cette comparaison est disponible pour les nouveaux tours avec `AgentTrackFileChanges` activé (par défaut). Les états des fichiers changés sont conservés dans l'historique local lorsqu'il est activé, avec masquage heuristique des secrets reconnus. Les anciens tours restent lisibles mais ne peuvent pas reconstituer leurs contenus passés. La capture est limitée à 512 Kio par fichier et 16 Mio de texte et d'octets retenus en mémoire par relevé et par dossier ; les binaires, liens, erreurs de lecture et limites de capture sont signalés. Les petits fichiers sont comparés aussi par empreinte SHA-256 ; au-delà de 512 Kio, la détection repose sur taille/date. Les dossiers générés habituels restent exclus. Il s'agit des changements constatés pendant le tour, pas d'une preuve de leur auteur : l'utilisateur, un autre outil ou une session concurrente peuvent également intervenir. Voir [ADR 0020](docs/adr/0020-comparaison-modifications-agents.md).

**Relire et restaurer.** Pour les nouveaux tours, cette même fenêtre propose **Conserver ces modifications** (mémorise la relecture), **Restaurer le fichier…** et **Restaurer le bloc…** avec choix du bloc. Pour une création, le retour arrière propose de supprimer le fichier ; pour une suppression, il propose de le recréer. Une fenêtre montre le contenu actuel et le résultat proposé : rien n'est écrit sans confirmation. Le fichier est revérifié ensuite ; un retour arrière complet refuse les changements ultérieurs, tandis qu'un bloc peut préserver les changements ultérieurs distincts. Un chevauchement, un tampon non enregistré ou un agent actif dans le dossier empêche la restauration. Avant chaque opération, une copie exacte de l'état actuel est enregistrée ; **Annuler une restauration…** permet de choisir cette copie et de prévisualiser son rétablissement, soumis aux mêmes contrôles.

Les points exacts sont séparés des comparaisons masquées dans `<config>/agents/restore-points` (code local non chiffré, hors exports de conversation), conservés après fermeture avec l'historique et supprimés avec la conversation. Limite de stockage : 256 Mio ; un dépassement est signalé sans effacer d'anciens points. Historique désactivé : points uniquement en mémoire pendant la session. Les contenus avec secrets reconnus, binaires, liens ou captures incomplètes ne peuvent pas être restaurés : Cubane ne réécrit jamais le masque à la place du contenu réel. Les anciens tours sans point exact restent consultables. Les points sont finalisés à la fin du tour, y compris après un arrêt demandé ; un arrêt brutal de Cubane pendant le tour ne garantit pas de point pour ce tour. Voir [ADR 0022](docs/adr/0022-restauration-modifications-agents.md).

**Boîte à outils d’interfaces.** Ouvrez le panneau Code, puis l’onglet **Boîte à outils** (également dans **Affichage > Boîte à outils du projet**). Choisissez Compose, WPF, Avalonia, WinForms ou HTML puis **Nouveau composant…** : un nouvel onglet contient le code généré, à enregistrer dans votre projet avec Ctrl+S. Ajoutez texte, bouton, champ ou case à cocher ; sélectionnez un composant dans la liste ou l’aperçu, modifiez texte et dimensions puis cliquez sur **Appliquer**. La disposition verticale/horizontale et les boutons Monter/Descendre organisent les composants. **Détacher l’aperçu** ouvre une fenêtre séparée ; la fermer le rattache.

Ce premier aperçu est **schématique**, rendu avec Avalonia, et suit les modifications du code reconnu après 250 ms. L’édition visuelle fonctionne seulement sur le sous-ensemble exact produit par le générateur ; l’ajout de logique personnalisée, d’attributs ou une mise en forme différente bloque la régénération pour préserver le code. Les projets existants arbitraires, les dispositions imbriquées et les rendus natifs fidèles ne sont pas encore pris en charge. Le code produit s’intègre dans un projet disposant des dépendances du framework (Material 3 pour Compose ; Windows pour WPF/WinForms). Voir [ADR 0018](docs/adr/0018-concepteur-interfaces.md).

| Domaine | Disponible |
|---|---|
| Commandes de projet (Ctrl+Maj+B) | Vue « Commandes » de la barre latérale. Les commandes sont détectées dans le dossier ouvert : scripts `package.json` (npm, yarn, pnpm ou bun selon le fichier de verrouillage), .NET (build, test, et run des projets exécutables), Gradle (wrapper en priorité ; `assembleDebug` et `installDebug` pour Android), Cargo, Go, cibles d'un `Makefile`, Python (`pip install`, `pytest`, `main.py`/`app.py`/`manage.py`), CMake. Elles sont classées en Compilation, Tests, Lancement et Autres, et rien n'est exécuté sans clic. Chaque commande affiche une courte description sous son nom et a ses boutons Exécuter et Arrêter, et plusieurs peuvent tourner en parallèle. « Créer .cubane/commands.json » enregistre les commandes du projet sans jamais écraser un fichier existant. Une erreur dans ce fichier est affichée avec sa ligne et sa colonne. |
| Panneau du bas | Onglets **Terminal** (Ctrl+J), **Sortie** (Ctrl+Maj+U) et **Problèmes** (Ctrl+Maj+M). La Sortie montre chaque exécution avec un en-tête de début et un de fin (code de sortie, durée), sans les séquences de couleur. Boutons Effacer et Tout arrêter. |
| Aperçu web (Ctrl+Maj+V) | Volet à droite de l'éditeur, dans le panneau de code : adresse, précédent, suivant, recharger (F5), ouvrir dans le navigateur. Une adresse `http://localhost:port` repérée dans la sortie d'une commande est proposée dans la barre d'état. Pour afficher un fichier HTML : « Aperçu du fichier actif » (menu Affichage) ou « Aperçu web » (menu contextuel de l'explorateur, proposé seulement pour un fichier `.html`, `.htm` ou `.xhtml`). Pour un autre type de fichier, l'aperçu s'ouvre sur sa barre d'adresse sans le charger. Un message explique le problème si le serveur ne répond pas ou si l'adresse est invalide. |
| Appareils Android (Ctrl+Maj+D) | Vue « Appareils ». Le SDK est cherché dans le réglage `AndroidSdkPath`, puis `ANDROID_HOME`, `ANDROID_SDK_ROOT`, puis l'emplacement par défaut d'Android Studio. La vue liste les AVD et leur état, et les appareils physiques connectés. Lancement avec l'option « Ne pas enregistrer l'état » (`-no-snapshot-save`) et arrêt. Les prérequis manquants sont affichés avec la marche à suivre. L'émulateur s'ouvre dans sa propre fenêtre. Si un émulateur lancé depuis Cubane tourne encore à la fermeture, Cubane demande s'il faut l'arrêter. |
| Services de langage (LSP) | Les diagnostics sont soulignés dans l'éditeur et listés dans Problèmes : un double-clic ou Entrée ouvre le fichier à la ligne. Complétion (Ctrl+Espace et caractères déclencheurs du serveur), aller à la définition (F12), mise en forme du document (Maj+Alt+F), aussi dans le menu Édition. L'info-bulle au survol montre les diagnostics, et la documentation si le serveur la fournit. La barre d'état indique l'état du serveur du fichier actif, avec la commande d'installation s'il manque. Menu Affichage > « Redémarrer les serveurs de langage ». |

Serveurs de langage connus par défaut. Aucun n'est fourni avec Cubane : installez ceux dont vous avez besoin ; Cubane les cherche dans le `PATH`.

| Langage | Commande | Installation suggérée |
|---|---|---|
| C# | `csharp-ls` | `dotnet tool install --global csharp-ls` |
| TypeScript, JavaScript | `typescript-language-server --stdio` | `npm install -g typescript typescript-language-server` |
| Python | `pyright-langserver --stdio`, sinon `pylsp` | `npm install -g pyright` ou `pip install python-lsp-server` |
| Rust | `rust-analyzer` | `rustup component add rust-analyzer` |
| Go | `gopls` | `go install golang.org/x/tools/gopls@latest` |
| C, C++ | `clangd` | installer clangd (LLVM) |
| Java | `jdtls` | Eclipse JDT Language Server |
| Kotlin | `kotlin-language-server` | kotlin-language-server |

Format de `.cubane/commands.json`, à versionner avec le projet (commentaires et virgules finales acceptés). Une commande du fichier remplace la commande détectée de même nom :

```json
{
  "schemaVersion": 1,
  "commands": [
    { "name": "dev", "description": "Démarre le serveur de développement.", "command": "npm run dev", "group": "Run" },
    { "name": "tests api", "command": "dotnet test", "cwd": "api", "group": "Test" }
  ]
}
```

`description` (facultatif) : descriptif affiché sous le nom de la commande. Les commandes détectées reçoivent une description adaptée ; les scripts npm et cibles Make sont identifiés sans présumer de leur contenu. `group` : `Build`, `Test`, `Run` ou `Other`. `cwd` (facultatif) : dossier relatif au projet. Les commandes sont lancées par `cmd /D /S /C` sous Windows et par `/bin/sh -c` ailleurs.

Réglages de l'étape 4 dans `settings.json` (pas encore d'écran dédié) :

| Clé | Rôle |
|---|---|
| `LanguageServers` | Commande imposée par langage, par exemple `{ "csharp": "C:\\outils\\csharp-ls.exe", "python": "pylsp" }`. Une chaîne vide désactive le langage. Identifiants : `csharp`, `typescript`, `javascript`, `python`, `rust`, `go`, `cpp`, `java`, `kotlin`. |
| `LanguageServersEnabled` | `false` désactive tous les serveurs de langage (`true` par défaut). |
| `AndroidSdkPath` | Dossier du SDK Android, s'il n'est pas trouvé automatiquement. |
| `AndroidNoSnapshotSave` | Option « Ne pas enregistrer l'état » de la vue Appareils (`false` par défaut). |
| `PreviewLastUrl`, `PreviewWidth` | Dernière adresse de l'aperçu et largeur du volet, mémorisées automatiquement. |

## Navigation, Git et débogage (étape 5 du parcours IDE)

**Lecture des différences.** Dans **Voir les modifications…**, choisissez **Vue unifiée** ou **Côte à côte** : numéros avant/après séparés du code, fonds distincts pour ajouts et suppressions, police monospace de 14 points réglable par **A− / A+**, flèches pour passer d'un bloc au suivant et option **Tout le contexte**. Les lignes longues restent sur une ligne avec défilement horizontal. Sur grand écran, les fichiers sont à gauche ; dans une fenêtre étroite, ils passent au-dessus. Les informations du relevé et commandes de restauration sont repliables pour laisser de la place au code. Cette présentation est aussi utilisée pour Git, les corrections/renommages LSP et la confirmation d'un retour arrière. Les états complets Avant/Après restent consultables. Voir [ADR 0026](docs/adr/0026-lisibilite-differences.md).

Cette étape complète le parcours de contrôle des interventions IA ; elle est distincte de l'ancienne étape « automatisation » du planning initial. Les outils s'ouvrent dans une fenêtre Cubane liée au projet, via **Affichage › Git…** ou **Outils de débogage…**. Voir [ADR 0025](docs/adr/0025-outils-developpement.md).

| Action | Accès |
|---|---|
| Rechercher du texte dans le projet | Édition, Ctrl+Maj+F ; résultats ouvrables à la ligne |
| Références du symbole | Édition, Maj+F12 |
| Symboles du document | Édition, Ctrl+Alt+O |
| Renommer un symbole | Édition, F2 dans l'éditeur |
| Corrections du serveur de langage | Édition, Ctrl+. |
| Démarrer / continuer le débogage | F5 |
| Ajouter / retirer un point d'arrêt à la ligne du curseur | F9 |
| Pas suivant / entrer / sortir | F10 / F11 / Maj+F11 |
| Arrêter le débogage | Maj+F5 |

**Navigation et modifications.** Références, symboles, renommage et corrections dépendent des capacités du serveur LSP installé. Les changements textuels, même sur plusieurs fichiers, passent par une prévisualisation Avant/Après et une confirmation : ils modifient seulement les tampons, restent annulables par fichier et doivent être enregistrés explicitement. Les versions, plages et changements intervenus pendant la prévisualisation sont vérifiés avant application. Les opérations sur fichiers (création, déplacement, suppression), commandes arbitraires LSP et fichiers hors du projet sont refusés. Prévisualisation limitée à 200 fichiers, 10 000 modifications, 512 K caractères par document et deux millions de caractères avant/après au total.

La recherche textuelle est littérale, avec option de casse. Elle porte sur les fichiers du disque et exclut les dossiers générés connus, les liens et les fichiers binaires ; plafonds : 20 000 fichiers, 500 résultats, 512 Kio par fichier. Un résultat incomplet est signalé.

**Git local.** Nécessite `git` dans le PATH et un dépôt existant (le projet peut être un sous-dossier). La vue affiche sa racine, la branche, les fichiers de travail et l'index, les différences, la préparation/retrait d'un fichier de l'index, le commit de l'index relu, la création et le changement de branche locale avec confirmation. Un index changé depuis sa lecture impose une actualisation avant commit. Les conflits sont signalés et ouvrables dans l'éditeur pour résolution manuelle, puis préparation. Les actions d'écriture refusent les agents actifs dans le dépôt ; changer de branche refuse les tampons non enregistrés. Cette version ne propose ni synchronisation distante ni résolution automatique de conflits.

**Débogage DAP.** L'onglet Débogage crée, sans remplacer un fichier existant, un modèle `.cubane/debug.json`, ouvrable dans l'éditeur. Installez séparément un adaptateur **DAP sur entrée/sortie standard**, renseignez sa commande et les options de lancement attendues par cet adaptateur, enregistrez puis rechargez les configurations. Exemple de structure à adapter (le nom d'adaptateur ci-dessous est indicatif) :

```json
{
  "schemaVersion": 1,
  "configurations": [{
    "name": "Mon programme",
    "adapter": "/chemin/vers/adaptateur-dap",
    "args": [],
    "request": "launch",
    "configuration": {
      "program": "${workspaceFolder}/chemin/vers/programme",
      "cwd": "${workspaceFolder}",
      "console": "internalConsole"
    }
  }]
}
```

`request` accepte aussi `attach`, avec les champs propres à l'adaptateur. `${workspaceFolder}` est remplacé dans les arguments et la configuration ; aucun autre format de configuration IDE n'est importé. Compilez d'abord si nécessaire : Cubane ne compile ni n'installe automatiquement. Les demandes de terminal externe (`runInTerminal`) ne sont pas prises en charge ; choisissez une console interne compatible. Les points d'arrêt sont mémorisés par projet et distingués selon leur confirmation par l'adaptateur ; ils restent attachés à des numéros de ligne. L'éditeur marque les points et la ligne courante ; la vue propose pause, fils d'exécution, pile, portées, variables et enfants des variables. Fermer les outils arrête la session ; un lancement est terminé, une session attachée demande seulement la déconnexion. Les options et la prise en charge effective dépendent de l'adaptateur.

Validation : compilation WSL, 894 tests réussis et 1 ignoré sous WSL et Windows ; scénario d'interface sur bureau Windows invisible avec recherche, prévisualisation multi-fichiers, Git réel et Python/debugpy réel (point vérifié, pile, variables, pas à pas, reprise, arrêt). Rendus clair/sombre à 1080/640 inspectés. Les autres adaptateurs et l'interface Linux native restent à vérifier.

## Fonctionnalités du socle

| Domaine | Disponible |
|---|---|
| Projet | Ouvrir un dossier (Ctrl+Maj+O), dossiers récents, fermer le dossier, ouverture via la ligne de commande |
| Disposition | **La conversation avec l'agent occupe le centre de la fenêtre** (fil centré, bulles de l'utilisateur à droite). Une session vide affiche la saisie au milieu de l'écran avec le choix du projet et du fournisseur, et des suggestions (plan, débogage, explication du projet, tests) qui pré-remplissent la saisie sans l'envoyer. La saisie arrondie regroupe « Fichier actif », le mode d'autorisation et les options (menu ▾), le sélecteur de modèle (appliqué dès le prochain message, y compris dans la session affichée ; un changement en cours de conversation est signalé dans le fil) et le bouton Envoyer ↑ (Ctrl+Entrée) ou Arrêter. **Le code s'ouvre dans le panneau de droite** (onglets, aperçu web, panneau du bas Terminal/Sortie/Problèmes) ; il s'affiche automatiquement à l'ouverture d'un fichier, du terminal ou de l'aperçu, et Ctrl+E et le bouton Code en haut à droite affichent ou masquent le code en partageant l’espace avec la conversation. Le bouton Code de la barre de gauche affiche le code sur tout l’espace central à la place de la conversation ; un second clic revient à la conversation. Depuis ce mode, le bouton en haut à droite rétablit la vue partagée. Ctrl+Maj+A place le curseur dans la saisie de l'agent. Voir [docs/adr/0006-disposition-conversation-au-centre.md](docs/adr/0006-disposition-conversation-au-centre.md) |
| Fenêtres | Décoration propre à Cubane à la place de la barre de titre native : icône, nom, menu principal intégré, titre, boutons réduire / agrandir-restaurer / fermer aux couleurs du thème. Glisser la barre déplace la fenêtre, double-clic agrandit ou restaure ; redimensionnement par les bords, ancrage et Snap Layouts (Windows 11) conservés. Les boîtes de dialogue utilisent la même barre. Voir [docs/adr/0007-decoration-de-fenetre-cubane.md](docs/adr/0007-decoration-de-fenetre-cubane.md) |
| Barre latérale | Barre d'activité à gauche (Explorateur, Agents, Commandes, Code, Terminal, Aperçu web, Appareils Android, Paramètres). Ctrl+B replie le panneau, Ctrl+Maj+E l'Explorateur, Ctrl+Maj+G la vue « Projets et sessions » : dossiers récents avec leurs dernières sessions et leur état (en cours), bouton + pour une nouvelle session dans un projet, ouverture d'une session en un clic (si elle appartient à un autre projet, ce projet est ouvert dans l'éditeur et l'explorateur ; une conversation hors projet ne change pas le dossier). Nouvelle session (Ctrl+Maj+N ou bouton de la barre supérieure) démarre une nouvelle session dans le projet choisi et place le curseur dans la saisie centrale |
| Travail simultané | Plusieurs sessions d'agents en parallèle, dans un ou plusieurs projets : changer de session, de dossier ou de fournisseur n'interrompt pas un tour ; nombre d'agents en cours dans la barre d'état ; brouillon conservé par session ; « Transmettre… » sur une réponse ou une liste de fichiers modifiés place le texte, avec son origine, dans la saisie d'une autre session (autre projet ou fournisseur possible) pour relecture avant envoi ; avertissement avant de lancer un tour dans un dossier où un autre agent travaille ; liste des fichiers créés, modifiés ou supprimés après chaque tour, avec signalement des sessions concurrentes ; confirmation à la fermeture si des agents travaillent encore (ADR 0003) |
| Explorateur | Arborescence chargée à la demande, mise à jour automatique lors des changements sur disque, créer un fichier ou dossier, renommer (F2), déplacer, supprimer (Suppr, avec confirmation), recherche de fichiers par nom (Ctrl+P) ; icônes de fichiers et de dossiers, aussi dans les résultats de recherche, en couleur selon le langage, le nom ou le type (thème Material Icon Theme, variantes claires avec un thème clair) |
| Éditeur | Onglets avec l'icône du fichier, coloration syntaxique (grammaires TextMate de VS Code — C#, Java, PHP, JS/TS, JSON, XML/XAML, YAML, INI… — complétées par Cubane pour Kotlin, Scala, Haskell, Zig, Elixir, TOML, CSV/TSV (une couleur par colonne), Protocol Buffers, GraphQL, HCL/Terraform, et par nom de fichier : Dockerfile, Makefile, .env… ; voir `Cubane.Core/Text/Syntax`), recherche/remplacement (Ctrl+F / Ctrl+H), numéros de ligne, retour à la ligne (Alt+Z), zoom (Ctrl+ +/−/0), fichiers sans titre (Ctrl+N), Enregistrer / sous / tout |
| Fichiers | Tout fichier peut être ouvert ; détection et préservation de l'encodage (UTF-8 avec ou sans BOM, UTF-16 LE/BE, UTF-32 LE, ISO-8859-1) et des fins de ligne (LF, CRLF, CR, signalement des fins mixtes) ; conversion via le menu Édition ; fichiers binaires et très volumineux non ouverts en texte pour ne pas les altérer ; écriture atomique |
| Modifications externes | Rechargement automatique si le fichier n'a pas de modification locale ; sinon bandeau « Recharger / Garder ma version » ; confirmation avant d'écraser une version disque plus récente |
| Terminal | Shell intégré (Ctrl+J) dans le dossier du projet, historique ↑/↓, arrêter, redémarrer |
| Agents IA (à droite du code ; Ctrl+Maj+A pour la saisie) | Détection de Claude Code, Codex et Gemini CLI (version, connexion, incompatibilités) ; connexion via le parcours officiel de la CLI dans un terminal externe ; sessions Claude Code et Codex par projet (Codex : `codex exec --json`, reprise avec `codex exec resume`, modes Lecture seule / Modifier le projet / Automatique, modèles GPT lus dans le catalogue de la CLI installée, jetons consommés affichés en fin de tour) avec reprise de conversation ; réponses rendues en Markdown (blocs de code avec copie, liens web seulement), bouton « Copier » ; « En réflexion… » animé avec durée, puis « Temps d'activité : … » et volet dépliable des outils utilisés et de leurs résultats ; position de lecture conservée quand on remonte dans le fil, avec un bouton « Messages récents » ; réponse affichée progressivement pendant sa rédaction (texte déjà reçu conservé en cas d'arrêt) ; des erreurs et d'un récapitulatif par tour (durée, coût estimé, actions refusées) ; modes d'autorisation (plan, demander, accepter les modifications…), outils autorisés, modèle ; fenêtre « Paramètres des agents » ; bouton Arrêter ; autorisation par dossier ; option « Joindre le fichier actif » ; images jointes (« ＋ Image », Ctrl+V d'une capture, glisser-déposer ; Claude Code et Codex, voir [docs/adr/0017-images-jointes.md](docs/adr/0017-images-jointes.md)) ; historique local avec masquage des secrets |
| Thèmes | Menu Affichage > Thème ou bouton Paramètres de la barre d'activité, appliqué sans redémarrage : **Cubane sombre** (défaut), **Cubane clair**, **Graphite** (sombre neutre, formes très arrondies, dans l'esprit des assistants conversationnels), **Porcelaine** (sa version claire), **Argile** (sombre chaud, accent terre cuite, dans l'esprit des outils d'agents en terminal), **Parchemin** (sa version claire), **Suivre le système** (Cubane sombre ou clair). Chaque thème fixe la palette, la variante Fluent claire/sombre (que suit la coloration syntaxique), les arrondis et les bordures. Valeur `Theme` de `settings.json` : `Dark`, `Light`, `System`, `Graphite`, `Porcelaine`, `Argile`, `Parchemin` (valeur inconnue → `Dark`). Voir [docs/adr/0004-themes-visuels.md](docs/adr/0004-themes-visuels.md) |
| Préférences | Thème, options d'éditeur, taille et position de la fenêtre, dossier et onglets rouverts au démarrage. Fichier JSON versionné : `%APPDATA%\Cubane\settings.json` (Windows), `$XDG_CONFIG_HOME/cubane/settings.json` ou `~/.config/cubane/settings.json` (Linux) |

## Conversations et projets

La vue **Projets et sessions** (Ctrl+Maj+G) est affichée par défaut dans le panneau de gauche. Le choix d'une autre vue et la visibilité du panneau restent mémorisés entre les lancements. Elle sépare les projets par des en-têtes bordés, avec un compteur et un chevron. Les conversations sont indentées ; leur date, leur fournisseur et leur état restent lisibles sous le titre. La recherche retrouve un projet ou une conversation en conservant ses ancêtres visibles.

Le **+ d'un projet** prépare une conversation principale. Le **+ d'une conversation** crée une conversation enfant indépendante, enregistrée immédiatement dans l'historique : elle utilise initialement le même projet et fournisseur, sans recopier le contexte du parent ni envoyer de message. Plusieurs niveaux sont possibles. Les chevrons replient les enfants et conservent leur état pendant les actualisations. L'historique doit être activé pour créer des enfants. Voir [ADR 0011](docs/adr/0011-navigation-conversations-imbriquees.md).

**Dossiers et conversations hors projet.** L'en-tête de la conversation affiche ses dossiers : le dossier du projet, puis les dossiers associés. **+ Dossier** en ajoute un : l'agent pourra y accéder, en plus de son dossier de travail, à partir du message suivant. Le **×** d'une puce le retire, sans supprimer de fichier. Le groupe **Hors projet**, toujours présent dans la liste et dans la puce « Projet », réunit les conversations qui n'appartiennent à aucun projet. Chacune travaille dans son propre dossier, `agents/conversations/<id>` dans la configuration, créé au premier message. Elle peut aussi recevoir des dossiers associés. Sans projet ouvert, une nouvelle conversation est hors projet. Les dossiers associés sont transmis avec `--add-dir` (Claude Code, Codex) ; si la version installée ne l'accepte pas, le fil le signale. Voir [ADR 0013](docs/adr/0013-dossiers-associes-et-conversations-hors-projet.md).

Le **clic droit sur une conversation** ouvre son menu : Ouvrir, Nouvelle conversation enfant, **Renommer…** (F2), Copier l'identifiant de la conversation (Cubane), Copier l'identifiant de reprise (identifiant de la CLI, utilisable avec `claude --resume` ou `codex exec resume`, proposé seulement après un premier tour), Ouvrir le dossier du projet (gestionnaire de fichiers du système) et **Supprimer…** (Suppr). F2 et Suppr fonctionnent aussi sur la conversation qui a le focus ; l'en-tête de la conversation affichée propose également « Renommer » à côté de la corbeille.

- **Renommer** change seulement le titre (une ligne, 120 caractères au plus) ; la date d'activité et l'ordre de la liste ne changent pas.
- **Supprimer** demande toujours une confirmation, car la suppression est définitive. Si la conversation a des enfants, Cubane propose de la supprimer **seule** (ses enfants sont conservés et deviennent des conversations principales) ou **avec tous ses enfants**, sur tous les niveaux. La conversation conservée par la CLI elle-même n'est pas supprimée.
- Une conversation **en cours d'exécution** ne peut être ni renommée ni supprimée, y compris un enfant concerné par une suppression « avec ses enfants ». Cubane propose d'arrêter le tour ; relancez l'action une fois le tour terminé. Supprimer la conversation **affichée** ouvre une nouvelle conversation vide dans le même projet, et son brouillon est abandonné.

Le **clic droit sur un projet** (en-tête de projet de la vue Projets et sessions) propose : Nouvelle conversation principale, Déplier ou Replier les conversations, **Ouvrir dans l'éditeur** (seulement si le projet n'y est pas déjà ouvert), Ouvrir le dossier du projet (gestionnaire de fichiers du système), Copier le chemin, **Dossiers du projet** (dossiers transmis à toutes ses conversations), **Récapitulatif des développements…** et **Préfixe des conversations…** (voir plus bas), **Renommer le projet…** (nom affiché dans Cubane seulement, émojis acceptés avec une palette de suggestions ; le dossier garde son nom sur le disque) et **Supprimer le projet et ses conversations…** (après confirmation ; le dossier et ses fichiers sont conservés, et le projet est d'abord fermé s'il est ouvert dans l'éditeur). Pour le groupe **Hors projet**, seuls la nouvelle conversation et le repli sont proposés.

**Sections.** Le clic droit sur un projet propose **Nouvelle section…**. Une section regroupe des conversations principales ; leurs enfants les suivent. Pour ranger une conversation, faites un clic droit dessus, puis **Ranger dans une section** : choisissez une section, « Sans section » ou « Nouvelle section… ».

L'en-tête d'une section affiche :

- un chevron pour la replier (l'état est mémorisé) ;
- le nombre de conversations ;
- un **+**, qui crée une conversation directement dans la section.

Son clic droit permet de la renommer, de la déplacer (Monter, Descendre), de l'exporter ou de la supprimer. Supprimer une section ne supprime aucune conversation : elles redeviennent « sans section ».

Les sections sont enregistrées dans `agents/sections.json`, dans le dossier de configuration. L'historique des conversations n'est pas modifié.

**Export.** Plusieurs commandes enregistrent un compte rendu de ce qu'ont fait les agents :

- **Exporter la conversation…** : clic droit sur une conversation, ou puce « Exporter… » de l'en-tête de conversation ;
- **Exporter avec ses conversations enfants…** : clic droit sur une conversation qui a des enfants ;
- l'export d'une section ;
- **Exporter les conversations…** : clic droit sur un projet.

Choisissez ensuite le contenu :

- **Rapport complet** : synthèse (tours, jetons, coût, fichiers touchés), puis pour chaque tour la demande, la réponse, les outils utilisés et leurs échecs, les fichiers modifiés et le récapitulatif ;
- **Réponses seulement** : les demandes et les réponses.

Le format suit l'extension choisie : Markdown (`.md`, `.txt`) ou JSON (`.json`). La réflexion de l'agent n'est pas exportée et les secrets reconnus sont masqués. Voir [ADR 0014](docs/adr/0014-consommation-sections-export.md).

**Préfixe des conversations.** Dans Affichage › Paramètres des agents, le champ **Préfixe des conversations** ajoute automatiquement un préfixe au titre de chaque nouvelle conversation, au premier message (ex. `[{projet}]` donne « [Boutique] Corriger le build »). Variables : `{projet}`, `{section}`, `{agent}`, `{date}`, `{jour}`, `{semaine}`, `{heure}` ; un aperçu s'affiche pendant la saisie. Clic droit sur un projet › **Préfixe des conversations…** : préfixe propre au projet, aucun préfixe, ou retour au réglage général. Les conversations existantes ne sont jamais renommées.

**Récapitulatif des développements.** Affichage › **Récapitulatif des développements…** (Ctrl+Maj+R), ou clic droit sur un projet pour ce seul projet, résume ce qui a été fait avec les agents sur une **journée** ou une **semaine** : en bref (demandes, demandes à reprendre, temps des agents, fichiers, jetons), tableau jour par jour pour la semaine, puis par projet et par conversation chaque demande avec son heure, le début de la réponse, l'échec (✗) ou l'interruption (⏸), et les fichiers touchés. ◀ ▶ (Alt+← / Alt+→) changent de période ; **Copier** place le Markdown dans le presse-papiers, **Enregistrer…** l'écrit en `.md` ou `.txt`. Il se fonde sur l'historique local (secrets masqués). Voir [ADR 0021](docs/adr/0021-prefixe-et-recapitulatif-des-developpements.md).

## Consommation des agents

La **jauge ronde** du rail de gauche, sous la cloche d'activité, affiche un pourcentage. Celui-ci mesure, par ordre de priorité :

1. la limite d'usage annoncée par Claude Code (fenêtre de 5 heures, hebdomadaire…) ;
2. sinon votre budget personnel de jetons sur 5 heures ;
3. sinon le remplissage du contexte de la conversation affichée.

Elle passe en couleur d'avertissement à partir de 80 %.

Un clic ouvre le panneau de détail :

- les limites, avec leur réinitialisation et une estimation au rythme actuel ;
- la conversation affichée (jetons, coût, contexte) ;
- les jetons des 5 dernières heures, du jour, des 7 jours et de tout l'historique ;
- les conversations qui consomment le plus (un clic ouvre la conversation) ;
- la consommation par projet, par agent et par jour ;
- le champ du budget personnel : saisissez par exemple « 5 M » ou « 500k ». Il est enregistré en nombre de jetons sous `UsageTokenBudget` dans `settings.json`.

Les statistiques se fondent sur l'historique local de Cubane : l'usage fait hors de Cubane n'est pas compté. Les coûts sont des équivalents API. Claude Code ne donne la part consommée d'une limite qu'à son approche ; Codex n'annonce aucune limite. Les dernières limites connues sont conservées dans `agents/usage-limits.json`.

## Activité des agents

Quand un agent délègue à des **sous-agents**, tient une **liste de tâches** ou lance des **commandes en arrière-plan**, Cubane l'affiche à deux endroits :

- **dans la conversation**, un volet replié au-dessus de la saisie (« 1 sous-agent en cours sur 2 · 2/5 tâches · … ») ; il se déplie pour montrer chaque élément, son état, sa durée et la dernière action d'un sous-agent ;
- **dans les notifications en haut à gauche** (cloche, Ctrl+Maj+Y ou menu Affichage > Activité des agents), qui ouvrent un menu déroulant regroupant les activités des conversations chargées, tous projets confondus. Le compteur indique les agents en cours. Chaque carte affiche ses sous-agents, tâches et commandes ; cliquer dessus ferme le menu et ouvre directement la conversation.

Dans le volet d'activité du tour, les outils lancés par un sous-agent apparaissent sous la forme « ↳ Sous-agent · … ». La fin d'un travail lancé en arrière-plan n'est pas suivie au-delà du tour (« fin non suivie »). Voir [ADR 0012](docs/adr/0012-suivi-des-travaux-des-agents.md).

## Limites connues

- **Sécurité** : protections contre les injections dans les commandes détectées, les protocoles externes de l'aperçu, les chemins de pièces jointes et les messages LSP surdimensionnés ; voir [ADR 0030](docs/adr/0030-durcissement-securite.md). Le terminal externe Windows utilise PowerShell sans profil ; les batchs refusent les caractères interprétables par `cmd`. L'ouverture externe depuis l'aperçu est limitée à HTTP/HTTPS. Les commandes et outils de développement exécutent toujours du code avec vos droits : ces protections ne constituent pas une sandbox.

- **Interface Linux native non testée** : compilation et tests Core vérifiés sous WSL ; validation graphique Linux à faire (critère du §5).
- **Terminal simplifié** : pas de pseudo-terminal, donc pas de programmes plein écran (vim, top…), d'invite interactive ni de couleurs. Sous Windows, le shell par défaut est PowerShell (`pwsh` si présent), lancé via `cmd /c chcp 65001` pour que les accents passent correctement. Shell configurable avec `TerminalShell` / `TerminalArguments` dans `settings.json`.
- La suppression est définitive (pas de corbeille) ; la confirmation l'indique.
- Interface en français uniquement pour l'instant ; l'internationalisation (fr/en) reste à faire.
- **Catalogue des CLI** : installation et mises à jour seulement par npm, uv ou pipx, et seulement les méthodes validées. Elles ont été validées sous Linux (WSL Ubuntu 24.04) pour 11 méthodes sur 13 (Cline et Mistral Vibe non validés), pas sous Windows natif. Claude Code, Codex et Gemini proposent désormais leur méthode npm documentée sous Windows, avec mention explicite de l’absence de validation complète dans Cubane. Les installateurs natifs, Homebrew et les scripts distants passent par la documentation officielle. Cubane ne sait pas quand la commande se termine dans le terminal externe : cliquez sur « Vérifier le résultat ». Une installation dans WSL n'est pas vue depuis Windows. Onglet non vérifié à l'écran (ADR 0010).
- **Validation des méthodes** : `wsl -d Ubuntu-24.04 -- bash tools/wsl-validate-cli.sh [outil:méthode,…]` installe pour l'utilisateur, sans sudo, Node.js, uv, pipx et les CLI concernées dans le profil WSL, puis rejoue installation → détection → recherche → mise à jour → nouvelle détection.
- **Agents** : seul Claude Code est intégré. Cubane ne répond pas encore aux demandes d'autorisation pendant un tour : les actions qui en exigent une sont refusées puis listées. Le bouton de connexion (terminal externe) et le fonctionnement sous Linux n'ont pas encore été vérifiés (voir l'ADR 0002). Codex est intégré (vérifié avec la CLI 0.172 : options, connexion et catalogue de modèles ; pas encore de tour réel exécuté depuis Cubane). Gemini est détecté mais pas intégré.
- **Décoration des fenêtres** : vérifiée sous Windows 11 seulement. Sous Linux, si la plateforme ne permet pas d'étendre la zone cliente, Cubane retire la décoration système et gère lui-même déplacement et redimensionnement (non vérifié).
- **Travail simultané** : Cubane signale les modifications concurrentes mais ne les empêche pas (pas encore d'espaces de travail isolés type worktree). Le relevé des fichiers modifiés se fonde sur la taille et la date, ignore les dossiers lourds (`.git`, `node_modules`, `bin`, `obj`…) et est plafonné à 50 000 fichiers. L'éditeur reste à un dossier par fenêtre.
- **Commandes de projet** : fermer Cubane arrête sans confirmation les commandes en cours (serveurs de développement…), alors que Cubane demande confirmation pour les agents et les émulateurs.
- **Services de langage** : vérifiés seulement avec un serveur factice ; aucun serveur réel (csharp-ls, pyright…) n'a encore été essayé. Le texte complet est envoyé à chaque modification. Un serveur qui plante n'est pas relancé automatiquement : utilisez « Redémarrer les serveurs de langage ». Le débogage DAP est disponible avec un adaptateur configuré ; Python/debugpy a été vérifié sous Windows.
- **Réglages** : `LanguageServers` et `AndroidSdkPath` se modifient seulement dans `settings.json`.
- **Aperçu web** : pas de rechargement automatique à l'enregistrement du fichier (bouton Recharger ou F5). Quand l'aperçu est ouvert, l'arbre d'accessibilité (UI Automation) de la fenêtre répète le contenu de la page, ce qui rend les lecteurs d'écran et les outils d'automatisation très lents. C'est une limite du contrôle `NativeWebView`.
- **Android** : l'émulateur s'affiche dans sa propre fenêtre, pas dans Cubane. La vue Appareils ne déploie pas encore d'application : passez par une commande Gradle (`installDebug`).
- Pas de glisser-déposer dans l'explorateur (commande « Déplacer vers… » à la place).

## Structure

```
src/Cubane.Core/        Logique sans interface : fichiers texte, opérations disque, recherche, préférences, catalogue des thèmes (Appearance/), terminal, agents et catalogue des CLI (Agents/, Agents/Catalog/), commandes de projet et adresses d'aperçu (Projects/), émulateurs Android (Devices/), client LSP (Lsp/), versions SemVer (Versioning/)
src/Cubane.App/         Application Avalonia : vues, view models, dialogues, icônes de fichiers (Assets/FileIcons/)
tests/Cubane.Core.Tests Tests unitaires (xUnit)
docs/adr/               Décisions d'architecture
```

## Composants tiers

- Icônes de fichiers et de dossiers : [Material Icon Theme](https://github.com/material-extensions/vscode-material-icon-theme) 5.40.0, licence MIT (`src/Cubane.App/Assets/FileIcons/LICENSE`). Les logos de langages et d'outils restent des marques de leurs propriétaires. Voir l'ADR 0015.
- Affichage des SVG : [Svg.Controls.Skia.Avalonia](https://github.com/wieslawsoltes/Svg.Skia), licence MIT.
