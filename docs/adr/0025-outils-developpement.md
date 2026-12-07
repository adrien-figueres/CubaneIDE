# ADR 0025 — Navigation avancée, Git local et débogage

- Statut : acceptée, implémentée.
- Date : 2 décembre 2026.
- Contexte : cinquième étape du parcours IDE, après comparaison, restauration, suivi en direct et vérifications des tours IA. Distincte de l'étape automatisation du planning initial.

## Décision

Conserver les protocoles et la logique testable dans Core : recherche textuelle, Git par processus sans shell, extensions du client LSP et client DAP autonome. L'application présente une fenêtre Outils de développement liée au projet et les actions LSP dans l'éditeur. Aucun service externe n'est installé automatiquement. Les outils restent utilisables indépendamment d'un fournisseur IA.

## Recherche et modifications LSP

`ProjectTextSearch` parcourt les fichiers disque sans suivre les liens, ignore les dossiers générés connus et les binaires, recherche une chaîne littérale ligne par ligne et rend des positions UTF-16. Plafonds : 20 000 fichiers, 500 résultats, 512 Kio par fichier ; état partiel explicite. Les résultats s'ouvrent à la position trouvée.

Le client LSP négocie références, symboles du document, renommage, corrections et résolution des corrections. Il accepte seulement des éditions textuelles locales, bornées à 200 fichiers et 10 000 modifications ; opérations de création/déplacement/suppression et commandes de serveur refusées. L'application impose le projet ouvert, vérifie les versions, les plages et chevauchements, puis présente Avant/Après. Après confirmation, elle vérifie tous les états, ouvre tous les documents nécessaires et les revérifie avant de modifier les tampons. Aucun enregistrement automatique ; un groupe d'annulation par fichier. Prévisualisation bornée : 512 K caractères par document et deux millions de caractères avant/après au total. Les fonctions effectives restent celles annoncées par le serveur.

## Git local

`GitRepository` appelle Git avec une liste d'arguments, sans shell, sans demande interactive, avec délai de 60 s et sorties bornées. L'état utilise porcelain v1 avec délimiteurs NUL, y compris les renommages. Les différences désactivent les outils externes et textconv. Aucun dépôt n'est créé automatiquement dans un projet utilisateur.

La vue montre racine réelle du dépôt, branche, différences travail/index, préparation/retrait d'un fichier, commit local et branches locales. Un retrait avant le premier commit conserve le fichier de travail. Le commit refuse les conflits et un index différent de l'empreinte relue. Les changements de branche sont confirmés et jamais forcés ; les tampons non enregistrés les bloquent. Un agent actif dans le dépôt bloque les écritures depuis cette vue. Les conflits restent à éditer manuellement avant préparation. Pas de push/pull, reset, clean ou résolution automatique. Les courses avec un outil externe restent possibles : ces contrôles ne constituent pas une isolation du dépôt.

## Débogage

`DapConnection` implémente le cadrage Content-Length et les identifiants de requêtes DAP, distincts de JSON-RPC. Délai de requête : 45 s ; messages limités à 8 Mio. Les requêtes inverses telles que runInTerminal sont refusées explicitement. `DebugSession` gère initialize, lancement/attachement en attente, initialized, points d'arrêt, configurationDone si annoncé, puis achèvement du lancement. Un événement stopped rapide ne peut pas être remplacé par l'état running d'une requête qui termine plus tard.

`.cubane/debug.json` version 1 contient jusqu'à 30 configurations (512 Kio maximum) : commande d'adaptateur stdio, arguments, launch/attach et objet de configuration propre à l'adaptateur. Le modèle utilise CreateNew pour préserver un fichier existant ; `${workspaceFolder}` est remplacé récursivement. Aucun autre fichier de configuration IDE n'est importé. Ni adaptateur, ni compilation, ni console interactive externe ne sont fournis.

Les points d'arrêt persistent dans les préférences par projet. Numéro demandé et état confirmé/non confirmé sont distincts ; les points ne suivent pas automatiquement les insertions de lignes. L'éditeur colore points et ligne d'exécution. La vue propose fils d'exécution, 100 cadres de pile, 100 portées, 500 variables par chargement et exploration de leurs enfants, pause, reprise et pas à pas. Console bornée à 120 000 caractères avec masquage des secrets reconnus. Les lectures anciennes de pile/variables sont invalidées à la reprise. La fermeture déconnecte la session ; pour launch elle demande la terminaison du programme, pour attach elle demande de le préserver. L'adaptateur est arrêté en dernier recours. Enregistrement des tampons et fin des agents actifs requis avant démarrage ; cela ne prévient pas une modification ultérieure par une autre application.

## Validation

Compilation WSL : aucune erreur ni avertissement. Tests Core Windows sur bureau invisible et WSL : 894 réussis, 1 ignoré. Couverture ajoutée : recherche et bornes, éditions LSP strictes, négociation et échanges avancés avec serveur factice, vrais dépôts Git temporaires (Unicode, premier index, commit, index devenu ancien, branches, conflits), configuration DAP sans écrasement, protocole DAP avec faux adaptateur (ordre de démarrage, annulation, requête inverse refusée, événements rapides).

`tools/DeveloperToolsSmoke` utilise une configuration et un projet temporaires, sur bureau Windows invisible. Il vérifie annulation/application/Undo/conflit d'une prévisualisation sur deux fichiers sans écriture disque, recherche, index et commit Git réel, accès depuis le menu principal et réouverture des points d'arrêt. Avec Python 3.12 et l'adaptateur debugpy installé localement, il vérifie un point confirmé, pile et variable 41 puis 42 après un pas, reprise, arrêt et repères d'éditeur. Captures inspectées : `artifacts/developer-search.png`, `developer-git.png`, `developer-debug-editor.png`, `developer-debug-{Dark,Light}-{1080,640}.png`. Le programme de recette reçoit les deux chemins installés en arguments ; aucun chemin personnel n'est imposé dans l'application. Aucun autre adaptateur réel, serveur LSP réel ou affichage Linux natif validé à cette étape.

## Références

- [Debug Adapter Protocol](https://microsoft.github.io/debug-adapter-protocol/overview)
- [Schéma officiel DAP](https://github.com/microsoft/debug-adapter-protocol/blob/main/debugAdapterProtocol.json)
- [Language Server Protocol 3.17](https://microsoft.github.io/language-server-protocol/specifications/lsp/3.17/specification/)
