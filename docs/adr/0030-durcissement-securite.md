# ADR 0030 — Protection des frontières de commande et de fichiers

- **Statut** : implémentée et testée sous Linux (WSL) et Windows.
- **Date** : 4 décembre 2026.
- **Contexte** : audit demandé des injections, exécutions de code et accès aux fichiers.

## Corrections

- Les noms de scripts de `package.json` ne sont plus interpolés librement dans le shell. La détection accepte les noms conventionnels commençant par une lettre ou un chiffre, puis composés de lettres ASCII, chiffres, `:`, `_`, `.` et `-`. Les autres restent utilisables au moyen d'une commande explicitement définie par l'utilisateur. Cela évite aussi l'injection d'options du gestionnaire.
- Les chemins des projets .NET détectés sont échappés pour le shell cible. Sous Windows, les chemins contenant `%`, `!`, guillemets ou retours à la ligne sont exclus des commandes de lancement détectées. Sous Linux, la commande est transmise à `/bin/sh` par `ArgumentList`, pour préserver cet échappement sans second décodage de `ProcessStartInfo.Arguments`.
- Le terminal externe Windows ne construit plus de commande imbriquée `cmd /c start ... cmd /k`. Il utilise Windows PowerShell du dossier système, sans profil, avec un programme encodé et des valeurs littérales. Le chemin de l'exécutable est résolu avant lancement ; les batchs `.cmd`/`.bat` refusent les caractères interprétables par leur second shell. La fenêtre reste ouverte pour les parcours interactifs.
- Les nouvelles fenêtres de l'aperçu et son bouton d'ouverture externe ne transmettent que HTTP/HTTPS au système. Les navigations intégrées refusent les protocoles autres que HTTP, HTTPS, `file` et `about:blank`. Les pages HTML locales restent consultables dans Cubane.
- L'ouverture d'une pièce jointe image vérifie son appartenance au stockage Cubane et son extension image, pour éviter de lancer un exécutable désigné par un historique modifié.
- Les extensions générant les chemins des pièces jointes sont limitées aux lettres et chiffres ASCII. La création refuse les ancêtres liés ; les vérifications d'appartenance et suppressions refusent les liens symboliques et jonctions. Les écritures d'images utilisent `CreateNew`.
- Les corps JSON-RPC/LSP sont limités à 8 Mio avant allocation, leurs en-têtes à 8 Kio au total. Les longueurs invalides ou dupliquées sont refusées. Les erreurs de type dans les messages ferment la connexion avec signalement.
- Les opérations Git imposent `core.fsmonitor=false` : consulter un dépôt ne doit pas lancer son programme de surveillance configuré.

## Vérification

`SecurityRegressionTests` couvre les noms et chemins piégés, l'exécution réelle de la commande échappée sous Linux, l'évaluation réelle des littéraux PowerShell sous Windows sur bureau invisible, les protocoles, les longueurs LSP, les extensions et liens de pièces jointes, et un dépôt Git configurant un programme fsmonitor (avec contrôle positif).

Compilation complète sous WSL : aucune erreur ni avertissement. Suite Core : 986 tests réussis, un test préexistant ignoré, sous chaque système. Les cas propres à une plateforme ne s'exécutent que sur celle-ci ; le test de jonction/lien est exercé sous Linux. Contrôle NuGet des dépendances directes et transitives : aucun paquet vulnérable signalé par la source le 4 décembre 2026.

## Limites

Ces protections ne constituent pas une sandbox. Les commandes de projet, scripts de construction, adaptateurs de débogage, serveurs de langage et CLI d'agents exécutent du code avec les droits de l'utilisateur. Les hooks Git et filtres associés aux opérations explicites de modification du dépôt restent actifs. Ne pas traiter un dépôt non fiable comme sûr après cet audit.

Les contrôles de chemins réduisent les détournements par liens existants, sans garantir l'absence de course face à un autre processus disposant des mêmes droits et modifiant simultanément le stockage. Le rendu graphique et les parcours interactifs complets du terminal et du moteur web n'ont pas été rejoués dans cet audit.
