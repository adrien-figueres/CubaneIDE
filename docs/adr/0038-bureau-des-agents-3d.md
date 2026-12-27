# ADR 0038 — Bureau des agents en 3D

- Date : 27 décembre 2026.
- Statut : première version réalisée, à valider à l'usage.

## Besoin

L'utilisateur veut un espace en 3D où chaque agent est un salarié à son poste. Il veut pouvoir se déplacer dans le bâtiment et voir sur quelle session chacun travaille.

## Décision

Une vue « Bureau » s'ouvre au centre de la fenêtre depuis la barre supérieure, le menu Conversations ou Ctrl+Maj+D. Un projet est une pièce, une conversation est une personne à son poste, un sous-agent en cours est une personne debout à côté. La liste des conversations reste à gauche.

| Dans la scène | Donnée réelle |
|---|---|
| Personne qui tape au clavier | Tour en cours |
| Personne tournée vers l'entrée, main levée | Réponse à lire |
| Personne adossée | Aucun tour en cours |
| Couleur du haut | Couleur du fournisseur dans les paramètres des agents |
| Texte de l'écran | Titre, tâche en cours et dernières actions annoncées par la CLI |

Rien n'est inventé : la vue relit la liste des conversations et le suivi du volet Agents. L'état est toujours écrit sur l'étiquette, sans dépendre de la posture ni de la couleur. L'apparence d'une personne vient de l'identifiant de sa conversation et ne change pas d'un lancement à l'autre.

On se déplace à pied (touches physiques ZQSD ou WASD, flèches, souris) ou en vue d'ensemble, murs coupés. Un clic ouvre une fiche avec la consigne, la tâche, les sous-agents et les actions ; de là, on ouvre la conversation. Entrée choisit la personne en face, N passe à la suivante, V change de vue, Échap ferme la fiche.

### Technique

Le rendu utilise `OpenGlControlBase` d'Avalonia et des programmes graphiques écrits pour Cubane, sans nouvelle dépendance. Un moteur dans une WebView aurait ajouté une bibliothèque et empêché de poser les étiquettes et la fiche par-dessus la scène. Il faut OpenGL 3.3 ou OpenGL ES 3.0 (ANGLE sous Windows) ; sinon, un message le dit et la liste de gauche reste utilisable.

Le plan, les places, les collisions, la visée et la caméra sont dans `Cubane.Core.Office`, sans interface, avec leurs tests. Une seule forme, une boîte aux arêtes arrondies, sert à tout le décor et aux personnes. Le texte des écrans est dessiné par Avalonia puis copié dans une texture.

La vue est créée à l'ouverture et libérée à la fermeture. Ouverte, elle dessine à 30 images par seconde quand quelqu'un est animé, au rythme de l'écran pendant un déplacement, et plus du tout si rien ne bouge ou si la fenêtre est réduite. La réduction des animations du système fige les personnes et supprime les trajets de caméra.

## Limites

- 16 pièces et 12 postes par pièce. Les agents au travail et les réponses à lire passent d'abord, et le nombre de conversations ou de projets sans place est affiché.
- Une conversation en pause depuis plus de 14 jours n'a plus de poste.
- 48 écrans au moins affichent du texte ; au-delà, les moins prioritaires restent éteints.
- Trois sous-agents au plus sont représentés par poste ; la fiche les liste tous.
- En mode incognito, les noms sont masqués, les consignes disparaissent et une action ne garde que le nom de l'outil.
- Une conversation garde son poste tant que Cubane est ouvert ; les places sont recalculées au lancement suivant.

## Vérification

Tests Core : pièces distinctes, places stables, priorité quand le bâtiment est plein, accès à pied à chaque pièce, murs, visibilité, visée et cadrage. Scénario `tools/OfficeSmoke` sous Windows 11, sur bureau invisible et profil temporaire, avec rendu OpenGL réel et tours simulés : navigation au clavier, fiche, thèmes sombre et clair, fenêtre étroite, incognito, ouverture de la conversation et réouverture de la vue. Captures inspectées dans `artifacts/bureau-*.png`.

Non vérifié : rendu sous Linux (compilation et tests Core seulement), tour réel de CLI, clics et glissements de souris réels.
