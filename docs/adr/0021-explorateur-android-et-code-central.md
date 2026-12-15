# ADR 0021 — Explorateur Android et code au centre

- **Statut** : acceptée, implémentée
- **Date** : 1er décembre 2026

## Contexte

L’utilisateur demande un explorateur proche de la vue Android d’Android Studio et davantage de place pour éditer : code au centre, conversations d’agents à droite. Cette demande remplace l’ordre des panneaux de l’ADR 0006.

## Décision

- L’éditeur utilise la colonne centrale extensible. La conversation est à droite en vue partagée, avec une largeur préférée de 420 px et un maximum de 40 % de l’espace de travail restant après la barre latérale. Sa largeur est mémorisée dans `Window.AgentPanelWidth`. L’ancienne préférence `CodePanelWidth` est conservée sans être utilisée pour dimensionner cette nouvelle disposition.
- Sans code, la conversation occupe tout l’espace. Le mode code agrandi masque temporairement la conversation sans interrompre les agents. Ctrl+E et les commandes de navigation existantes restent disponibles.
- Un sélecteur Android / Projet apparaît pour un projet Android contenant des modules Gradle conventionnels. Android est sélectionné à l’ouverture du dossier. Projet affiche tous les fichiers physiques.
- `AndroidProjectTree` dans Core projette le disque en modules, manifestes, sources Kotlin/Java par source set, packages compacts, ressources et scripts Gradle. Les enfants sont calculés à l’ouverture des nœuds. Les chemins des fichiers restent réels, pour utiliser l’éditeur et les opérations existantes.
- Les groupes logiques (projet, module, manifestes, sources, scripts) interdisent les mutations. Les dossiers physiques et fichiers gardent les opérations existantes avec confirmation pour la suppression. Les packages compacts désignent le dernier dossier réel de la chaîne ; renommage et déplacement utilisent son nom physique.
- Les actualisations conservent les branches ouvertes par identité chemin + type de nœud, car plusieurs groupes peuvent partager le même chemin.

## Limites

La projection n’exécute pas Gradle et ne promet pas une synchronisation avec son modèle. Elle découvre les modules locaux par `src` et un script Gradle ou un manifeste conventionnel, jusqu’à quatre niveaux et 5 000 dossiers inspectés, sans suivre les liens de dossiers ni les répertoires générés usuels. Les source sets sont les sous-dossiers physiques de `src` ; les variantes restent identifiées séparément. Les chemins redéfinis dans Gradle, modules externes, dépendances et ressources fusionnées ne sont pas modélisés. La vue Projet donne accès au reste. Les projets Android .NET restent en vue physique.

## Validation

Tests Core : modules imbriqués et module ouvert directement, sources et tests, compactage aux embranchements et fichiers intermédiaires, manifestes, ressources et scripts, exclusion des sorties générées et cibles physiques. Contrôle Avalonia sur bureau Windows invisible avec préférences temporaires : ordre et proportions des colonnes à 1440, 1280, 760 et 640 px, transitions code agrandi / partage / conversation seule, protection et actualisation des groupes virtuels. Commande : `tools\Invoke-HiddenDesktop.ps1 dotnet run --project tools/LayoutSmoke --configuration Release`.


## Révision du 9 décembre 2026

Le placement code central / fil à droite est remplacé à la demande de l’utilisateur : liste permanente à gauche, fil au centre, code à droite, avec priorité de largeur conservée au code en partage. Voir la révision finale de [l’ADR 0033](0033-pilotage-multi-agent.md). La projection Android reste inchangée.
