# ADR 0018 — Boîte à outils et conception visuelle d'interfaces

- **Date** : 1er décembre 2026
- **Statut** : socle implémenté ; moteurs de rendu natifs et couverture générale à développer.
- **Contexte** : §3.2 du cahier des charges, ADR 0005 et 0006.

## Cible validée

Le projet ouvert dispose d'un onglet « Boîte à outils » pour concevoir composants et interfaces, générer du code lisible, et visualiser le travail en temps réel à droite ou dans une fenêtre détachable. La cible couvre les technologies d'interface (Compose, WinForms, WPF, web, etc.), indépendamment du langage. Une prise en charge universelle ne peut pas être déduite d'une extension de fichier : elle dépend du framework, du projet, de ses ressources et de son environnement d'exécution.

## Socle livré

- Accès dans le panneau de code et dans Affichage > Boîte à outils du projet. Le volet utilise l'espace à droite des documents, partagé avec l'aperçu web ; les deux vues sont exclusives.
- Modèle indépendant de l'interface dans `Cubane.Core/Design` : technologie, disposition verticale ou horizontale et composants texte, bouton, champ et case à cocher. Dimensions, texte, ajout, retrait et réordonnancement sont modifiables. Maximum 200 composants ; dimensions de 24 à 2000 unités.
- Génération déterministe en Kotlin Compose Material 3, XAML WPF, AXAML Avalonia, UserControl C# WinForms ou HTML autonome. Pas de métadonnées cachées ni de dépendance Cubane dans le code produit. Les champs et cases Compose ont un état local `remember`. Les actions des boutons sont à compléter.
- « Nouveau composant… » crée un document non enregistré, avec une extension suggérée au premier enregistrement. Aucun fichier existant n'est remplacé automatiquement. Ctrl+S suit le parcours habituel, dont les confirmations et la gestion des conflits disque.
- Synchronisation dans les deux sens pour le sous-ensemble généré : la modification visuelle remplace le tampon en une opération annulable ; la modification du code est reparsée après 250 ms. La boîte à outils suit le document actif et la fenêtre détachée suit le même modèle.
- Import strict : la source doit pouvoir être intégralement reproduite par le générateur, après normalisation CRLF/LF. Tout attribut, événement, import, commentaire, expression ou structure supplémentaire bloque la régénération et l'aperçu ; le texte reste éditable normalement. Cette restriction s'applique aussi aux changements de simple mise en forme. Un fichier arbitraire existant n'est donc pas pris en charge par ce premier socle.
- Aperçu **schématique Avalonia**, sans chargement de code du projet, affiché explicitement comme tel. Aucun script, compilateur, binding ou événement du projet n'est exécuté. Les chaînes générées sont échappées, notamment les interpolations Kotlin et les extensions de balisage XAML.

## Limites et suite nécessaire

Ce socle n'est pas encore le concepteur WYSIWYG universel demandé. Il ne rend pas les thèmes, ressources, composants personnalisés, données, interactions et dispositions imbriquées propres au framework. Il n'y a pas de placement par glisser-déposer, de sélection de plusieurs fonctions Compose, de styles CSS ni de réécriture AST d'un projet existant. Les extensions React/Vue, Flutter, SwiftUI, Android XML, Qt et autres restent à intégrer.

Pour atteindre la cible, prévoir des adaptateurs séparant détection de projet, analyse syntaxique avec plages source, palette/propriétés, modifications minimales et rendu. Un moteur fidèle doit exécuter le framework adapté dans un processus isolé avec les SDK du projet ; WinForms et WPF requièrent Windows, Compose requiert son environnement Android/JVM. L'édition incrémentale doit préserver les événements, commentaires et logique utilisateur. Le code du projet ne devra pas s'exécuter automatiquement du seul fait de l'ouverture d'un fichier. Les mécanismes de compilation, isolation et transfert des images/événements restent à valider avant cette étape.

## Validation

Tests Core : aller-retour des cinq formats et deux orientations, quatre composants, caractères spéciaux, interpolation Kotlin, littéraux XAML, document vide, CRLF, code personnalisé refusé, DTD refusée, taille et dimensions bornées. Compilation et tests sous WSL ; publication Windows via le bureau invisible. Essai graphique automatisé Windows avec préférences temporaires : création des cinq formats, modification du tampon, annulation, ouverture/fermeture de la fenêtre détachée, protection du code personnalisé et capture du rendu. Commande : `powershell -NoProfile -ExecutionPolicy Bypass -File tools/Invoke-HiddenDesktop.ps1 dotnet run --project tools/ToolboxSmoke --configuration Release`. Capture produite dans `artifacts/toolbox-smoke.png`. Les SDK Compose/WPF/WinForms ne sont pas utilisés par ces tests ; la compilation du code produit dans un projet cible n'est pas validée. Le parcours interactif manuel complet et le rendu Linux restent à vérifier.
