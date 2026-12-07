# ADR 0017 — Images jointes aux messages

- **Statut** : acceptée, implémentée. Compilation et tests vérifiés sous Linux (WSL). Un tour réel de Claude Code 2.1.332 (Windows) avec le format d'entrée retenu a bien reçu l'image. Interface non vérifiée à l'écran ; Codex non essayé en réel.
- **Date** : 1er décembre 2026
- **Contexte** : intégration des CLI d'agents (ADR 0002), file d'attente (ADR 0016), §3.3.1 du cahier des charges (« rendre explicites les pièces de contexte jointes et leur contenu ou aperçu avant l'envoi »).

## Contexte

L'utilisateur ne pouvait pas montrer une image (capture d'écran, maquette, erreur affichée) à l'agent depuis Cubane : la saisie et la file n'envoyaient que du texte. Indiquer le chemin d'un fichier dans le message obligeait l'agent à le lire avec un outil, ce que le mode d'autorisation peut refuser hors du projet.

## Décision

- **Transmission réelle de l'image au modèle**, selon ce que la CLI installée propose (détecté dans son aide, capacité `AgentFeatures.Images`) :
  - **Claude Code** : si `--input-format` figure dans `claude --help`, un message avec images part avec `--input-format stream-json`. Sur l'entrée standard, une seule ligne JSON est écrite : `{"type":"user","message":{"role":"user","content":[blocs image base64…, bloc texte]},"parent_tool_use_id":null,"session_id":"default"}`. Un message sans image reste envoyé en texte brut, comme avant. Les blocs image précèdent le texte, comme le conseille Anthropic.
  - **Codex** : une option `--image=CHEMIN` par image, placée après `resume` (l'option existe pour `exec` comme pour `exec resume`). La forme `-i A B` est évitée : elle avalerait le `-` final qui fait lire le message sur l'entrée standard. Une image envoyée sans texte est accompagnée de « Voici l'image jointe. ».
  - **Autres fournisseurs** : bouton désactivé, avec une infobulle qui l'explique. Si un message avec images part quand même (file d'attente, changement de fournisseur), un avis du fil indique que seul le texte a été transmis.
- **Copies rangées par Cubane** (`AgentAttachmentStore`, `<config>/agents/attachments/`) : à l'ajout, l'image est copiée ; le fichier d'origine n'est jamais modifié ni supprimé. Formats transmis tels quels : PNG, JPEG, GIF et WebP, 3,75 Mo au plus (l'API refuse plus de 5 Mo une fois en base64), plus grand côté 2000 px. Au-delà, ou pour un BMP, l'interface réduit l'image et la convertit en PNG (2000, 1568, 1200 puis 900 px jusqu'à passer sous la limite). Le message accepte 10 images au plus.
- **Saisie** : bouton « ＋ Image » (sélecteur de fichiers), collage avec Ctrl+V (capture d'écran ou fichiers image copiés, seulement si le presse-papiers ne contient pas de texte, pour ne pas gêner le collage ordinaire) et glisser-déposer sur la saisie. Les vignettes s'affichent au-dessus du texte : ✕ retire une image (sa copie est supprimée), un clic l'ouvre avec l'application du système. Un message peut ne contenir que des images. Les images suivent le brouillon de chaque conversation. Elles partent dans la file d'attente (ADR 0016) : les messages regroupés réunissent leurs images, et ■ ou ✕ dans la file les rend à la saisie.
- **Fil et historique** : `UserPromptEvent.Images` (chemins des copies, absent des anciens historiques) ; la bulle de la demande montre les vignettes, cliquables, ou « Image introuvable ». Le contenu des images n'est jamais écrit dans l'historique. L'export Markdown cite leurs noms de fichiers.
- **Suppression** : supprimer une conversation, ou l'élaguer au-delà de `AgentHistoryMaxSessions`, supprime les copies qu'elle cite, et seulement celles du dossier des copies.
- Tests : `AgentImagesTests` (formats et limites, copies et suppression, ancien historique, file d'attente, arguments et message JSON de Claude Code, arguments de Codex, session).

## Limites

- Les copies d'un message jamais envoyé restent dans le dossier si Cubane se ferme avant l'envoi. Elles restent aussi quand l'historique est désactivé, puisqu'aucune conversation enregistrée ne les cite.
- Le collage d'une image dépend du presse-papiers de la plateforme (via Avalonia) : non vérifié sous Linux.
- Une image réduite ou convertie perd son animation (GIF) et ses métadonnées.
- Le mode `--input-format stream-json` de Claude Code n'est utilisé que pour les messages avec images : un changement de format de la CLI ne touche que ces messages.

## Alternatives écartées

- **Chemin de l'image dans le message**, lu par l'outil `Read` de l'agent : dépend du mode d'autorisation et des dossiers accessibles, consomme un appel d'outil, et ne fonctionne pas en mode Plan hors du projet.
- **Images enregistrées dans le dossier du projet** : écrirait des fichiers chez l'utilisateur sans qu'il le demande.
- **Image en base64 dans l'historique** : fichiers d'historique très lourds, relus à chaque liste de conversations.
