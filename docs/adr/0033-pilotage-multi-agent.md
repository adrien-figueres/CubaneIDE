# ADR 0033 — Pilotage multi-agent et attention

- Date : 9 décembre 2026.
- Statut : révisée le 9 décembre 2026 ; la révision finale ci-dessous remplace le tableau et les cartes.

## Besoin

Le suivi de conversations parallèles est dispersé entre le fil, le rail et les récapitulatifs. Le bruit des outils gêne la lecture des réponses. L’utilisateur demande une entrée de type kanban, des rappels subtils et des documents plus faciles à consulter.

## Décision

Le tableau Travail en parallèle remplace le petit menu d’activité comme entrée de pilotage (Ctrl+Maj+Y). Il occupe tout l’espace disponible ; les panneaux précédents sont masqués et sortent du parcours clavier. Trois colonnes : À lire, En cours, Aujourd’hui. Sous 850 pixels, les colonnes se suivent dans un seul défilement vertical. Les listes sont réelles, issues de l’historique local et des sessions en mémoire ; aucune tâche ni activité fictive n’est ajoutée. Pas de déplacement manuel entre colonnes : elles reflètent l’état des agents et de la lecture, pas un planning éditorial.

Le dernier résultat après la dernière demande détermine l’état : résultat structuré confirmé, erreur, réponse sans fin confirmée, ou demande à reprendre. Une ancienne réussite ne valide jamais une nouvelle demande inachevée. Les agents en cours montrent l’étape et le nombre de sous-agents lorsqu’ils sont connus. Les détails techniques dans le fil restent accessibles par le dépliage de l’activité.

ConversationAttention dans Core conserve les dates de lecture par identifiant, l’intervalle et le dernier rappel dans agents/reading.json du même profil de configuration. Aucun texte de conversation n’est dupliqué. Écriture atomique, erreurs signalées, repli si fichier absent ou illisible. La lecture est acquittée lorsque la conversation est affichée au premier plan ; un agent qui répond alors que le tableau, les documents ou le code sont affichés reste à lire. Une réponse ultérieure redevient non lue. Les anciens historiques commencent non lus.

Les rappels sont agrégés : 60 minutes par défaut, minutes ou heures, 0 pour désactiver, maximum 7 jours. Le signal est un bouton discret dans la barre d’état avec compteur et heure du rappel ; cliquer rejoint le tableau. Il reste visible jusqu’à lecture et son heure se renouvelle à l’intervalle choisi. Aucun son, fenêtre intrusive, notification Windows ni tâche planifiée. Le minuteur ne fonctionne que lorsque Cubane est ouvert. Actualisation au plus toutes les 15 secondes, avec rafraîchissement lors des fins de tour, changements de session et retours au premier plan. Les lectures disque sont hors du thread UI, les événements des sessions actives sont copiés sur celui-ci. Les historiques inchangés sont mis en cache à partir des en-têtes.

Le récapitulatif quotidien/hebdomadaire existant est conservé et ouvert en fenêtre maximisée. Les fichiers des agents sont accessibles directement dans leur éditeur protégé, également maximisé. Un mode lecture Markdown y montre le brouillon, sans écriture implicite. La même bascule est disponible dans l’éditeur ordinaire ; les documents s’ouvrent en code agrandi. Les consignes Markdown connues sont prioritaires dans la liste des Documents. Les confirmations, conflits disque et protections des tampons non enregistrés restent appliqués.

## Identité et limites

Les thèmes et leurs tokens sont conservés : hiérarchie typographique, une action principale, lignes sobres, couleur accompagnée de libellés, détails et réglages par divulgation progressive. Les directives originales sont dans agent.MD, référencé depuis AGENTS.md. Aucun paquet supplémentaire.

Aujourd’hui est une vue des conversations ayant eu une activité ce jour ; le détail de chaque tour et les périodes antérieures restent dans le récapitulatif. Les activités hors Cubane, les historiques supprimés ou désactivés ne peuvent pas être reconstitués. Le tableau n’est pas un ordonnanceur et ne crée pas d’isolation des fichiers entre agents. Le partage code/conversation reste disponible depuis les commandes existantes. Validation native Linux non effectuée.

## Vérification

