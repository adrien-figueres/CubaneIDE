# ADR 0001 — Pile technique du socle

- **Statut** : proposée (prototype Windows réalisé ; validation Linux à faire)
- **Date** : 26 novembre 2026
- **Contexte du cahier des charges** : §2 (multiplateforme), §5 étape 1 « Socle », §7 (choix de la pile ouvert, « aucun choix WPF seul ne doit exclure Linux »)

## Décision proposée

| Domaine | Choix | Version |
|---|---|---|
| Langage, runtime | C# sur .NET | .NET 10 (LTS) |
| Interface | [Avalonia UI](https://avaloniaui.net/) avec thème Fluent | 12.2 |
| Moteur d'édition | [AvaloniaEdit](https://github.com/AvaloniaUI/AvaloniaEdit) | 12.0 |
| Coloration syntaxique | AvaloniaEdit.TextMate + TextMateSharp (grammaires TextMate) | 12.0 / 2.0 |
| MVVM | CommunityToolkit.Mvvm | 8.4 |
| Tests | xUnit | 2.9 |

Toutes ces dépendances sont open source (licences MIT), sans service distant ni facturation.

## Motivations

- **Linux et Windows de premier ordre** : Avalonia dessine sa propre interface (Skia) et fonctionne sur Windows, Linux (X11, Wayland via XWayland) et macOS, avec une API proche de WPF. C'est la continuité naturelle d'un projet démarré dans un dossier « C# WPF » sans exclure Linux.
- **Éditeur réel dès le socle** : AvaloniaEdit (port d'AvalonEdit) fournit la gestion de grands documents, l'annulation, la recherche/remplacement et un modèle de mise en forme extensible ; TextMate apporte la coloration de nombreux langages sans écrire de grammaires.
- **Modèle de processus** : une application de bureau native unique ; les outils externes (shells, CLI IA, SDK, serveurs de langage) sont des processus enfants. Ce modèle se prête à LSP/DAP (étape 4) et aux CLI d'agents (étape 2).
- **Séparation** : `Cubane.Core` ne dépend d'aucune bibliothèque d'interface et porte la logique testable ; `Cubane.App` contient l'interface.

## Alternatives écartées pour l'instant

- **WPF seul** : Windows uniquement, contraire au §2.
- **Electron / Tauri + Monaco** : écosystème web riche, mais deux langages, empreinte mémoire (Electron) ou WebView variable selon les distributions Linux (Tauri). À reconsidérer si l'intégration d'éditeurs web devient prioritaire.
- **.NET MAUI** : pas de prise en charge officielle de Linux.
- **Uno Platform** : crédible, mais écosystème d'éditeur de code moins mûr qu'AvaloniaEdit.

## Conséquences et risques

- Avalonia 12 est récent : certaines API ont changé par rapport à la v11 (ex. `PlaceholderText`, glisser-déposer). Le glisser-déposer de l'explorateur est remplacé provisoirement par la commande « Déplacer vers… ».
- **Terminal** : le socle pilote le shell par ses flux standard, sans pseudo-terminal. Pas de programmes plein écran ni de couleurs. Un backend ConPTY (Windows) / `forkpty` (Linux) et un émulateur VT sont nécessaires ; à décider (bibliothèque existante ou développement propre).
- **Linux** : le code évite les API propres à Windows et prévoit les chemins XDG, mais **aucun test n'a encore été fait sous Linux**. C'est la prochaine validation requise avant de passer cette ADR en « acceptée ».
- L'embarquement d'émulateurs Android et d'aperçus web (étapes 2 et 4) devra être étudié séparément : Avalonia n'intègre pas de WebView multiplateforme par défaut.
