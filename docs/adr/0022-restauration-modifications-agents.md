# ADR 0022 — Relecture et restauration des interventions IA

- Statut : acceptée, implémentée.
- Date : 2 décembre 2026.
- Contexte : deuxième étape validée par l'utilisateur après la comparaison des fichiers (ADR 0020), sans dépendance à Git.

## Décisions

`ProjectSnapshot` retient aussi les octets exacts des fichiers texte admissibles. La limite reste 512 Kio par fichier et le budget de 16 Mio par relevé/dossier compte désormais les octets et les caractères UTF-16 conservés. Une copie exacte n'est utilisable que si le texte n'est pas modifié par le masquage heuristique des secrets. Sinon la comparaison reste disponible, avec une explication d'indisponibilité du retour arrière.

`ChangeRestoreStore` (Core, sans interface) enregistre les états avant/après des seuls fichiers changés dans des points distincts du JSON de conversation. Les points conservent chemin, dossier capturé, session et date. La conversation contient seulement leur identifiant. Les octets sont représentés en base64 dans des fichiers JSON locaux non chiffrés sous `agents/restore-points`, sans passage par le masquage et sans inclusion des octets dans les exports. Les secrets reconnus et contenus non textuels sont refusés à la capture, au chargement et lors de la lecture de l'état actuel. Cette mesure est heuristique, elle ne garantit pas l'absence de tout secret. Sous Unix, le dossier est restreint au propriétaire (700), les points à 600 ; sous Windows les permissions héritées du dossier de configuration s'appliquent.

Les points persistent avec l'historique activé et sont supprimés avec la conversation ou son expiration par la limite existante de sessions. Historique désactivé : magasin en mémoire attaché à la session. Le stockage est plafonné à 256 Mio, sans suppression automatique de points pour faire de la place ; un refus de capture est signalé sur le fichier concerné. Les copies de secours sont soumises à la même limite et leur échec empêche la mutation du projet. Les points sont créés après le relevé final du tour (y compris les interruptions prises en charge par `AgentSession`) : pas de garantie de récupération du tour en cours après un arrêt brutal avant ce relevé.

## Parcours utilisateur

- **Conserver ces modifications** mémorise la date de relecture, sans écrire dans le projet.
- **Restaurer le fichier…** rétablit les octets avant le tour, propose la suppression d'un fichier créé, ou recrée un fichier supprimé. L'état actuel doit correspondre exactement à l'état après le tour. Un fichier recréé depuis une suppression n'est jamais écrasé implicitement.
- **Restaurer le bloc…** sélectionne une suite contiguë de lignes ajoutées/supprimées. Le plan compare l'état après le tour à l'état actuel pour décaler le bloc selon les changements ultérieurs distincts. Un chevauchement ou une insertion ambiguë à sa frontière est refusé. Pas de recherche aveugle d'un texte identique ; les positions proviennent des comparaisons. L'encodage doit être identique dans les états avant/après/actuel pour une restauration par bloc. Les fins de ligne et l'absence de saut final sont conservées.
- **Prévisualisation** montre Actuel et Résultat proposé en lecture seule. La fermeture ou Annuler n'écrit rien. La confirmation explicite est requise pour restaurer, recréer et supprimer ; le contenu actuel est revérifié ensuite.
- **Copie de secours** : avant chaque écriture/suppression, un nouveau point sauvegarde l'état actuel et le résultat prévu. Une seconde vérification suit la sauvegarde. Les écritures passent par `AtomicFile`, les suppressions par `File.Delete` après contrôles. Les permissions Unix existantes sont conservées pour un remplacement ; une recréation utilise 600 (les permissions et autres métadonnées historiques ne sont pas restaurées).
- **Annuler une restauration…** liste les copies de secours de ce point et prépare leur restauration, avec les mêmes vérifications et la même confirmation. Les copies préparées mais non validées restent accessibles après une interruption ; leur utilisation reste conditionnée à la correspondance de l'état disque.

## Protections et limites

La fenêtre de consultation reste attachée au magasin de sa session lors de son ouverture. Les opérations refusent un tampon non enregistré et toute session Cubane active dans le dossier, avant et après la confirmation. Le service vérifie que le chemin reste dans le dossier capturé et refuse liens symboliques/jonctions dans ses parents. Après opération, l'application revérifie les documents ouverts selon le mécanisme de modifications externes existant. Les comparaisons historiques du tour ne sont pas modifiées par une restauration.

Il n'y a pas d'isolation forte contre les processus externes : les vérifications réduisent les courses mais ne verrouillent pas les écritures d'une autre application entre la dernière vérification et le remplacement. Une erreur pendant/après mutation est signalée comme potentiellement partielle, avec la copie de secours accessible. Les très gros blocs peuvent être regroupés par le repli borné de `LineComparison` ; une restauration par bloc sera alors plus large, ou un conflit sera refusé par prudence. Les anciens tours sans point exact ne sont pas convertis à partir du texte masqué.

## Validation

Résultats au 02/12/2026 : compilation WSL sans avertissement ni erreur ; 833 tests réussis et 1 ignoré sous WSL et sous Windows (bureau invisible). Scénario d'interface Windows réussi, captures clair/sombre à 1100/640 inspectées.

Tests Core : sauvegarde/reprise, encodages et fins de ligne exacts, création/suppression et annulation, état modifié pendant la confirmation, préservation d'éditions ultérieures disjointes, refus des chevauchements, insertions/suppressions et sauts finaux, refus des secrets/binaires, fichier recréé, chemins externes/liens, suppression de l'historique et intégration des points aux sessions.

`tools/ChangesSmoke` vérifie dans les vrais contrôles Avalonia : prévisualisation sans écriture, annulation, garde du brouillon, restauration de bloc après confirmation, annulation d'une restauration, décision de conserver et captures clair/sombre à 1100/640. Un projet et une configuration temporaires sont utilisés sur bureau Windows invisible. Les captures sont dans `artifacts/restoration-*.png`. Aucune CLI réelle ni quota fournisseur n'est utilisé. Interface Linux native non vérifiée.