Tests Core : accusés de lecture monotones, nouvelle réponse, intervalle, répétition, désactivation, dernière demande inachevée et erreur sans résultat confirmé. Scénario tools/WorkboardSmoke sur bureau Windows invisible avec profil temporaire : réponses non lues, rappel, lecture persistée, ouverture de conversation, brouillon Markdown sans écriture disque, lecture des consignes ; captures clair/sombre à 1440, 900 et 640 pixels, modes Markdown et consignes. LayoutSmoke vérifie les transitions et dimensions existantes à 1440/1280/760/640. 1 013 tests Core réussis, 1 ignoré ; WorkboardSmoke, LayoutSmoke et DocumentsSmoke réussis sous Windows. Captures inspectées ; ajustement du défilement à petite largeur et de la navigation vers l’éditeur.


## Évolution du 9 décembre 2026 — Cartes de conversations

À la demande de l’utilisateur après examen du tableau réel, les lignes à bordures partielles deviennent des cartes : surface distincte du fond, bordure complète, rayon de 8 pixels, espacement de 14 pixels entre conversations et largeur limitée à 560 pixels. Le titre peut occuper trois lignes ; le projet est secondaire et le pied sépare l’état de la date. La carte entière ouvre la conversation, avec états de survol, pression et focus clavier. Les couleurs viennent des thèmes existants. Cette présentation remplace les « lignes sobres » de la première version ; les classements et rappels ne changent pas.


## Révision finale du 9 décembre 2026 — Conversations permanentes

Après examen du produit, l’utilisateur demande de retirer Travail en parallèle et le rail d’icônes. Le tableau et son composant sont supprimés. Le panneau de conversations est désormais toujours visible, directement au bord gauche, avec les projets, sections, sous-sections et conversations enfants existants. Les anciens réglages masquant ce panneau ou sélectionnant un outil latéral ne sont plus restaurés au démarrage. Les groupes démarrent dépliés, puis les replis manuels restent respectés. La largeur reste ajustable avec un minimum lisible de 220 pixels.

Une nouvelle tâche et une conversation existante ouvrent le fil sans éditeur vide au centre. L’explorateur, les commandes et les appareils se consultent dans l’espace central depuis Affichage et leurs raccourcis ; retour explicite à la conversation, navigation de gauche conservée pendant leur consultation et pendant la lecture de code/Markdown. Ctrl+B rejoint les conversations et ne les masque plus.

Les rappels sont extraits du tableau dans ConversationAttentionService, indépendant des vues. La mention À lire est liée à chaque conversation ; cliquer le rappel déplie les groupes concernés dans la liste. Les paramètres sont dans Affichage > Rappels des réponses… et gardent le fichier reading.json existant. Historique jour/semaine, consommation et fichiers des agents restent accessibles dans Affichage. Aucun historique ni section n’est supprimé.

Le scénario tools/WorkboardSmoke est adapté à cette navigation : migration d’un profil dont le panneau était masqué, absence du rail et du tableau, sections, création et sélection, explorateur central, retour au fil et lecture Markdown. Captures inspectées à 1440/900/640 en clair, sombre et Argile avec profil temporaire sur bureau invisible.


Complément demandé dans la même révision : inverser le partage code/fil. La liste de navigation reste à gauche, le fil est au centre et le code à droite. En partage, le code conserve au moins 60 % de l’espace hors navigation. Le code agrandi et le fil seul occupent le même espace central sans masquer la liste. Cette décision remplace le placement de l’ADR 0021. LayoutSmoke est adapté à cet ordre et vérifie les transitions et proportions.

Validation de la révision finale : 1 013 tests Core réussis, 1 ignoré ; WorkboardSmoke (désormais navigation permanente), LayoutSmoke et DocumentsSmoke réussis sur bureau invisible. Captures de la liste et du partage inversé inspectées.


## Épure des menus et du fil — 9 décembre 2026

Le long menu Affichage est réparti en trois entrées : Conversations (navigation, réponses, historique, consommation et sous-menu Réglages), Affichage (code, explorateur, aperçu, thèmes, texte et incognito), Outils (commandes, terminal, journaux, Git, débogage et serveurs de langage). Les commandes et raccourcis existants sont conservés ; l’entrée de menu redondante Saisie de l’agent est retirée, avec son raccourci maintenu. Les menus principaux sont limités à des listes courtes, les options avancées étant regroupées.

Les titres de conversation passent sur deux lignes et les informations secondaires se limitent à l’ancienneté, En cours ou Réponse à lire. Les changements de typographie et de palette sont documentés dans l’ADR 0004. Le scénario de navigation vérifie les menus, les ouvre réellement et capture leurs panneaux dans artifacts/menu-*.png.


