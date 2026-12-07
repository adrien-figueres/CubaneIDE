# ADR 0005 — Développement et aperçu : commandes de projet, aperçu web, émulateurs, services de langage

- **Statut** : acceptée (implémentée et vérifiée sous Windows le 26 novembre 2026 ; Linux non vérifié). Numérotée 0004 dans un premier temps, renumérotée 0005 car l'ADR des thèmes porte déjà le numéro 0004.
- **Date** : 26 novembre 2026
- **Contexte du cahier des charges** : §3.1 (complétion, diagnostics, navigation, formatage via LSP ; commandes de compilation et de test par projet), §3.2 (aperçu web, émulateurs, prérequis visibles), §5 étape 4

## Décision

### 1. Commandes de projet
- **Détection** (indicative, jamais exécutée sans clic) dans le dossier ouvert : `package.json` (scripts, avec npm, yarn ou pnpm selon le fichier de verrouillage), solution ou projet .NET (`build`, `test`, `run`), Gradle (wrapper `gradlew` en priorité : `assembleDebug`, `installDebug`, `test`), Cargo, Go, `Makefile` (cibles simples), Python (`pytest` si configuré), CMake.
- **Commandes du projet** : fichier versionnable `.cubane/commands.json` (schéma 1 : nom, ligne de commande, dossier relatif, groupe build/test/run/autre). Cubane le crée seulement à la demande, sans jamais écraser un fichier existant. Les commandes du fichier passent avant les commandes détectées.
- **Exécution** : un processus par commande via le shell du système (`cmd /D /S /C` sous Windows, `/bin/sh -c` ailleurs), sortie en flux dans le panneau « Sortie », code de sortie et durée affichés, bouton Arrêter (arbre de processus). Plusieurs commandes peuvent tourner en même temps. Les adresses `http://localhost:port` (et `127.0.0.1`) repérées dans la sortie sont proposées dans l'aperçu web.

### Évolution du 04/12/2026 — Consultation des scripts

La palette « Commandes du projet » présente aussi un catalogue distinct des fichiers `.ps1`, `.bat` et `.sh`. Cliquer ouvre le fichier dans l’éditeur ; cette demande porte sur la consultation et n’ajoute pas d’exécution. Le catalogue est construit dans `Cubane.Core`, sans shell ni dépendance d’interface, à partir du projet et de ses sous-dossiers. Les scripts des agents et ceux de l’utilisateur sont affichés ensemble : le disque ne fournit pas de preuve fiable d’auteur. Les chemins relatifs distinguent les noms identiques.

Le catalogue se recharge à l’ouverture de la vue et par son bouton Actualiser, sans surveillance permanente. Il reste séparé des commandes configurables : personnaliser les commandes n’enregistre pas les scripts dans `commands.json`. Les liens, dossiers exclus de la recherche et `dist` sont ignorés ; parcours limité à 50 000 entrées, 500 scripts et 32 niveaux. Un avertissement signale une limite ou un accès impossible. Le contenu n’est lu que par le parcours d’ouverture habituel de l’éditeur.

### 2. Aperçu web intégré
- Contrôle **`Avalonia.Controls.WebView`** (paquet officiel Avalonia, licence MIT, 12.1.2) : moteur du système, **WebView2** (Edge) sous Windows, **WebKitGTK** sous Linux (paquet `libwebkit2gtk-4.1` requis). Pas de navigateur embarqué à distribuer.
- Panneau à droite de l'éditeur : adresse, précédent/suivant, recharger, ouvrir dans le navigateur. Ouverture depuis une adresse détectée, une adresse saisie ou le fichier HTML actif (`file://`).
- Si le moteur manque, l'erreur est affichée avec le prérequis et l'ouverture dans le navigateur externe reste possible.

