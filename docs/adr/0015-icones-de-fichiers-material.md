# ADR 0015 — Icônes de fichiers et de dossiers (Material Icon Theme)

- **Statut** : acceptée, implémentée. Compilation et tests vérifiés sous Linux (WSL). Rendu des onglets et de l'explorateur vérifié sans affichage (Avalonia Headless, WSL, configuration temporaire, thèmes sombre et clair). Non vérifié sous Windows.
- **Date** : 30 novembre 2026
- **Contexte du cahier des charges** : §8 (« Ne pas introduire de dépendance propriétaire […] sans décision explicite ») ; évolution visuelle de l'ADR 0004.

## Contexte

Les onglets de l'éditeur et les fichiers de l'explorateur avaient reçu des icônes au trait par famille de fichier (code, données, image…). L'utilisateur demande de « vraies » icônes de langages, « avec MaterialUI ou autre ». Entre les logos monochromes de Material Design Icons et les icônes en couleur de l'extension VS Code « Material Icon Theme », il a choisi la seconde.

## Décision

- **Icônes** : celles de `material-icon-theme` 5.40.0 (licence MIT, material-extensions/vscode-material-icon-theme), prises dans le paquet publié sur npm. Ce paquet contient les icônes générées (dossiers ouverts, icônes par défaut) absentes du dépôt GitHub. Seules les 1 186 icônes citées par les correspondances sont copiées dans `src/Cubane.App/Assets/FileIcons/` (environ 880 Ko), avec la licence (`LICENSE`). Aucun SVG ne contient de script ni de lien externe (vérifié à l'import).
- **Correspondances** : le fichier `dist/material-icons.json` du paquet, réduit aux noms de fichiers, extensions, noms de dossiers et variantes claires, est intégré à Cubane.Core (`Files/FileIcons/material-icons.json`). `FileIconTheme` applique les règles de VS Code : nom complet du fichier, puis extension la plus longue (`d.ts` avant `ts`), puis icône par défaut ; dossier selon son nom, ouvert ou fermé ; dossier du projet à la racine de l'explorateur. La casse est ignorée. Avec un thème clair, la variante claire d'une icône est préférée si elle existe ; changer de thème rafraîchit les icônes affichées. Les icônes apparaissent dans les onglets, l'explorateur et les résultats de la recherche de fichiers (Ctrl+P, via le convertisseur `FileIconImages.FileConverter`).
- **Affichage** : paquet NuGet `Svg.Controls.Skia.Avalonia` 12.2.0 (MIT, Wiesław Šoltés, projet Svg.Skia), seule version de cette famille compatible avec Avalonia 12. `FileIconImages` (Cubane.App) charge chaque SVG à la première demande et le garde en cache ; une icône absente ou illisible n'affiche rien au lieu de faire échouer l'interface.
- **Remplacé** : la classification par famille (`FileKinds`) et ses neuf icônes au trait, introduites le même jour, sont supprimées.
- Tests : `FileIconThemeTests` (règles de choix, variantes claires, dossiers, présence de chaque SVG cité et de la licence).

## Alternatives écartées

- **Material Design Icons** (`Material.Icons.Avalonia`) : une seule dépendance et des icônes qui suivent la couleur du thème, mais monochromes ; écartée par l'utilisateur.
- **Toutes les icônes du paquet** (1 256) : les 70 non citées par les correspondances ne seraient jamais affichées.
- **Table d'extensions écrite à la main** : moins complète (1 391 extensions, 2 156 noms de fichiers et 4 674 noms de dossiers dans le thème) et à maintenir.

## Limites

- Mettre à jour les icônes demande de refaire l'import (paquet npm, réduction du JSON, copie des SVG cités) ; le script d'import n'est pas versionné dans le dépôt.
- Les associations propres à VS Code par identifiant de langage ou par réglages utilisateur ne sont pas reprises.
- Les logos de langages et d'outils restent des marques de leurs propriétaires ; la licence MIT couvre les dessins du thème.