## Retrait du débogage — 9 décembre 2026

À la demande de l’utilisateur, le menu Débogage, les commandes de démarrage et les raccourcis F5/F9/F10/F11 sont retirés. La fenêtre des outils ne présente plus que Recherche et Git, sans onglet Débogage ni initialisation de ses configurations. Les repères de débogage ne sont plus installés dans l’éditeur. Les composants de protocole et les préférences persistées restent compatibles ; aucun fichier de configuration utilisateur n’est supprimé.


## Retrait de la gestion des émulateurs Android — 9 décembre 2026

La vue Appareils Android, son entrée de menu, Ctrl+Maj+D, le modèle de vue de gestion et son instanciation sont retirés à la demande de l’utilisateur. Cubane n’effectue plus de détection, de lancement, de suivi périodique ni d’arrêt d’émulateur et ne présente plus la question associée à la fermeture. Les anciens réglages restent compatibles sans être utilisés ; aucun SDK, AVD ni fichier utilisateur n’est supprimé. L’explorateur des projets Android reste indépendant et conservé.


## Colonne inspirée de la référence — 9 décembre 2026

La nouvelle référence porte sur la liste gauche : bouton de création pleine largeur, champ de recherche compact et groupes de projets encadrés, avec en-tête discret, compteur réel et chevron à droite. Chaque groupe conserve son organisation par sections et sous-sections. Les lignes sont compactes et la sélection utilise la surface du thème. Le point signalant une réponse non lue est toujours accompagné d’un texte, sans inventer de résultat terminé pour les tours dont l’issue n’est pas connue. Les actions de création par projet et de conversation enfant passent par les menus contextuels existants.

La référence inspire la structure, sans forcer une palette violette ni ajouter de comptes, d’indicateurs de branches ou de fonctionnalités fictives. Les thèmes partagent une brosse de groupe dérivée de leurs surfaces. Les contextes et raccourcis de création restent inchangés. Validation par le scénario de navigation, captures dans les six thèmes et états de survol/pression/désactivation sur bureau invisible.


## Ordre stable et retrait des cartes — 9 décembre 2026

À la demande de l’utilisateur, les surfaces et contours des groupes de projets sont retirés. Le bouton de création pleine largeur et la recherche en haut restent inchangés.

La navigation utilise AgentSessionHierarchy.ForNavigation : création croissante parmi les conversations sœurs, avec identifiant comme départage stable ; sections et parenté conservent leur organisation. Updated, le titre et la sélection n’interviennent plus dans cet ordre. Le parcours Flatten générique conserve son contrat pour les autres usages. L’ouverture d’un projet ne le remet plus en tête des dossiers récents, et les reconstructions de la liste préservent la position de défilement après la mise en page, avec regroupement des rafraîchissements successifs.

Tests : changement d’activité et renommage, ordre de création, parenté et dates identiques dans Core. Le scénario de navigation vérifie aussi la sélection d’un second projet sans remontée, puis le tri et le défilement avec une longue liste de conversations dont l’ordre d’activité contredit celui de création. Profils et fichiers temporaires uniquement.


## Repères des titres — 9 décembre 2026

### Navigation pour listes chargées — 10 décembre 2026

### Accueil de lancement de tâche — 10 décembre 2026

Couleurs des bulles renforcées ensuite : teinte issue de l’accent pour l’utilisateur, jade pour les thèmes monochromes ; réponse IA neutre. Le texte utilisateur suit la palette tant que son contraste atteint 4,5:1, sinon un texte noir ou blanc est choisi selon le meilleur contraste. Contrastes utilisateur et IA contrôlés dans les six thèmes du scénario de navigation ; captures Argile, claire et Aurore inspectées. Les alignements, contenus et commandes restent inchangés.

Présentation en messagerie demandée ensuite : le Markdown des réponses est contenu dans une bulle à gauche, au rayon asymétrique et avec un fond/contour dérivés de la palette. Les demandes restent à droite ; les commandes et métadonnées des réponses sont sous la bulle. Le rendu Markdown existant est réutilisé sans modifier les messages stockés. Le scénario de navigation passe et les captures Argile à 1440 pixels et claires à 640 pixels ont été inspectées.

