# ADR 0011 — Navigation des projets et conversations imbriquées

- **Statut** : acceptée, implémentée et vérifiée sous Windows ; Linux non vérifié
- **Date** : 27 novembre 2026

## Contexte

L'utilisateur demande une liste de conversations proche de sa capture : séparation visible entre projets, sessions indentées, sélection et activité lisibles. Il confirme vouloir créer de véritables conversations enfants, en plus de la présentation visuelle.

## Décision

- Chaque projet dispose d'un en-tête sur une surface distincte, bordée, avec chevron, nom, nombre de conversations et bouton de création. Son chevron replie l'arbre sans ouvrir le dossier dans l'éditeur ; le nom conserve l'action existante d'ouverture du projet.
- Les conversations ont un titre, une seconde ligne d'âge et de fournisseur, un état d'activité, un repère de sélection et des guides d'indentation. Le bouton « + » d'une conversation crée un enfant ; celui du projet crée une conversation principale. Toutes les conversations de l'historique sont consultables, sans l'ancienne limite d'affichage de cinq sessions. Les chevrons replient chaque niveau indépendamment ; leur état reste stable lors des actualisations de la vue, pendant l'exécution de Cubane.
- La recherche porte sur les projets, leurs chemins et les titres des conversations. Elle montre les ancêtres des conversations trouvées et déplie temporairement les chemins correspondants. Vider la recherche restitue les replis précédents.
- La parenté est un champ JSON facultatif `ParentSessionId` de `AgentSessionRecord`. Le schéma 1 reste compatible avec les historiques précédents : un champ absent correspond à une conversation principale. Aucun historique existant n'est réécrit pour cette évolution.
- Une conversation enfant est indépendante : même projet et fournisseur initial que le parent, mais nouveaux identifiants locaux et CLI, aucun échange hérité et aucun envoi automatique. Elle est enregistrée dès sa création, même vide, et peut elle-même recevoir des enfants. L'historique doit être activé ; sinon l'interface explique le prérequis. L'en-tête du fil rappelle le parent et l'indépendance du contexte.
- Supprimer une conversation conserve ses enfants. Les enfants dont le parent est absent (suppression, rétention de l'historique ou fichier illisible) apparaissent comme conversations principales. La confirmation de suppression le précise.
- *Évolution du 28/11/2026 :* un menu contextuel (clic droit) sur chaque conversation regroupe Ouvrir, Nouvelle conversation enfant, Renommer, Copier l'identifiant (Cubane ou de reprise CLI), Ouvrir le dossier du projet et Supprimer. Une conversation qui a des enfants peut désormais être supprimée seule (comportement précédent, choix proposé en premier) ou avec toute sa descendance. Le renommage conserve la date d'activité. Les deux actions sont refusées tant qu'une conversation concernée a un tour en cours : Cubane propose d'arrêter le tour, sans enchaîner la suppression automatiquement, pour ne pas supprimer un fichier que la fin du tour réécrirait. La logique est dans `AgentSessionOperations` et `AgentSessionHierarchy.Descendants` (`Cubane.Core`), testée dans `AgentSessionOperationsTests`.
- *Évolution du 07/12/2026 :* le renommage n'est plus refusé pendant un tour. Une conversation en cours est en mémoire : son enregistrement reçoit le nouveau titre, l'historique sérialise les écritures et l'enregistrement de fin de tour conserve ce titre. La suppression reste refusée pendant un tour.
- `AgentSessionHierarchy` dans `Cubane.Core` construit l'ordre d'affichage sans modifier les données : parents avant enfants, ordre d'activité conservé entre frères, parenté entre projets ignorée et cycles coupés. Le parcours est itératif pour les arbres profonds. L'indentation visuelle est plafonnée à six niveaux, sans limiter la parenté réelle.

## Validation et limites

Les tests couvrent ordre et profondeur, cycles, parents absents ou d'un autre projet, arbre de 4 000 niveaux, création sans héritage du contexte, compatibilité JSON, relecture de l'historique et conservation des enfants après suppression d'un parent. Le parcours de présentation est vérifié sur une configuration temporaire : création persistée d'un enfant via la commande de la vue, repli et recherche conservant les ancêtres ; rendus Avalonia inspectés en clair et sombre.

Résultat de la validation : compilation réussie ; 436 tests réussis, un ignoré. Exécution via `tools/Invoke-HiddenDesktop.ps1`, sans fenêtre sur le bureau utilisateur.

Ce regroupement n'ajoute ni délégation automatique à des sous-agents, ni branchement du contexte CLI, ni isolation des fichiers. Le déplacement et la réaffectation d'une conversation existante à un autre parent ne sont pas implémentés. Les replis ne sont pas persistés entre redémarrages.
