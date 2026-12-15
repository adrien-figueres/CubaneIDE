# ADR 0032 — Chargements des dossiers et conversations

- **Statut** : acceptée et implémentée
- **Date** : 4 décembre 2026

## Contexte

L’ouverture des dossiers et conversations souffrait de lectures disque synchrones. Chaque reconstruction des projets relisait et désérialisait tous les événements de chaque historique pour chacun des projets, puis jetait ces événements. L’explorateur reconstruisait ses enfants et relisait récursivement les branches ouvertes lors de changements locaux.

## Décision

- `AgentHistoryStore.List` lit uniquement les propriétés de l’en-tête avec un contrat JSON qui ignore `Events`. Les lectures utilisent un flux, sans chaîne contenant le fichier complet. Le format persistant reste inchangé et `Load`/`LoadAll` conservent les échanges complets pour la reprise, l’export et les statistiques.
- Cache d’en-têtes par instance, protégé par verrou, invalidé sur taille/date du fichier et après chaque enregistrement réussi. Les entrées disparues sont retirées. Chaque résultat est une copie indépendante ; modifier une liste ne modifie pas le cache. Une modification externe préservant exactement taille et date ne peut pas être détectée par ce cache.
- La reconstruction des projets attend un unique relevé de tous les en-têtes en arrière-plan puis les répartit par projet. Les demandes rapprochées sont regroupées. La liste de sessions et le titre du parent lisent également les en-têtes en arrière-plan.
- L’ouverture d’une conversation lit son historique hors du fil graphique. Un compteur ignore une lecture dépassée par une sélection plus récente ou une nouvelle session. Les agents déjà actifs gardent leur fonctionnement. Le fil reste reconstruit intégralement, avec une seule notification finale à sa collection pour éviter de créer les contrôles pendant les états intermédiaires.
- Les enfants de l’explorateur, physiques ou Android, sont lus en arrière-plan. Les chargements simultanés d’un même nœud sont regroupés et un signal disque reçu pendant une lecture provoque une nouvelle lecture ensuite. Les nœuds inchangés sont réutilisés ; un changement local ne relit pas toutes les branches ouvertes. L’actualisation manuelle garde son parcours des branches ouvertes.
- Une jauge indéterminée et un libellé français apparaissent dans la barre d’état à droite pendant les opérations. Chaque opération possède sa portée ; sa fin ne masque pas une autre opération encore active. Aucun pourcentage artificiel ni attente minimale.

## Validation

- `dotnet build` et `dotnet test` sur bureau Windows invisible : 1 008 tests réussis, un ignoré. Tests de non-régression des en-têtes : événements non désérialisés, conservation du chargement complet, isolation du cache, enregistrement sans changement de date d’activité, modification externe, suppression, filtres, parenté et fichiers JSON illisibles.
- `tools/LoadingSmoke` : historique synthétique de 20 conversations et 40 tours chacune, restitution de tous les messages, dernière sélection prioritaire, nouvelle session protégée d’une lecture précédente, chargement de 1 000 fichiers, conservation d’une branche ouverte, opérations simultanées et jauge à 1280/640 pixels. Configurations et fichiers temporaires, aucun historique utilisateur utilisé.
- Mesure indicative sur ce scénario : historique complet 25,5 ms / 4 014 Kio alloués ; en-têtes à froid 10,9 ms / 115 Kio ; cache 0,2 ms / 18 Kio. Mesures du même processus, non représentatives de tous les disques ni de tous les historiques.
- `tools/LayoutSmoke` adapté aux lectures asynchrones : dispositions 1440/1280/760/640, projection Android et branches conservées. Captures dans `artifacts/loading-smoke-*.png`.
- WSL refusé par l’environnement (`Wsl/E_ACCESSDENIED`) ; validation effectuée sous Windows sur bureau invisible. Interface Linux native non vérifiée.

## Évolution du 13 décembre 2026

La liste des messages utilise un panneau virtualisé. Le modèle garde tous les messages de la conversation ouverte. Avalonia crée les contrôles proches de la zone visible et les réutilise au défilement. Les miniatures sont décodées à leur première consultation. Les détails repliés ne fournissent leurs lignes à la vue qu’au dépliage. Le suivi du bas du fil tient compte des variations de hauteur estimée pendant la remontée. À la réouverture, les vérifications sont regroupées par tour en un passage pour éviter de rescanner la conversation à chaque résultat d’outil.

Le suivi de lecture et les statistiques partagent un cache de résumés par fichier. Il contient les données de consommation des tours et la dernière réponse ou erreur, sans les corps des messages. Le cache est invalidé à l’enregistrement, ou par une modification externe de taille ou de date. Les sessions en mémoire sont prioritaires. Le rapport détaillé et son minuteur sont actifs uniquement pendant la consultation du panneau de consommation.

La lecture des préférences démarre pendant le premier rendu de l’écran de démarrage. La détection des exécutables et la vérification des dossiers récents lors du rafraîchissement des projets passent en arrière-plan. Les éditeurs du terminal et de la sortie sont créés à la première ouverture de chaque onglet. Le premier shell attend l’affichage du terminal. Après ce premier lancement, les changements de projet conservent le comportement précédent.

## Limites

La conversation ouverte reste désérialisée en entier. Le rendu Markdown des messages visibles et la création de leurs contrôles restent sur le fil graphique. Un très long message peut donc encore demander du temps à l’affichage. Les lectures disque engagées sont ignorées si obsolètes mais ne sont pas interrompues. Aucun changement de format ni migration des données.

## Évolution du 15 décembre 2026

Le fil virtualisé choisit un modèle adapté à chaque ligne. Les messages utilisateur, réponses, activités, fins de tour et avis ne construisent plus les contrôles des quatre autres catégories. Les événements et la reprise de session restent inchangés.
