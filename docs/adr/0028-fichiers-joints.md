# ADR 0028 — Fichiers joints aux conversations

- **Statut** : acceptée, implémentée ; compilation et tests Core sous Windows sur bureau invisible. Interface graphique et lecture par une CLI réelle non vérifiées. WSL inaccessible pendant cette validation.
- **Date** : 4 décembre 2026
- **Contexte** : généralisation des pièces jointes de l'ADR 0017.

## Décision

La saisie propose **＋ Fichier**, le collage de fichiers (si aucun texte n'est présent dans le presse-papiers) et le glisser-déposer. Les images conservent leur parcours dédié lorsque la CLI les accepte ; sinon elles suivent le parcours des fichiers. Les dossiers ne sont pas joints.

Chaque message peut recevoir dix fichiers, chacun limité à 20 Mio, sans filtre d'extension. Une copie est faite dans `<config>/agents/attachments/<identifiant>.files/<nom original>` : le fichier source n'est jamais modifié. Le nom, la taille et une commande de consultation figurent avant l'envoi et dans le fil. Le clic montre le texte pris en charge ou explique que le contenu nécessite les outils de l'agent ; il n'exécute jamais le fichier.

Les textes UTF-8 et UTF-16 avec BOM, sans caractères de contrôle binaires et de 256 Kio au plus, sont inclus intégralement dans le message transmis, avec délimiteurs et nom. Les autres formats et textes plus grands sont désignés par le chemin de leur copie, dont le dossier est ajouté aux dossiers accessibles via la capacité `AdditionalDirectories` existante. Chaque pièce dispose de son propre dossier : aucun dossier réunissant les pièces des autres conversations n'est ajouté. Il ne s'agit pas d'une garantie d'isolation du fournisseur. La lecture effective dépend de ses outils, de ses autorisations et du format ; aucune extraction PDF, Office ou archive n'est simulée. L'absence de capacité ou de fichier et les erreurs sont signalées dans le fil. Un tour vide sans pièce transmissible ne lance pas le fournisseur.

Les fichiers suivent le brouillon de la conversation et la file d'attente. La fusion des messages conserve toutes leurs pièces ; retirer un message de la file ou arrêter restitue ses fichiers au brouillon. Une importation en cours suspend l'envoi. Le changement de conversation pendant la copie conserve les pièces dans leur brouillon d'origine.

`UserPromptEvent.Files` conserve les métadonnées et le chemin de la copie, sans recopier son contenu dans le JSON d'historique. Les anciens historiques restent compatibles. L'export Markdown cite les noms et tailles ; le JSON conserve les métadonnées. Retirer une pièce du brouillon, supprimer une conversation ou élaguer l'historique supprime uniquement les copies appartenant à Cubane et leurs dossiers devenus vides.

## Limites et validation

Comme les images, les pièces jamais envoyées peuvent laisser des copies après fermeture de Cubane. Avec l'historique désactivé, elles ne sont pas supprimées automatiquement à la fin de la session. Ces copies locales ne sont pas chiffrées ; le masquage de l'historique ne modifie pas les fichiers joints.

Tests `AgentFilesTests` : copie et indépendance du source, tailles, décodage sans perte, repli binaire, historique ancien et nouveau, suppression limitée aux copies, file et transmission du texte, accès limité au dossier de la pièce, absence de capacité et disparition du fichier. Les tests existants des images restent applicables.