### 3. Émulateurs Android (première intégration)
- SDK localisé par : réglage `AndroidSdkPath`, puis `ANDROID_HOME`, `ANDROID_SDK_ROOT`, puis l'emplacement par défaut d'Android Studio (`%LOCALAPPDATA%\Android\Sdk`, `~/Android/Sdk`).
- AVD listés par `emulator -list-avds`, appareils en cours par `adb devices -l` ; lancement `emulator -avd NOM` (option « sans enregistrer l'état » : `-no-snapshot-save`), arrêt `adb -s SERIE emu kill`.
- **Affichage dans une fenêtre externe** (celle de l'émulateur) : l'incrustation d'une fenêtre native n'est pas portable ; c'est la solution prévue par le §3.2 quand l'embarquement n'est pas disponible. Prérequis manquants (SDK, `emulator`, `adb`, aucun AVD) affichés avec la marche à suivre.

### 4. Services de langage (client LSP)
- Client **Language Server Protocol** dans `Cubane.Core` (JSON-RPC sur l'entrée/sortie standard, en-têtes `Content-Length`), indépendant de l'interface et testé avec un serveur factice.
- Un serveur par langage et par dossier de projet, démarré à l'ouverture du premier fichier concerné. Serveurs connus par défaut (à installer par l'utilisateur, aucun n'est fourni) : C# `csharp-ls`, TypeScript/JavaScript `typescript-language-server --stdio`, Python `pyright-langserver --stdio` ou `pylsp`, Rust `rust-analyzer`, Go `gopls`, C/C++ `clangd`. Réglage `LanguageServers` pour changer ou ajouter une commande.
- Fonctions : diagnostics (soulignés et panneau « Problèmes »), complétion (Ctrl+Espace et après `.`), aller à la définition (F12), mise en forme du document (Maj+Alt+F), info-bulle au survol si le serveur la propose. Synchronisation du texte complète (`TextDocumentSyncKind.Full`) : simple et robuste ; l'incrémental est une optimisation ultérieure.
- Serveur absent : indication dans la barre d'état avec la commande attendue ; l'éditeur fonctionne normalement. Le débogage (DAP) était reporté à cette étape ; il est ajouté le 02/12/2026 par [ADR 0025](0025-outils-developpement.md), avec la navigation avancée et Git local.

## Mise en œuvre et écarts avec la proposition

Ce qui a été réellement livré diffère sur ces points :

- **Arrêt des commandes** : sous Windows, l'arbre de processus est arrêté par `taskkill /T /F`. `Process.Kill(entireProcessTree)` laissait survivre le serveur lancé par npm.
- **Adresses de l'aperçu** : la normalisation de l'adresse saisie est dans `Cubane.Core` (`Projects/PreviewAddress.cs`, testée). Seuls `http`, `https` et `file` sont acceptés. Une adresse sans schéma devient `http://` si elle est locale, `https://` sinon. Le message « Le serveur local est-il lancé ? » n'apparaît que pour une adresse locale.
- **Rechargement de l'aperçu** : il n'est pas automatique à l'enregistrement du fichier HTML. On recharge avec le bouton ou F5 dans le volet.
- **Adresse détectée** : elle est proposée dans la barre d'état (« Aperçu : http://… »), puis retirée quand la commande qui l'a produite s'arrête.
- **Émulateurs à la fermeture** : si un émulateur lancé depuis Cubane tourne encore, Cubane demande « Arrêter l'émulateur », « Les laisser ouverts » ou « Annuler ». Les émulateurs lancés hors de Cubane ne sont pas concernés.
- **Actualisation Android** : la vue interroge `adb` toutes les 3 s tant qu'un émulateur démarre (4 min au plus).
- **Serveurs de langage** : ils sont arrêtés à l'ouverture ou à la fermeture d'un dossier. Les problèmes de l'ancien dossier sont effacés. Un serveur qui plante n'est pas relancé automatiquement : on utilise « Redémarrer les serveurs de langage ». Réglage `LanguageServersEnabled` pour tout désactiver ; une chaîne vide dans `LanguageServers` désactive un langage. Java (`jdtls`) et Kotlin (`kotlin-language-server`) s'ajoutent à la liste par défaut.
- **Complétion** : Ctrl+Espace, ou les caractères déclencheurs annoncés par le serveur (pas seulement `.`). L'application des modifications de texte LSP (`LspEditing`) est dans `Cubane.Core` et testée.
- **Vérification** : le client LSP a été vérifié avec un serveur factice (tests unitaires et recette dans l'application). Aucun serveur réel n'a encore été essayé.

## Alternatives écartées pour l'instant
- **CefGlue / Chromium embarqué** : ~150 Mo par plateforme, mises à jour de sécurité à notre charge.
- **WebView2 seul** : exclurait Linux.
- **Incrustation de la fenêtre de l'émulateur** (reparentage Win32/X11) : fragile, non portable, Wayland l'interdit.
- **Analyse syntaxique maison** pour la complétion : hors de portée, les serveurs LSP existent.

## Risques et limites connues
- Le WebView dépend du moteur du système (versions, disponibilité sous Linux).
- Les serveurs LSP varient dans leurs capacités et leur configuration ; seules les fonctions annoncées par le serveur sont proposées.
- Les commandes détectées sont des suggestions : leur exécution reste une action explicite.
- Avec l'aperçu ouvert, l'arbre d'accessibilité (UI Automation) de la fenêtre répète le contenu de la page. Les outils d'accessibilité et d'automatisation deviennent très lents. Cela vient du contrôle `NativeWebView` et n'est pas corrigé.
- Fermer Cubane arrête sans confirmation les commandes de projet en cours, contrairement aux agents et aux émulateurs.
- `LanguageServers` et `AndroidSdkPath` se règlent seulement dans `settings.json` : il n'y a pas encore d'écran de réglages.
