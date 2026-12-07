# ADR 0004 — Thèmes visuels : catalogue dans Cubane.Core, ressources appliquées à chaud

- **Statut** : proposée (implémentée, vérifiée sous Windows ; Linux non vérifié)
- **Date** : 26 novembre 2026

## Contexte

Cubane n'avait que deux palettes (sombre et clair) définies dans `CubaneStyles.axaml`, plus « Suivre le système », et beaucoup de contrôles gardaient les couleurs et arrondis Fluent par défaut ou des valeurs codées en dur. On veut plusieurs thèmes soignés (palettes « dans l'esprit » d'outils connus, sans reprendre ni marque ni logo), un changement sans redémarrage et la compatibilité avec la préférence existante `Theme` de `settings.json`.

## Décision

1. **Un thème = données** (`Cubane.Core/Appearance/ThemeCatalog.cs`) : identifiant persistant, nom, description de l'inspiration, variante de base Fluent (`Dark`/`Light`), palette (éditeur, panneaux, barre d'activité, barre d'état, champs, menus, bordures, sélection, accent et texte sur l'accent, texte, texte atténué, icônes, avertissement, erreur) et formes (rayons des contrôles, menus, lignes, bulles ; épaisseur des bordures). Le catalogue, la normalisation des valeurs de `settings.json` et le calcul de contraste WCAG sont testés dans `Cubane.Core.Tests` (chaque thème doit offrir un contraste AA pour le texte).
2. **Compatibilité** : les identifiants `Dark`, `Light` et `System` gardent leur sens (Cubane sombre, Cubane clair, suivre le système). Une valeur inconnue ou mal orthographiée est ramenée au thème par défaut ; la casse est ignorée. Pas de changement de `SchemaVersion`.
3. **Application à chaud** (`Cubane.App/Services/ThemeManager.cs`) : on construit un `ResourceDictionary` (brosses `Cubane*Brush`, `Cubane*CornerRadius`, `CubaneBorderThickness`, et surcharge d'une sélection de ressources Fluent : accent, `ControlCornerRadius`, `OverlayCornerRadius`, boutons, champs, listes déroulantes, menus, info-bulles, listes, onglets, expandeurs, cases à cocher) placé dans `Application.Resources.MergedDictionaries`, puis on règle `RequestedThemeVariant`. Les ressources d'application sont consultées avant les styles : elles l'emportent sur `CubaneStyles.axaml` (qui garde des valeurs par défaut pour le concepteur) et sur Fluent. Tous les usages sont des `DynamicResource`, donc le changement est immédiat. « Suivre le système » écoute `PlatformSettings.ColorValuesChanged`.
4. **Coloration de l'éditeur** : elle suit la variante claire/sombre (Dark+ / Light+ de TextMate), le fond reste celui du thème.

## Alternatives écartées

- **Variantes de thème personnalisées Avalonia (`new ThemeVariant("Argile", Dark)`) avec un `ThemeDictionary` par thème en XAML** : élégant mais les palettes seraient dupliquées en XAML, non testables dans `Cubane.Core`, et chaque nouveau thème demanderait des clés `x:Static`.
- **Modifier `FluentTheme.Palettes` à l'exécution** : ne couvre pas les brosses propres à Cubane ni les arrondis, et sa prise en compte à chaud n'est pas garantie.
- **Fichiers de thèmes utilisateur (JSON)** : possible plus tard, le format `ThemeDefinition` s'y prête ; reporté jusqu'au système d'extensions.

## Évolution du 27 novembre 2026 — langage visuel inspiré de shadcn/ui

À la demande de l'utilisateur, les palettes Cubane sombre et clair deviennent neutres (zinc, blanc et noir), avec un accent principal contrasté. Les identifiants persistants et le suivi du système sont conservés ; Graphite, Porcelaine, Argile et Parchemin conservent leurs palettes. Les ressources par défaut du concepteur suivent les nouvelles palettes.

Cette inspiration est adaptée aux contrôles Avalonia existants, sans ajouter de bibliothèque web. Les styles partagés harmonisent espacement, arrondis, focus clavier et séparateurs. La conversation conserve sa position centrale (ADR 0006), avec un accueil en cartes, des icônes vectorielles et des commandes de saisie qui passent à la ligne. Les suggestions restent des préparations de brouillon. La saisie garde un bouton d'envoi accessible à droite et un rappel du raccourci ; un contour signale le focus dans son champ. L'historique et les actions de session peuvent également passer à la ligne.

Les colonnes latérales sont plafonnées selon la largeur disponible, pour que le panneau de code ne fasse pas disparaître la conversation lorsque la fenêtre rétrécit. Les largeurs demandées restent disponibles lorsque la fenêtre s'agrandit.

Validation : compilation sans erreur ni avertissement et 427 tests réussis et un test ignoré, dont les contrastes du catalogue, via le bureau Windows invisible. Rendus Avalonia inspectés en clair et sombre à 1280 et 900 pixels de large, avec configuration temporaire. La distribution WSL configurée est absente de cet environnement ; la validation Linux et les parcours interactifs complets restent à effectuer.

## Évolution du 4 décembre 2026 — Aurore, verre de nuit

Ajout du thème `Aurora`, affiché « Aurore — Verre », dans le catalogue et les choix existants. La préférence courante n'est pas modifiée par la livraison. Palette bleu nuit, accent cyan, textes clairs et couleurs d’état contrastées ; contrôles arrondis, bulles et saisie satinées.

Les palettes Core restent opaques et soumises aux tests de contraste du catalogue. `ThemeManager` compose les brosses de présentation : dégradés translucides pour les panneaux et cartes, contours irisés, ombre sur la saisie et menus opaques dégradés. Les ressources de composition sont réinitialisées lors de chaque changement de thème ; les autres thèmes gardent leurs surfaces et leurs dimensions. Les fenêtres secondaires utilisent les ressources Fluent communes ; celles au fond explicitement défini gardent le fond opaque de la palette.

`GlassBackdrop` dessine trois halos radiaux statiques derrière le contenu principal. Cette simulation de verre dépoli n'utilise ni flou du bureau ni API Windows, ne lit aucun contenu extérieur à l'application et ne déclenche aucune animation permanente. Le code garde le fond opaque de la palette et sa coloration existante ; les menus restent opaques pour éviter la superposition de textes. Les composants natifs de prévisualisation web conservent leur propre rendu.

Validation : compilation et tests Core sous WSL ; `tools/GlassSmoke` sur bureau Windows invisible avec configuration temporaire, changements de tous les thèmes, accueil, conversation Markdown, code, largeurs 1440/640 et retour au thème clair. Captures dans `artifacts/glass-*.png`. Validation graphique Linux native encore à effectuer.

## Limites initiales

- Seules les ressources Fluent listées dans `ThemeManager` sont surchargées ; un contrôle Fluent non couvert garde la palette Fluent claire ou sombre de base (cohérente mais neutre).
- La coloration syntaxique ne suit que la variante claire/sombre, pas la teinte propre à chaque thème.
- Les noms et palettes « dans l'esprit de » ne reprennent ni logo ni nom de marque.
