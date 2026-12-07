# ADR 0026 — Lisibilité des différences de code

- Statut : acceptée, implémentée.
- Date : 4 décembre 2026.
- Contexte : la comparaison est jugée illisible. Après clarification de la demande d'étape 6, l'utilisateur retient seulement l'amélioration des différences ; les espaces de travail séparés ne font pas partie de cette livraison.

## Présentation

`CodeDiffView` remplace la concaténation numéros/opération/code dans un seul texte. La vue unifiée utilise des colonnes distinctes ; la vue côte à côte aligne, dans chaque bloc, les suppressions à gauche et les ajouts à droite, avec des cases vides pour les lignes sans correspondance. Cet alignement par ordre de ligne n'est pas une analyse sémantique du code. Un seul défilement vertical garde les deux côtés alignés. Les lignes longues restent intactes avec défilement horizontal commun.

Police monospace choisie explicitement par plateforme (Consolas sous Windows, DejaVu Sans Mono ailleurs), 14 points par défaut, réglable entre 11 et 22. Le texte garde le contraste du thème ; les fonds et signes/colonnes indiquent les opérations. Les numéros restent indépendants de l'indentation ; les tabulations sont représentées par quatre espaces pour l'affichage seulement. L'absence de saut final reste indiquée. Les états sources ne sont jamais modifiés par ces transformations d'affichage.

Les flèches parcourent les blocs avec compteur. Le contexte est réduit à trois lignes autour des changements, avec indication des zones masquées, ou affiché intégralement sur demande. Les listes sont virtualisées. Entrée et double-clic conservent la navigation existante ; en côte à côte, une paire cible sa ligne après lorsqu'elle existe. Les protections contre un fichier changé depuis le tour, un tampon non enregistré ou un fichier supprimé restent en place.

## Disposition et réutilisation

Dans Modifications, au-delà de 980 pixels, les fichiers occupent une colonne de 230 pixels à gauche. En dessous ils passent au-dessus de la comparaison. Les métadonnées et les actions Conserver/restaurer sont repliables. Les états complets Avant et Après restent accessibles, même si la comparaison est indisponible. Aucune capture ancienne manquante n'est reconstruite.

Le composant est partagé avec les confirmations de restauration, les prévisualisations de corrections/renommages LSP et la vue Git. `UnifiedDiff` dans Core convertit les patches Git unifiés en lignes numérotées, reconnaît les en-têtes de blocs, les fichiers non suivis et le marqueur de saut final même traduit. Les métadonnées, différences binaires et patches combinés non pris en charge restent textuels et sans numéros inventés. Le compteur indique alors « Aucun bloc +/− », sans prétendre que le fichier est inchangé. Le contexte Git reste celui fourni par Git ; l'option de contexte ne recharge pas le fichier complet.

Les confirmations et contrôles d'écriture des ADR 0022 et 0025 sont conservés. Le composant reste en lecture seule ; son mode et sa taille de police sont locaux à chaque vue.

## Validation

### Révision du 4 décembre 2026 — Arborescence et repères de lecture

À la demande de l'utilisateur, la liste plate de Modifications devient une arborescence des chemins du relevé, sans lecture supplémentaire du disque. Dossiers dépliables avec compteurs, icônes de fichiers et états explicites ; recherche par nom/chemin et filtre Tous / Modifiés / Créés / Supprimés. La recherche conserve les ancêtres des résultats et la sélection lorsqu'elle reste visible. Une recherche vide ou la sélection d'un dossier efface la comparaison précédente et désactive les actions sur le fichier.

La colonne des fichiers mesure initialement 300 pixels et se redimensionne avec un séparateur. Sous 980 pixels, recherche et filtre partagent une rangée au-dessus de l'arbre. Le fichier actif dispose d'un titre, de ses compteurs et d'un chemin distinct. Les en-têtes Avant/Après utilisent les colonnes réelles, les numéros sont alignés à droite sur une gouttière dédiée et les deux côtés affichent les signes +/−. Le code est sélectionnable à la souris ; le clic conserve la sélection de ligne utilisée par la navigation. Les actions de restauration restent repliées et gardent leurs confirmations.

La présentation du code est partagée avec Git, les prévisualisations LSP et les restaurations. L'arborescence de cette révision concerne la fenêtre Modifications des tours d'agents. `ChangeFileTreeTests` couvre regroupement, homonymes, compteurs, filtres combinés, conservation des ancêtres et chemins Windows. La recette `ChangesSmoke` couvre aussi les filtres vides, la sélection d'un dossier, la navigation et les gardes existantes ; les captures en clair/sombre et 1280/640 sont inspectées après cette révision.

Validation de cette révision : compilation WSL sans avertissement ni erreur ; 990 tests Core réussis et un ignoré sous WSL et Windows. `ChangesSmoke` valide aussi les restaurations et leurs annulations. `DeveloperToolsSmoke --comparison-only` valide Git et les prévisualisations LSP sans imposer debugpy ; le parcours DAP n'a pas été rejoué pour cette modification visuelle. Les recettes Windows s'exécutent sur bureau invisible avec configuration et projet temporaires.

Compilation WSL sans avertissement ni erreur. Suite Core : 900 tests réussis, 1 ignoré sous WSL et Windows sur bureau invisible. Les tests ajoutés couvrent positions sur plusieurs blocs, distinction entre en-têtes et contenu commençant par +/−, marqueurs de saut final traduits, non-suivis, binaire, diff vide et en-têtes invalides/combinés.

`tools/ChangesSmoke` vérifie les accès depuis le fil, la navigation et ses gardes, créations/suppressions, les deux modes, le contexte complet, le zoom, le passage au deuxième bloc, les positions Git, lignes longues/tabulations et les parcours de restauration/annulation/conservation. La recette attend désormais la fin de la décision Conserver dans l'interface avant de relire son fichier, pour éviter une course Windows dans le programme de recette. Captures inspectées en clair/sombre et largeurs 1280/640 : `artifacts/diff-review-*.png`, ainsi que les vues de comparaison/restauration existantes. `tools/DeveloperToolsSmoke` valide aussi Git réel et les prévisualisations LSP multi-fichiers (application, annulation, Undo, conflit) avec le composant partagé. Les tests utilisent des projets et configurations temporaires ; aucune préférence utilisateur réelle n'est modifiée. L'affichage Linux natif reste non vérifié.