Les messages de modifications sont désormais repliés par défaut. Leur compteur devient un bouton avec chevron vectoriel, réutilisant l’état local IsExpanded du message. La liste et le bouton ouvrant la revue sont visibles seulement après dépliage. Les autres messages restent inchangés ; aucune donnée d’événement ni préférence de lecture n’est réécrite. Validation : historique chargé avec un événement FilesChangedEvent, état initial replié, affichage et repli via la commande liée, captures des deux états inspectées et scénario de navigation réussi.

Harmonisation suivante : Varela Round devient la police héritée de l’interface et des saisies, avec les mêmes replis système. Le code passe à Cascadia Mono, puis Consolas et DejaVu Sans Mono. Les raccourcis et données utilisateur restent inchangés. Les séparateurs horizontaux des sections sont retirés au profit des guides verticaux et des retraits existants.

Le contrôle VectorIcon centralise les anciennes commandes à symbole typographique, avec géométrie au trait, couleur héritée et libellés accessibles portés par les boutons. Il est utilisé aussi dans Documents, historique, aperçu, terminal et suivi des tâches. Le logo d’en-tête utilise le SVG existant. Les formats natifs d’icône Windows restent disponibles pour le système. Les anciens choix d’icône en émoji ne sont pas réécrits : leur affichage utilise le tracé par défaut ; le sélecteur ne propose désormais que des icônes vectorielles.

Validation Windows sur bureau invisible : 1 015 tests Core réussis, un ignoré ; scénarios Navigation, Documents, Historique et Activité réussis. Vérifications de la police de saisie et de code, absence de glyphes de commande dans la fenêtre principale, repli vectoriel des anciens choix et absence de séparateurs horizontaux. Captures inspectées en clair/sombre et différentes largeurs. Les états d’activité sont vérifiés avec des données de test isolées, sans tour CLI réel.

Finitions suivantes sur l’accueil revenu à sa disposition précédente : saisie plus aérée, bordures et focus dérivés de la palette du thème, sans bloc ou description supplémentaire. Un seul bouton trombone ouvre Fichier, Image et Inclure le fichier ouvert. L’inclusion automatique reste à sa valeur précédente ; sa présence est rappelée dans l’info-bulle du trombone. Les commandes existantes d’import et de retrait sont conservées. Les icônes de pièces jointes, envoi, arrêt, menus et retrait sont des géométries vectorielles.

Les titres des projets et sections utilisent la famille système Varela Round, disponible sur la machine Windows de validation, puis Nunito, Segoe UI ou sans-serif en repli. Aucun fichier de police système n’est redistribué. Les corps de conversation et le code conservent leurs polices. Validation : scénario UI sur bureau invisible, captures clair/sombre et Argile à plusieurs tailles, liens de commandes du menu, réglage bidirectionnel du fichier ouvert, import puis retrait d’un fichier sans suppression de sa source.

**Décision annulée à la demande de l’utilisateur.** Retour au titre centré, à la saisie et aux quatre raccourcis empilés, sans descriptions ni sous-titre. L’en-tête « Espace agents », le résumé et l’aperçu des sessions en parallèle sont retirés de cet accueil, ainsi que leur projection dédiée. Le suivi existant reste disponible dans les menus. Le bouton d’envoi retrouve sa flèche. Les informations de compte restent accessibles à la demande. Scénario de navigation réussi et captures clair/sombre inspectées aux largeurs 1440 et 640 pixels.

Le nouvel accueil quitte le titre centré et les quatre grandes suggestions empilées. Un en-tête aligné sur la saisie identifie l’espace des agents et son état réel. Le projet et le fournisseur sont nommés explicitement, l’envoi initial porte le libellé Lancer. Les suggestions conservent leurs commandes de préremplissage, sans envoi automatique ; elles sont réparties sur deux colonnes au-delà de 520 pixels disponibles et une en dessous. Les informations de compte sont dans un panneau accessible à la demande.

Un aperçu limité à trois sessions en cours est dérivé de WorkSessions au rafraîchissement existant. Aucun nouveau minuteur, fournisseur ni stockage n’est introduit. Chaque ligne affiche le projet, le titre et la tâche courante connue ; son bouton réutilise OpenWorkSessionCommand. Le suivi complet reste accessible par ShowAgentActivityCommand. Un état sans travaux ne crée pas de lignes fictives. Les conversations avec messages gardent le fil en plein espace et la saisie en bas.

Validation : scénario Windows sur bureau invisible et profil temporaire, captures clair/sombre aux largeurs 1440/900/640, suggestions sans envoi et accès direct aux sessions contrôlés. L’état avec plusieurs sessions utilise des fixtures de test isolées pour contrôler le rendu ; aucun tour CLI réel n’a été lancé pour cette validation.

