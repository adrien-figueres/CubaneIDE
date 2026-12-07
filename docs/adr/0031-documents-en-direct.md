# ADR 0031 — Consultation dynamique des documents à droite

- Date : 4 décembre 2026.
- Statut : acceptée, implémentée.

## Besoin

Les rapports produits par un agent (notamment un audit SonarQube en Markdown ou HTML avant compilation) restent difficiles à consulter sans ouvrir leur dossier dans un outil externe.

## Décision

Le panneau de droite reçoit deux onglets : Conversation et Documents. Le code reste central lorsqu’il est ouvert ; sans code, ces onglets utilisent l’espace de travail. Le mode code agrandi masque le panneau entier et rejoindre la saisie remet la conversation au premier plan. La lecture des documents n’interrompt pas les tours.

Le catalogue `GeneratedDocuments` de Core parcourt en tâche de fond le dossier de travail et les dossiers associés à la conversation, y compris son dossier hors projet. Il ne prétend pas identifier l’auteur : tous les fichiers Markdown/HTML présents sont proposés. Les extensions sont `.md`, `.markdown`, `.html`, `.htm`, `.xhtml`, sans distinction de casse. Tri par date de modification décroissante. Le sélecteur conserve son choix si ce fichier existe toujours ; sinon le plus récent est sélectionné. Les chemins affichés respectent le mode incognito ; le contenu reste visible comme dans l’éditeur.

Une vérification toutes les trois secondes relève les créations, modifications, suppressions et renommages, même sans événement structuré de la CLI et après la fin du tour. La lecture du document choisi est bornée à 512 Kio et compare le texte ; elle ne dépend pas exclusivement de la date/taille. Les résultats d’un ancien contexte sont ignorés après changement de conversation ou dossiers. Les fichiers ne sont jamais modifiés par l’aperçu. Le bouton Ouvrir le fichier utilise le parcours habituel de l’éditeur.

Markdown utilise les contrôles Avalonia existants. HTML passe dans un `iframe srcdoc` encodé, avec sandbox sans permissions et une CSP bloquant les ressources par défaut ; seuls styles intégrés et images data sont autorisés. Le document ne peut exécuter des scripts, envoyer des formulaires, accéder au disque ou charger des ressources réseau. Les navigations et fenêtres externes sont bloquées. Les rapports nécessitant JavaScript ou des ressources locales ne sont donc pas fidèlement rendus : Source et l’éditeur restent disponibles. Le moteur natif est créé au premier HTML ; un échec synchrone de création affiche la source avec les prérequis WebView2/WebKitGTK.

## Bornes et limites

Catalogue plafonné à 50 000 entrées parcourues et 500 documents, parcours sans liens ; `.git`, `node_modules`, `bin`, `obj`, `.vs`, `.idea`, `packages`, `.venv`, `venv` exclus. Une limite atteinte ou une erreur d’accès indique une liste partielle. Pour être visible, un rapport produit dans un dossier exclu doit être enregistré ailleurs (par exemple `rapports/`). Les dossiers absents sont revérifiés au passage suivant. La lecture concurrente peut montrer un état intermédiaire avant le prochain passage. Aucun document ni choix de lecture n’est persisté dans une nouvelle configuration. Le sondage est borné mais peut avoir un coût sur les grands dossiers ou supports réseau.

Cette livraison ne configure pas SonarQube et n’ordonnance pas les audits avant les builds : elle rend les fichiers produits consultables immédiatement dans Cubane.

## Validation

Tests Core : découverte et tri, exclusions, rafraîchissement après création/suppression, limites, déduplication, relecture du contenu, refus du binaire et des gros fichiers, encodage du HTML isolé. Le scénario `tools/DocumentsSmoke` utilise des préférences et fichiers temporaires sur bureau Windows invisible : apparition et mise à jour par le vrai minuteur, HTML isolé dans le moteur natif, source, suppression, changement de projet et retour à la conversation ; captures clair/sombre à 1280 et 640 pixels. `tools/LayoutSmoke` couvre les transitions existantes du panneau partagé. Interface Linux native non vérifiée.

Résultats : compilation WSL sans avertissement ni erreur ; 998 tests Core réussis, 1 ignoré ; scénarios DocumentsSmoke et LayoutSmoke réussis sous Windows sur bureau invisible. Captures inspectées et ajustement des onglets pour les panneaux étroits. Le scénario HTML contrôle dans WebView2 que l’iframe conserve une sandbox sans permissions et une origine isolée.
