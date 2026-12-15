# ADR 0006 — Disposition : conversation au centre, code à droite

- **Statut** : acceptée (implémentée, vérifiée sous Windows ; Linux non vérifié)
- **Date** : 27 novembre 2026

## Contexte

Jusqu'ici, Cubane suivait la disposition d'un éditeur classique : fichiers au centre, panneau Agents étroit à droite (420 px). Or le cahier des charges place l'agent au cœur du travail, et l'utilisateur a demandé (capture d'un outil d'agents à l'appui) que la conversation et la saisie occupent le milieu de l'écran, le code s'ouvrant à la place de l'ancien bandeau de droite.

## Décision

1. **Colonne centrale = conversation** (`AgentPanelView`), toujours visible : fil centré (largeur de lecture maximale 820 px), bulles de l'utilisateur alignées à droite, en-tête discret (titre de session, projet, historique, nouvelle session, suppression, paramètres).
2. **Session vide** : titre d'accueil, puces « Projet » (dossiers récents ; en changer démarre une nouvelle session dans ce projet, sans toucher au dossier de l'éditeur) et « Fournisseur », saisie arrondie au milieu de l'écran, puis suggestions qui pré-remplissent la saisie sans jamais l'envoyer (« Commencer par un plan » choisit aussi le mode plan). Dès le premier message, le fil occupe l'espace et la saisie descend en bas.
3. **Colonne de droite = code** : onglets de fichiers, aperçu web et panneau du bas (Terminal, Sortie, Problèmes), redimensionnable (largeur mémorisée dans `Window.CodePanelWidth`, 640 px par défaut). Il s'affiche à l'ouverture d'un fichier, du terminal ou de l'aperçu ; Ctrl+E et le bouton </> de la barre d'activité le masquent ou le réaffichent (`CodePanelVisible` dans `settings.json`). Au démarrage, sans fichier ni terminal à montrer, il reste masqué.
4. Le prompt rapide de la barre latérale disparaît : il faisait doublon avec la saisie centrale. Ctrl+Maj+N démarre une nouvelle session et place le curseur dans la saisie centrale ; Ctrl+Maj+A y place le curseur.

## Conséquences

- L'ancienne clé `AgentPanelVisible` n'est plus utilisée (conservée pour compatibilité de lecture).
- Sur un écran étroit, le panneau de code réduit la place de la conversation : le séparateur et Ctrl+E permettent d'arbitrer.
- Aucune logique métier n'a changé (`Cubane.Core` intact hormis deux réglages).

## Évolution du 28 novembre 2026 — Code sur tout l’espace central

Le bouton Code de la barre de gauche affiche le panneau de code à la place de la conversation, sur toute la largeur disponible après la barre latérale. Un second clic referme le code et réaffiche la conversation. Le bouton Code en haut à droite et Ctrl+E gardent la vue partagée ; depuis le mode code agrandi, ils rétablissent le partage sans fermer le code. Une navigation vers une conversation ou sa saisie la rend visible. Le mode agrandi est temporaire, sans nouvelle préférence persistée, et la largeur mémorisée du panneau en vue partagée est conservée. La conversation reste chargée et ses tours continuent pendant que sa vue est masquée.
Validation de cette évolution : compilation WSL réussie ; vérification des transitions et des largeurs réelles Avalonia sur bureau Windows invisible, avec configuration temporaire, à 1280, 760 et 640 pixels (code agrandi, retour au partage, largeur conservée, retour à la saisie et second clic sur Code à gauche).

## Évolution du 1er décembre 2026 — Code central et agents à droite

La nouvelle demande utilisateur remplace l’ordre des panneaux en vue partagée : le code occupe le centre, avec la conversation à droite et un minimum de 60 % de l’espace pour le code. Sans code, la conversation occupe l’espace de travail. Le mode code agrandi et les raccourcis sont conservés. La largeur de la conversation est mémorisée dans `Window.AgentPanelWidth` ; l’ancienne largeur du code est conservée pour compatibilité. Voir [ADR 0021](0021-explorateur-android-et-code-central.md).

## Évolution du 7 décembre 2026 — Un seul bouton Code

Pour simplifier, le bouton Code de la barre de titre est retiré. Le bouton Code de la barre de gauche reprend le rôle de Ctrl+E (afficher ou masquer le code en vue partagée). Le mode code agrandi reste disponible par **Affichage > Code en plein espace** ; Ctrl+E rétablit ensuite le partage. Voir l’évolution du 7 décembre 2026 de l’[ADR 0031](0031-documents-en-direct.md).
