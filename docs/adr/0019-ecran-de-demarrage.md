# ADR 0019 — Écran de démarrage animé

- **Date** : 1 décembre 2026
- **Statut** : implémenté ; validation visuelle Linux à faire

## Décision

Afficher une petite fenêtre Avalonia centrée et sans décoration avant la création de la fenêtre principale. Elle reprend l’icône existante, les couleurs du thème et les étapes réelles de chargement. Le thème mémorisé est appliqué après lecture des préférences en arrière-plan.

Le rebond de l’icône et la variation d’opacité de son ombre utilisent les animations du compositeur, exécutées sur le fil de rendu pour rester fluides pendant la construction synchrone des vues. Aucun nouveau processus ni dépendance n’est ajouté ; le code est commun à Windows et Linux.

La fenêtre principale est créée puis affichée sans activation pendant la restauration de la session. Le splash disparaît et lui transmet l’activation une fois cette restauration terminée. Il n’y a pas de durée minimale artificielle. La détection des agents poursuit son fonctionnement asynchrone existant.

Le splash est initialement la fenêtre principale du cycle de vie Avalonia, puis ce rôle est transféré à l’IDE avant sa fermeture. Une fermeture du splash avant la fin arrête l’application. Une erreur de restauration est affichée dans la barre d’état de l’IDE ; une erreur empêchant de construire l’IDE est affichée dans le splash, avec un bouton Fermer.

## Limites

Le splash peut s’afficher seulement après l’initialisation du runtime .NET et du moteur Avalonia. L’animation dépend de la disponibilité du compositeur ; sans lui, l’icône reste statique et le démarrage continue.

## Validation

Compilation sous WSL réussie et tests du socle : 759 réussis, un ignoré. Démarrage réel vérifié sous Windows sur bureau invisible, avec configuration temporaire : transfert de la fenêtre principale et fermeture du splash. Démarrage des animations et repli avec bouton Fermer vérifiés ; rendus clair et sombre inspectés dans `artifacts/splash-Dark.png` et `artifacts/splash-Light.png`. Validation visuelle Linux et mesure de la fluidité sur une machine lente restant à faire.
