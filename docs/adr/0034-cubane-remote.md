# ADR 0034 — Cubane Remote : état des conversations et envoi de messages

- Date : 23 décembre 2026.
- Statut : acceptée.

## Besoin

Cubane Remote ne faisait que lire l'historique. L'utilisateur veut voir quelles conversations sont en cours et y écrire depuis le navigateur.

## Décision

L'IDE reste le seul à lancer les agents et à écrire l'historique. Un tour lancé par le serveur Web aurait donné deux auteurs au même fichier : l'IDE garde ses conversations en mémoire et réécrit le fichier entier, ce qui aurait effacé des échanges. Il aurait aussi contourné les autorisations de dossiers et le signalement des travaux concurrents.

L'échange passe par des fichiers dans `agents/remote/` du profil (`RemoteChannel`, dans Core) :

- `state.json`, écrit par l'IDE quand un tour change ou toutes les 10 secondes : tours en cours, messages en file, suites données aux 50 derniers messages. Au-delà de 30 secondes sans publication, l'IDE est considéré comme fermé. Le fichier est supprimé à la fermeture.
- `inbox/<id>.json`, déposé par le serveur. L'IDE le supprime avant de lancer le tour, donc un message n'est jamais lancé deux fois. Un message de plus de 30 secondes est refusé, pour ne pas partir au démarrage suivant.
- `host.lock`, qui réserve ce rôle à une seule instance de l'IDE par profil.

Des fichiers plutôt qu'un port ou un canal nommé : le serveur désigne déjà chaque appareil par son profil, sur Windows comme sur Linux, y compris par un montage.

L'IDE envoie le message par la file d'attente existante, sans changer la conversation affichée ni ouvrir de fenêtre. Les accords demandés d'habitude à l'écran sont traités ainsi : dossier non autorisé, refus ; agent concurrent ou mode étendu, confirmation dans la page puis second envoi.

Le Markdown est analysé par `Cubane.Core.Text.Markdown`, comme dans l'IDE. Le serveur transmet une structure, jamais du HTML, et la page crée ses éléments avec du texte brut. Les adresses autres que web et messagerie ne deviennent pas des liens.

## Sécurité

Un envoi peut faire exécuter des commandes par un agent. Le serveur écoute sur la boucle locale, vérifie l'hôte demandé et exige une origine identique pour les envois, ce qui écarte les autres sites ouverts dans le navigateur. Il n'y a pas de compte : un programme local peut envoyer un message. L'accès réseau, le compte et HTTPS sont décrits dans l'ADR 0035.

## Limites

- La réponse apparaît à la fin du tour, quand l'IDE enregistre l'historique.
- Pas de création de conversation, de pièce jointe ni d'arrêt d'un tour depuis la page.
- Un message en file est perdu si l'IDE est fermé avant la fin du tour, comme pour un message écrit dans l'IDE.

## Validation

Tests Core du canal. `tools/RemoteSmoke` relie le vrai IDE, le vrai serveur et un faux agent sur un profil temporaire : envoi, file, confirmation, refus, origine, ouverture de la conversation pendant un tour et historique final. La page a été pilotée dans Edge sans fenêtre à 1450 et 390 pixels. Le 24 décembre 2026, `RemoteSmoke … reel` a envoyé deux messages au vrai Claude Code : réponses enregistrées et affichées, conversation reprise. Les autres CLI n'ont pas été essayées par ce canal.
