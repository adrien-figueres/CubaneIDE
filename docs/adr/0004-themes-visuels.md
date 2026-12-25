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


## Évolution du 9 décembre 2026 — Lumière et conversations

À la demande de l’utilisateur, Cubane clair, Porcelaine et Parchemin deviennent moins lumineux : gris chaud, gris perle et papier beige, avec surfaces de saisie légèrement plus claires sans blanc pur. Les textes secondaires, avertissements et erreurs sont foncés pour garder les contrastes du catalogue (AA pour les textes). Les identifiants et préférences sont conservés, ainsi que le suivi de la variante système.

Aurore garde son identifiant Aurora et son nom. Sa nouvelle palette est un verre fumé aux reflets jade et ambrés : surfaces mates stables, menus opaques, contours fins, rayons modérés, ombre légère. Les dégradés diagonaux appliqués à chaque panneau sont supprimés. Le décor utilise trois lumières radiales asymétriques à plusieurs paliers et à faible opacité ; il reste statique et sans capture du bureau. Le fond de code reste opaque.

Le fil utilise un texte courant de 15 pixels et un interligne de 24 pixels, une largeur de lecture limitée à 780 pixels, des bulles plus confortables et des séparations plus généreuses. Les titres de navigation peuvent occuper deux lignes ; leurs métadonnées n’affichent plus systématiquement le fournisseur. Les erreurs de connexion et d’installation restent explicites ; aucun bandeau « Non vérifié » n’est affiché avant détection.

Validation : tests de contraste de toutes les palettes et tests Core complets (1 013 réussis, 1 ignoré). Scénario de navigation et captures à 1440/900/640 en sombre, clair, Porcelaine, Parchemin, Argile et Aurore ; contrôles normal/survol/pression/désactivé et changement de thèmes. Captures inspectées sur bureau Windows invisible avec profil temporaire. Linux graphique non vérifié.


## Évolution du 10 décembre 2026 — Fond de conversation à mouvement lent

ConversationBackdrop dessine deux lumières radiales à faible opacité et deux contours discrets aux bords du panneau, dans les couleurs du thème. Le dessin ne contient ni média externe, ni flou d’arrière-plan, ni particules. Un déplacement de 18 × 12 pixels sur 90 secondes est confié au compositeur, sans minuteur ni redessin explicite sur le thread UI à chaque image. La composition conserve un coût GPU et de mémoire ; aucune mesure de consommation nulle ou gain chiffré n’est revendiquée.

Le mouvement est arrêté pour la conversation masquée (Documents, outils, code agrandi), la fenêtre inactive/minimisée et à la suppression du contrôle. La préférence persistante ConversationBackgroundAnimationEnabled, activée par défaut, est modifiable dans Affichage ; sa désactivation garde le décor fixe. Sous Windows, SPI_GETCLIENTAREAANIMATION est consulté pour respecter la réduction des animations ; sous Linux, le réglage de Cubane et GTK_ENABLE_ANIMATIONS=0 permettent un mode fixe. L’API Windows est gardée par OperatingSystem.IsWindows(). Le comportement natif Linux n’a pas été inspecté.

Révision du 10 décembre : cycle porté à 28 secondes, déplacement plus ample et variation douce d’opacité par le compositeur. Les lumières périphériques et les arcs sont renforcés en conservant le même nombre de primitives et le centre lisible, sans minuteur de dessin UI. Les règles de suspension et de réduction des animations restent inchangées.

Une brosse de séparation plus contrastée, dérivée des couleurs de texte et de panneau, distingue les titres de projet et les panneaux Documents. Les sections ont un trait inférieur plus marqué ; les sous-sections gardent une indentation et un repère vertical. Le tri et le défilement stables ne changent pas. Validation : build, 1 015 tests Core réussis/1 ignoré, scénarios de navigation et de documents, persistance du mode fixe et suspension hors conversation ; captures inspectées sur bureau invisible.

## Évolution du 15 décembre 2026

Les palettes Cubane sombre et clair passent au bleu nuit avec accent menthe et au blanc bleuté avec accent pétrole. Identifiants et préférences sont conservés. Le décor vectoriel suit le pointeur par translation amortie, suspendue avec le mouvement de fond. La barre de titre regroupe les menus sous une entrée commune pour loger les commandes de navigation, avec libellés sur les grandes fenêtres.

## Évolution du 20 décembre 2026

Pour adoucir les deux thèmes Cubane, les palettes existantes associent prune et abricot en sombre, crème et terre cuite en clair. Le dessin du cube reprend les couleurs du thème actif. Les collines de ces deux palettes sont dessinées par le contrôle de fond existant uniquement à l’accueil, lorsque la hauteur le permet. Elles suivent les mêmes règles de suspension et de réduction du mouvement. Le fil conserve un fond discret pour la lecture. Les autres palettes conservent leurs couleurs et leurs courbes.

## Évolution du 23 décembre 2026 — Fêtes de fin d’année

Chaque année du 20 décembre au 1ᵉʳ janvier inclus, `HolidayTheme.Resolve` renvoie `Holidays` sans remplacer `Theme`, y compris pour le suivi du système. La fenêtre réévalue le choix à l’ouverture, à la réactivation et à minuit local. Le menu affiche l’année civile courante même quand la palette reste inchangée le 1ᵉʳ janvier.

Un choix différent pendant les fêtes enregistre dans `SkippedHolidaySeason` l’année du mois de décembre qui ouvre la saison. Ainsi le choix manuel reste actif le 1ᵉʳ janvier et l’automatisme reprend en décembre suivant. Resélectionner le thème de fêtes réactive le calendrier en préservant le dernier choix. En dehors de cette période, la sélection est permanente. L’ancien réglage `AutomaticHolidayTheme2026` désactivé suspend uniquement la saison de décembre 2026.

Si une ancienne configuration contient seulement `Holidays2026` sans indicateur de calendrier, la palette précédente est inconnue. La migration retient alors le thème sombre par défaut. La préférence de mouvement reste indépendante.

Le bonnet de la mascotte suit le changement de thème à chaud. Le paysage et les feux d’artifice se limitent à l’accueil lorsque la place le permet. Le cadre commun du fil et des documents dessine son contour après le contenu, avec le même rayon que le masque et sans intercepter les clics. L’en-tête et le décor ne recouvrent plus les angles.

`ConversationBackdrop` crée deux plans de neige à la première sélection du thème. Le compositeur déplace chaque motif répétitif en boucle. Les flocons restent derrière les commandes et leur opacité diminue dans le fil. Le mouvement suit le réglage existant, la visibilité de la conversation et l’activité de la fenêtre. Aucune minuterie supplémentaire n’est nécessaire.

Le scénario `powershell -NoProfile -ExecutionPolicy Bypass -File tools\Invoke-HiddenDesktop.ps1 dotnet run --project tools/WorkboardSmoke holidays` teste le menu, la suspension, la reprise et la persistance avec une configuration temporaire. Il enregistre les captures Windows dans `artifacts/fetes-2026-*.png`.
