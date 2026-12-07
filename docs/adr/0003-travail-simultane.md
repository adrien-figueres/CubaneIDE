# ADR 0003 — Travail simultané : sessions parallèles, transmission de contexte, conflits

- **Statut** : proposée (implémentée, vérifiée sous Windows ; Linux non vérifié)
- **Date** : 26 novembre 2026
- **Contexte du cahier des charges** : §3.4 (sessions, projets et collaboration entre agents), §5 étape 3 « Travail simultané », §6 critère « distinguer deux projets et deux sessions, et transmettre volontairement un résultat d'une session à une autre sans mélanger silencieusement leurs contextes »

## Décision proposée

1. **Sessions indépendantes de l'éditeur.** Une session d'agent appartient à un dossier de projet (son `WorkingDirectory`), pas au dossier ouvert dans l'éditeur. Changer de dossier, de session ou de fournisseur **n'interrompt plus** un tour en cours : il continue en arrière-plan. Plusieurs sessions peuvent tourner en même temps, dans un ou plusieurs projets (un processus de CLI par tour, comme dans l'ADR 0002).
2. **Identification du contexte.** Le panneau Agents affiche le projet de la session affichée. La vue « Projets et sessions » de la barre latérale montre, pour chaque projet récent, ses sessions avec leur état (en cours, terminée). La barre d'état compte les agents en cours. Un projet peut recevoir une nouvelle session sans être ouvert dans l'éditeur. En revanche, ouvrir depuis cette vue une conversation d'un autre projet ouvre ce projet dans l'éditeur (explorateur, terminal, commandes), pour que l'explorateur montre les fichiers sur lesquels elle travaille ; une conversation hors projet ne change pas le dossier de l'éditeur.
3. **Transmission explicite de contexte.** Sur une réponse d'agent ou un récapitulatif de tour, « Transmettre… » propose une session cible (autre session, autre projet ou autre fournisseur, ou nouvelle session d'un projet). Le texte est **placé dans la zone de saisie** de la cible, précédé d'un en-tête d'origine (session, projet, fournisseur, heure) : l'utilisateur le relit, le modifie et l'envoie lui-même. Rien n'est envoyé automatiquement. La session d'origine reçoit une note indiquant le destinataire.
4. **Premiers mécanismes de gestion des conflits**, indépendants du fournisseur et sans supposer un dépôt Git :
   - **Avertissement avant un tour concurrent** : si une autre session a un tour en cours dans le même dossier (ou un dossier parent/enfant), Cubane le signale et demande confirmation.
   - **Relevé des fichiers modifiés** : avant et après chaque tour, Cubane relève taille et date de modification des fichiers du projet (dossiers lourds exclus : `.git`, `node_modules`, `bin`, `obj`…, 50 000 fichiers au plus) et ajoute au fil la liste des fichiers créés, modifiés ou supprimés pendant le tour.
   - **Attribution incertaine signalée** : si d'autres sessions travaillaient dans le même dossier pendant le tour, la liste le précise et les nomme, car les changements peuvent venir d'elles (ou de l'utilisateur).
   - **Éditeur** : à la fin de chaque tour, Cubane revérifie les fichiers ouverts ; le mécanisme existant (rechargement, ou bandeau « Recharger / Garder ma version » s'il y a des modifications locales) s'applique.
5. **Reprise** : l'historique d'une session est enregistré dès l'envoi du message (et plus seulement en fin de tour), pour qu'une session interrompue par un arrêt de Cubane reste retrouvable. À la fermeture, Cubane demande confirmation s'il reste des agents en cours, puis les arrête.

## Alternatives écartées pour l'instant

- **Espaces de travail isolés (worktrees Git, copies du dossier)** : la vraie réponse aux modifications concurrentes, mais un dossier n'est pas forcément un dépôt Git, et une copie pose la question de la réintégration des changements. À étudier ensuite, en option par session, quand Git est détecté.
- **Verrou par fichier ou par dossier** : la CLI agit seule sur le disque ; Cubane ne peut pas l'empêcher d'écrire. Un verrou serait une promesse non tenue.
- **Surveillance continue (FileSystemWatcher) pendant le tour** : permettrait l'attribution en direct, mais les événements sont peu fiables sur de gros arbres et diffèrent entre Windows et Linux. Le relevé avant/après est plus simple et déterministe.
- **Plusieurs fenêtres d'éditeur (un projet par fenêtre)** : utile, mais les préférences et la session d'éditeur sont aujourd'hui uniques. Reporté ; l'éditeur reste à un dossier à la fois, les agents travaillent dans tous les projets.

## Limites et risques

**Évolution du 02/12/2026 :** une surveillance en direct par notifications regroupées, suivies d'une vérification de l'état des fichiers, complète désormais les relevés avant/après. Elle ne permet pas l'attribution certaine initialement évoquée dans les alternatives : les constats restent indépendants des annonces CLI. Les ciblages structurés communs à deux sessions sont signalés aux deux côtés, sans verrou. Voir [ADR 0023](0023-suivi-code-en-direct.md).

**Évolution du 01/12/2026 :** les relevés des tours capturent désormais aussi du contenu texte dans des limites explicites et des empreintes pour les fichiers de 512 Kio au plus. Une fenêtre permet la comparaison des lignes et la navigation. Les limites ci-dessous concernant la comparaison taille/date seule s'appliquent désormais aux fichiers sans empreinte ; voir [ADR 0020](0020-comparaison-modifications-agents.md).

- Le relevé compare taille et date : une modification qui ne change ni l'une ni l'autre n'est pas vue ; les dossiers exclus ne sont pas suivis. Sur un très gros projet, le relevé est tronqué (signalé).
- Le relevé est fait en tâche de fond mais lit l'arborescence deux fois par tour.
- Deux sessions qui modifient le même fichier ne sont pas empêchées : elles sont signalées. La transmission de contexte reste manuelle par conception.