Précision suivante : les sections de premier niveau sont désormais en retrait de 18 pixels depuis le projet, puis chaque sous-section ajoute 18 pixels. Les conversations ajoutent un cran sous leur section ; leur sélection respecte ce retrait. Les sections ont un filet supérieur de deux pixels et un titre gras, les sous-sections un filet inférieur fin et un repère vertical. Les guides des conversations sont droits, sans cadre fermé ni surface de groupe. Les icônes personnalisées sont conservées ; les icônes de dossier par défaut sont retirées des sections pour distinguer ces dernières des projets. Validation par le scénario de navigation et inspection des captures clair/sombre à 640 et 1440 pixels.

La nouvelle demande de conception remplace les cadres de titres par des bandeaux plats. Les chevrons sont alignés à gauche, avec des sections plus discrètes et des guides verticaux devant les conversations. Une conversation lue utilise une ligne ; les états En cours et Réponse à lire restent textuels. Le titre du projet devient une commande de repli, sans ouvrir de dossier dans l’éditeur ; cette ouverture reste dans le menu contextuel.

Les nouveaux projets sont repliés sauf contexte courant ou premier projet sans contexte. Les choix de repli existants restent conservés pendant la session. Le menu de liste permet de tout replier ou de déplier les projets. Les filtres Tout, À lire et En cours croisent la recherche, désormais étendue aux noms de sections et à leur chemin. Ils conservent les conversations parentes et les sections ancêtres des résultats, sans réordonner les éléments ni enregistrer de nouveaux replis. Les en-têtes remontent le nombre d’agents actifs ou de réponses à lire, sinon le total des conversations. L’état vide se réévalue lors d’un changement de lecture.

Validation Windows sur bureau invisible et profil temporaire : recherche de sous-section, filtres et ancêtres, retour aux replis antérieurs, repli global, ouverture et sélection sans réorganisation, défilement conservé après actualisation. Captures inspectées à 640/900/1440 pixels et scénario de 19 groupes avec 63 conversations.

Révision du 10 décembre : après essai, les cartes et sous-cartes sont retirées à la demande de l’utilisateur. La navigation reprend la liste filtrée existante ; la projection de conteneurs imbriqués est supprimée. Les titres de projet restent encadrés, les sections sont soulignées et les sous-sections indentées. Le bouton Nouvelle conversation, les replis, la recherche, le tri et le défilement restent conservés. Scénario de navigation réussi et captures inspectées en thèmes sombre et clair, à 1440 et 640 pixels.

Le contour et le fond de surface reviennent uniquement sur l’en-tête du projet, avec un rayon de 6 pixels. Le groupe de conversations reste sans carte. Sections et sous-sections partagent un filet horizontal inférieur d’un pixel dans la couleur de bordure du thème. Aucun changement de tri, de sélection ni de défilement. Le scénario de navigation inclut une sous-section afin d’inspecter les trois niveaux dans les captures.


## Évolution du 15 décembre 2026 — Volet Agents et raccourcis d'instructions

À la demande de l'utilisateur, un volet « Agents » apparaît à droite de la fenêtre, hors de la grille principale (ancré à droite, 290 pixels), sans changer les largeurs mémorisées des autres panneaux. Il s'ouvre seul quand au moins deux agents travaillent en même temps : sessions vivantes dont un tour tourne et sous-agents en cours (outil Agent/Task). Il reste ouvert tant qu'un agent travaille, se ferme quand tous ont fini, et la fermeture manuelle tient jusqu'à ce qu'un agent de plus démarre. Les données viennent du suivi existant (AgentWork) : consigne du dernier tour ou du sous-agent, tâche en cours et douze dernières actions au plus ; rien n'est supposé au-delà du flux de la CLI. Un clic montre ce détail et permet d'ouvrir la conversation concernée.

La zone de saisie affiche des raccourcis vers les fichiers d'instructions du dossier de travail (AgentConfigurationCatalog.InstructionShortcuts, testé dans Core) : ceux du fournisseur choisi, le premier toujours proposé, puis ceux des autres agents déjà présents. Un fichier existant s'ouvre dans l'éditeur ordinaire ; un fichier absent n'est créé qu'après confirmation, avec le modèle du catalogue et en mode CreateNew (aucun écrasement). Validation à l'écran non effectuée au moment de l'écriture.

