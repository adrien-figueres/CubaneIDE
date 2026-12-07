# ADR 0007 — Décoration de fenêtre propre à Cubane

- **Statut** : proposée (implémentée, vérifiée sous Windows 11 ; Linux non vérifié)
- **Date** : 27 novembre 2026

## Contexte

Les fenêtres utilisaient la barre de titre et les bordures natives du système, sans lien avec les thèmes de Cubane (ADR 0004). On veut une décoration dessinée par Cubane (icône, nom, titre, boutons réduire / agrandir-restaurer / fermer), sans perdre ce que la barre native apporte : déplacement, double-clic, redimensionnement par les bords, comportement correct une fois agrandie, Aero Snap / Snap Layouts sous Windows. Le code doit rester compatible Windows et Linux.

## Décision

1. **Zone cliente étendue sous la décoration système** (Avalonia 12) plutôt que fenêtre sans décoration : `ExtendClientAreaToDecorationsHint = true` et `WindowDrawnDecorations.TitleBarDecorations = None` (ni titre ni boutons dessinés par Avalonia ou le système). La plateforme conserve bordure, ombre, redimensionnement, ancrage et état agrandi.
2. **Barre de titre = contrôle réutilisable** `Views/CubaneTitleBar` placé en haut du contenu d'une fenêtre ; il active lui-même la décoration (`Views/CubaneWindowChrome`). Rôles de hit-test (`WindowDecorationProperties.ElementRole`) : la barre est `TitleBar` (glisser, double-clic gérés par le système), le contenu de gauche (menu principal) et les boutons réduire/fermer sont `User` (ils reçoivent les clics), le bouton agrandir est `MaximizeButton` (Snap Layouts de Windows 11 au survol).
3. **Fenêtres concernées** : fenêtre principale (le menu principal est intégré à la barre de titre), « Paramètres des agents » et `DialogWindow` (sans bouton réduire ; sans bouton agrandir si la fenêtre n'est pas redimensionnable).
4. **Fenêtre agrandie** : Windows place les bords d'une fenêtre agrandie hors de l'écran ; `Window.Padding` reprend `OffScreenMargin` dans cet état.
5. **Repli** : si, une fois la fenêtre ouverte, la plateforme n'a pas pu étendre la zone cliente (`IsExtendedIntoWindowDecorations` faux), la fenêtre passe sans décoration (`WindowDecorations.None`) et Cubane gère lui-même glisser (`BeginMoveDrag`), double-clic et redimensionnement par les bords (`BeginResizeDrag`).
6. **Logique testable dans `Cubane.Core/Appearance/WindowChrome.cs`** : libellés français des boutons, bascule agrandir/restaurer, zones de redimensionnement (bords et coins élargis) du mode repli, titre affiché (sans le suffixe « — Cubane »). Tests : `tests/Cubane.Core.Tests/WindowChromeTests.cs`.
7. **Couleurs** : ressources du thème (`CubaneRailBrush` pour le fond, `CubaneBorderBrush`, `CubaneHoverBrush`, `CubaneIconActiveBrush`…) en `DynamicResource`, donc changement de thème à chaud ; seul le survol du bouton Fermer garde le rouge conventionnel.

## Alternatives écartées

- **`WindowDecorations.None` partout** : il faudrait redessiner ombre et bordure et réimplémenter le redimensionnement et l'ancrage ; sous Windows on perdrait Snap Layouts. Gardé uniquement comme repli.
- **Thème de décoration Avalonia (`WindowDecorationsTheme`)** : ne couvre que les plateformes où Avalonia dessine la décoration et ne permet pas d'y intégrer le menu principal.
- **Classe de base `CubaneWindow` avec gabarit** : plus intrusive (changement de classe de base et de racine XAML) pour un gain faible face à un contrôle à poser en haut du contenu.

## Évolution visuelle du 27 novembre 2026

La barre de titre commune passe de 34 à 46 pixels : identité plus lisible, menu centré verticalement, commandes de fenêtre compactes et arrondies. Le contrôle accepte un `TrailingContent` interactif, de rôle `User`, avant les commandes de fenêtre. La fenêtre principale y place la recherche de fichiers, la nouvelle session et la bascule du code, avec info-bulles et noms accessibles. Ces actions utilisent les commandes et raccourcis existants ; le titre central se tronque lorsque la place manque.

Les menus déroulants et contextuels partagent des lignes de 34 pixels minimum, des marges intérieures, des arrondis, des séparateurs discrets et des raccourcis atténués. Des icônes au trait repèrent les actions principales. Les palettes restent celles du thème actif. Les rôles natifs de déplacement et d'agrandissement sont conservés, ainsi que le rouge de survol conventionnel du bouton Fermer.

Validation sous Windows : compilation réussie ; 428 tests réussis, un ignoré. Rendus Avalonia inspectés sur un bureau invisible avec configuration temporaire (barre à 640, 900 et 1280 pixels, menus en clair et sombre). Les interactions natives d'ancrage et la validation Linux restent à vérifier après cette évolution.

## Limites de plateforme

- Non vérifié sous Linux (X11/Wayland) : le comportement dépend de la prise en charge de la zone cliente étendue par Avalonia sur la plateforme ; le repli manuel n'a pas été exercé.
- Le menu système (Alt+Espace) et les raccourcis du gestionnaire de fenêtres dépendent de la plateforme.
