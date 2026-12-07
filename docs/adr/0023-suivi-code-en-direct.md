# ADR 0023 — Activité du code et constats disque en direct

- Statut : acceptée, implémentée.
- Date : 2 décembre 2026.
- Contexte : troisième étape validée après comparaison et restauration des interventions IA, afin de voir ce qui se passe pendant le tour.

## Normalisation et sources

`AgentCodeActions` dans Core convertit uniquement les champs structurés connus : Read, Edit/MultiEdit/NotebookEdit, Write, Bash/Commande, Grep/Glob, et les éléments `file_change` de Codex. L'entrée d'un shell n'est jamais analysée pour annoncer des effets de fichiers ; Write n'est pas assimilé à une création. Une action inconnue ou une entrée malformée n'invente pas de cible. Cent cibles au plus sont retenues pour un élément Codex.

Les événements existants `ToolCallEvent`/`ToolResultEvent` restent compatibles. `ToolResultEvent.CodeActions` ajoute facultativement les cibles finales de Codex. Les nouvelles mises à jour `CodeActionProgressEvent` rapportent les changements de cibles pendant `item.updated`, en évitant les répétitions identiques. Les cibles finales remplacent les cibles provisoires de cette action. Les résultats restent des déclarations du fournisseur ; ils ne prouvent pas la modification du disque.

`AgentCodeActivity` est un réducteur incrémental par tour, reconstruit lors du chargement d'une session. Il distingue les sources CLI, Disque, Concurrence et Bilan, les états en cours/terminé/échec selon la CLI, fin non confirmée et constat local. À la fin du tour, une action sans résultat n'est plus présentée comme active. La référence du sous-agent est conservée lorsque la CLI transmet son parent. Les anciens historiques alimentent le suivi à partir des entrées d'outils existantes.

## Surveillance locale

`LiveFileMonitor` observe les dossiers suivis avec `FileSystemWatcher`, sans interface et sans écrire dans le projet. Les notifications ne sont que des déclencheurs : les chemins regroupés sont relus en tâche de fond et comparés à leur état précédent ou au relevé initial. Empreinte SHA-256 pour les fichiers de 512 Kio au plus, taille/date pour les autres ; aucune lecture non bornée de gros fichier. Les octets temporaires sont empruntés à un pool et effacés à la restitution. Les exclusions des relevés, les liens de sous-dossiers et les dossiers sont ignorés.

La session multiplexe la lecture du fournisseur avec un réveil d'environ 500 ms : des observations remontent même lorsqu'une CLI reste silencieuse, sans lancer une deuxième lecture de son flux et sans interrompre une réponse textuelle progressive. En cas d'annulation, la lecture en cours est attendue avant sa libération. Les observateurs sont arrêtés et vidés avant le relevé final, puis libérés. Le fournisseur reçoit toujours son jeton d'annulation habituel.

Limites : 1 024 chemins en attente, 2 000 états locaux retenus et 256 observations émises par tour. Dépassement, indisponibilité, lecture impossible ou perte de notifications produisent une indication de suivi partiel. Une origine initiale inconnue/tronquée ne permet pas d'affirmer une création. Les notifications ne sont ni atomiques ni garanties : déplacements de dossiers, changements très rapides et états intermédiaires peuvent n'apparaître qu'au bilan final. Aucun constat disque n'est une preuve de l'auteur ; les sessions concurrentes connues sont mentionnées en excluant la session observée elle-même. Le suivi disque dépend de `AgentTrackFileChanges`, tandis que les annonces CLI restent disponibles indépendamment.

Le relevé final de l'ADR 0020 complète ces événements. Un bilan vide est aussi émis lorsqu'il y a eu des observations pendant le tour : des changements intermédiaires ont pu être annulés. Les lignes historiques de constats restent distinctes de ce bilan.

## Concurrence

`WorkspaceActivity` retient au plus 1 000 chemins déclarés par session active. Les chemins sont résolus depuis le dossier principal et limités aux dossiers effectivement transmis pour ce tour. Les lectures seules ne provoquent pas d'alerte ; deux ciblages dont au moins un annonce une écriture en provoquent une. Le signal est conservé pour les deux sessions, y compris si l'autre se termine avant le prochain réveil. Les messages sont dédupliqués par chemin et ensemble de sessions. Il s'agit d'un chevauchement de cibles au cours de tours concurrents, pas d'une preuve d'écritures simultanées ; les verrous, worktrees et espaces isolés ne sont pas ajoutés.

## Interface et persistance

La carte « Activité du code » apparaît sous l'activité de chaque tour sans développer le volet d'outils. Elle affiche les six derniers éléments et permet d'en consulter jusqu'à 200, avec indication du plafonnement. Une alerte de concurrence reste rappelée dans l'en-tête même si sa ligne ancienne sort de la liste. Les erreurs et alertes ont aussi des libellés, sans dépendance à la couleur. Les résumés sont masqués avec les règles existantes avant affichage. Un bouton Code permet une navigation en lecture vers un fichier des dossiers de la conversation ; la position est celle annoncée et peut être ancienne. Aucun changement de code n'est déclenché par cette carte.

Les observations locales, les alertes et les mises à jour structurées sont des événements JSON polymorphes facultatifs dans l'historique existant, soumis au même masquage et aux mêmes options de stockage. Les exports JSON/Markdown respectent les options fichiers/outils. Les points de restauration et les comparaisons exactes des étapes précédentes restent disponibles depuis le bilan final. Après changement de session ou réouverture, les événements reçus sont rejoués, sans ressusciter une action terminée comme active.

## Validation

Résultats au 02/12/2026 : compilation WSL sans avertissement ni erreur ; 860 tests réussis et 1 ignoré sous WSL et sous Windows (bureau invisible). Scénario d'interface réussi et captures clair/sombre à 1100/640 inspectées.

Tests Core : normalisation, entrées malformées, absence d'inférence des commandes, cibles Codex progressives/finales et échecs, résultats dédupliqués, sous-agents, états non confirmés, séparation des sources, limites et bilan vide, avertissements persistants, conflits lecture/écriture aux deux côtés, aller-retour JSON et anciens événements, constat disque pendant un fournisseur silencieux, annulation et libération du flux, notifications regroupées et exclusions, deux sessions silencieuses alertées avant leur fin.

`tools/LiveActivitySmoke` utilise les vrais contrôles Avalonia avec un projet et des préférences temporaires, exclusivement sur bureau Windows invisible. Il vérifie les sources CLI/disque, la concurrence, les sous-agents, le masquage, le lien vers l'éditeur, la borne d'affichage, la fin des états actifs après interruption et les captures clair/sombre à 1100 et 640 pixels (`artifacts/live-code-*.png`). Aucun tour réel de CLI consommant un quota n'est lancé ; les flux sont simulés à partir des structures prises en charge. Interface Linux native non vérifiée.
