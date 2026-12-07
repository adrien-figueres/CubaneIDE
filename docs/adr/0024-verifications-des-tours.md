# ADR 0024 — Compilations, tests et diagnostics associés aux tours d'agents

- Statut : acceptée, implémentée.
- Date : 2 décembre 2026.
- Contexte : quatrième étape validée après comparaison, restauration et suivi en direct, pour vérifier les résultats sans quitter Cubane.

## Identité et persistance

Les nouvelles demandes `UserPromptEvent` portent un `TurnId` stable. Pour un ancien historique, une clé déterministe fondée sur sa position et sa date est reconstruite sans réécriture préalable. `TurnVerificationEvent` relie chaque état d'un contrôle à cette identité. Les résultats successifs d'un même contrôle ont un identifiant commun ; seule la dernière version est présentée. Une vérification attachée à un ancien tour ne devient pas un résultat du dernier tour affiché.

Les résultats partagent le stockage, le masquage et la rétention de la conversation. Historique désactivé : conservation en mémoire uniquement. Un état « en cours » enregistré avant un arrêt de Cubane est présenté comme fin non confirmée à la réouverture. Les exports de conversation incluent les résultats selon l'option des bilans de tours (données complètes en JSON, référence de tour et résumé en Markdown).

Les fenêtres Vérifications et Modifications gardent la session source en mémoire jusqu'à leur fermeture. Rejoindre à nouveau cette conversation utilise le même objet ; son historique n'est pas écrasé par une ancienne copie détenue par une fenêtre. La suppression de la conversation ou du projet est refusée tant que ces vues sont ouvertes. Les écritures de session et du magasin partagé sont sérialisées ; la sérialisation des événements reste sur le contexte appelant.

## Exécution observée par Cubane

La fenêtre est accessible depuis la carte d'activité d'un tour terminé et depuis son bilan Modifications. Elle charge les commandes Build/Test des dossiers principal et associés, via `ProjectCommands`. Nom, commande, source et dossier sont visibles avant le bouton Exécuter ; rien n'est exécuté automatiquement. Une commande dont le dossier d'exécution sort du projet sélectionné est refusée dans cette vue. Les agents actifs et tampons non enregistrés du projet sont vérifiés avant le lancement et après la préparation ; les commandes portent sur le disque.

`VerificationRunner` dans Core réutilise `CommandRun`, avec un abonné de sortie installé avant le démarrage du processus : les commandes très courtes ne perdent pas leurs premières lignes. La fin de lecture des sorties standard/erreur est attendue avant de publier le résultat. Le contrôle conserve commande, dossier, date, code de sortie, durée, résultat (réussi, échec, arrêté ou non confirmé), journal et diagnostics. Arrêter utilise l'arrêt d'arbre existant de `CommandRun`. Fermer la vue pendant un contrôle demande son arrêt ; aucune exécution n'est transformée en réussite par l'arrêt.

Le journal retient ses 64 000 premiers et 64 000 derniers caractères, avec indication de troncature. Chaque ligne est bornée à 20 000 caractères pour cette capture, et les secrets reconnus sont masqués avant présentation/persistance. Les diagnostics sont extraits au fil des lignes, y compris au-delà du début du journal conservé, dédupliqués et plafonnés à 200. Deux familles sont prises en charge : formats .NET/TypeScript `chemin(ligne,colonne): error/warning` et formats à deux-points `chemin:ligne[:colonne]: error/warning`. Les formats inconnus restent dans le journal ; cette étape n'est pas un explorateur complet de tests ni une mesure de couverture.

## Annonces CLI et diagnostics LSP

Les commandes simples reconnues de compilation/tests/contrôles dans les événements d'outils apparaissent séparément avec source CLI. La reconnaissance est volontairement limitée aux formes connues (dotnet, cargo, go, npm/pnpm/bun/yarn, Gradle, pytest, cmake) et refuse les compositions de shell et enveloppes ambiguës. Aucune commande n'est extraite du texte rédigé par l'agent. Le code de sortie est conservé depuis les champs structurés de Codex et, lorsqu'il existe et correspond à un unique résultat, de Claude Code. Sans code structuré, un résultat sans erreur déclarée reste non confirmé ; le texte « tests réussis » n'est jamais suffisant.

Le bouton Capturer les diagnostics LSP conserve un instantané des problèmes actuellement disponibles pour les documents suivis dans le dossier choisi. Il ne relance aucun serveur, ne force pas l'analyse des fichiers fermés, et peut refléter un tampon non enregistré. Il est donc toujours marqué partiel, sans verdict global de succès. Le bouton d'un diagnostic ne navigue que dans les dossiers de la conversation.

## État du code vérifié

Avant la commande, les fichiers de son tour sont comparés aux captures après intervention (empreintes disponibles et existence/suppression). Le résultat indique correspondance, différence préalable ou état inconnu. L'absence de capture n'est pas présentée comme une correspondance.

Des empreintes du projet suivi sont calculées avant et après le contrôle ; la durée inclut ces relevés. Elles comprennent chemins, tailles, dates et empreintes de contenu disponibles. Un changement pendant l'exécution est signalé. À la sélection/actualisation d'un résultat, l'empreinte conservée est comparée à un nouveau relevé daté ; un changement rend le résultat ancien. Le constat est daté et ne reste pas une preuve de fraîcheur après de nouvelles éditions.

Les exclusions et plafonds de `ProjectSnapshot` s'appliquent (50 000 fichiers, empreinte du contenu jusqu'à 512 Kio ; taille/date au-delà). Les éléments sans empreinte ou les relevés incomplets marquent le périmètre partiel. Les fichiers générés exclus, liens et changements transitoires annulés entre les deux relevés peuvent échapper à la détection. Le projet n'est pas isolé contre une autre application ou un agent qui démarre ensuite. Un code zéro atteste la fin sans échec de cette commande sur cet état suivi ; il ne prouve ni l'exécution d'un nombre de tests, ni leur couverture, ni l'absence globale d'erreurs.

## Validation

Résultats au 02/12/2026 : compilation WSL sans avertissement ni erreur ; 885 tests réussis et 1 ignoré sous WSL et sous Windows (bureau invisible). Scénario d'interface réussi et captures clair/sombre à 1040/640 inspectées.

Tests Core : formats et positions des diagnostics, reconnaissance prudente des commandes CLI, résultats sans code non confirmés, codes structurés Claude/Codex, association à un ancien tour, identités anciennes et réouverture, persistance, comparaison des fichiers et empreintes y compris à taille/date identiques, commandes très courtes avec dernière ligne et code de sortie, arrêt, échec de démarrage, masquage, modifications pendant exécution, journal borné avec diagnostic dans sa fin et durée de rétention des sessions.

`tools/VerificationSmoke` utilise les vrais contrôles Avalonia sur bureau Windows invisible, avec projet et configuration temporaires. Il exécute seulement des commandes de simulation locales (echo, code d'échec et commande arrêtée), sans fournisseur IA ni quota : accès depuis le tour et depuis Modifications, succès/échec/arrêt, diagnostic ouvrable, changement et retour de conversation avec session source conservée, brouillon protégé, instantané LSP partiel, résultat ancien, persistance et captures clair/sombre à 1040/640 (`artifacts/verification-*.png`). Ces captures sont inspectées. Interface Linux native et compilateurs/serveurs réels de tous les langages non vérifiés.
