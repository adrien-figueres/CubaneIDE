# ADR 0037 — Mises à jour automatiques de Cubane et de CubaneCloud

- Date : 25 décembre 2026.
- Statut : acceptée. Complète les ADR 0035 et 0036.

## Besoin

Cubane et CubaneCloud doivent se mettre à jour seuls. Cubane cherche au lancement ; à quelqu'un qui travaille déjà, une pastille clignotante l'annonce en haut à droite.

## Décisions

### Source

Les deux programmes lisent la dernière release de `adrien-figueres/CubaneIDE` (`Cubane.Core/Updates/ReleaseFeed.cs`). La demande est anonyme et ne transmet rien : ni version installée, ni compte, ni projet. GitHub ne présente jamais un brouillon ou une préversion comme dernière version.

Elle porte sur `releases/latest/download/version.json`, joint à chaque release : numéro, nouveautés, noms, tailles et empreintes. L'API de GitHub a été écartée : sans compte, elle se limite à soixante demandes par heure pour toutes les machines d'une même connexion.

**Le dépôt doit rester public.** Privé, il répond 404, comme s'il n'avait aucune version. Embarquer un jeton dans un programme distribué reviendrait à le publier.

Chaque fichier est comparé à l'empreinte publiée avant d'être utilisé. Cela protège d'un téléchargement abîmé, pas d'un compte GitHub compromis : ni l'installeur ni les empreintes ne sont signés.

### Version

`ReleaseVersion` lit `M.mmm.BB` et l'ancien `MM.mmm.BB` de la première release, puis compare des nombres. `SemanticVersion` refuse les zéros initiaux et reste réservé aux CLI d'agents.

### Cubane

- Contrôle au lancement, sans retarder l'ouverture, puis toutes les quatre heures. Un échec automatique est silencieux. Le menu Aide permet de chercher à la main et de couper le contrôle.
- Au lancement, une version encore jamais présentée ouvre sa fenêtre. Ensuite, et pendant le travail, seule la pastille l'annonce. Elle clignote lentement (1,6 s), cesse une fois ouverte et reste fixe si le système réduit les animations.
- Rien ne s'installe sans un clic. Le fichier est vérifié, puis Cubane se ferme par le chemin normal : documents modifiés et agents en cours demandent toujours confirmation, et refuser abandonne la mise à jour.
- Windows : l'installeur Inno Setup se relance en silence au même endroit, avec les mêmes droits, puis rouvre Cubane.
- Linux x64 : les fichiers de l'archive remplacent un par un ceux du dossier, avec remise en état en cas d'échec. Les fichiers ajoutés par l'utilisateur ne sont pas touchés.
- Copie compilée sur place (dont `dist/Cubane`) ou dossier protégé : la fenêtre ouvre la page de téléchargement.

### CubaneCloud

Le compte du serveur n'a aucun droit sur ses propres fichiers (ADR 0035), et le garde. Le serveur cherche une nouvelle version toutes les six heures et l'annonce aux seuls administrateurs. L'installation revient à la machine, chaque nuit entre 3 h et 5 h :

- Linux : minuterie systemd `cubane-cloud-update.timer`, y compris pour Docker ;
- service Windows : tâche planifiée `Cubane\Mise à jour de CubaneCloud`, sous le compte Système.

Elle télécharge le paquet dans un dossier réservé aux administrateurs et relance son installeur avec les réglages en place, donc avec le même retour arrière qu'à la main. Une installation ratée n'est pas recommencée chaque nuit ; `update.json` garde l'erreur pour l'administration.

Le réglage est actif par défaut, y compris pour une installation antérieure, et se coupe dans l'assistant ou avec `--auto-update off`. Docker sous Windows et Linux sans systemd restent manuels.

### Renommage

Projets, types, outils et fichiers passent de Remote à Cloud. Gardent leur ancien nom, pour qu'une mise à jour remplace l'installation au lieu d'en créer une seconde : le service `CubaneRemote`, `cubane-remote.service`, `/opt/cubane-remote`, `Program Files\Cubane Remote`, `remote.json`, la règle de pare-feu et le cookie. `RemoteChannel`, `RemoteHost` et `RemoteClient` désignent le pilotage à distance entre processus (ADR 0034), pas le produit.

## Validation

- `UpdateTests`, `CloudSetupTests` : formats, comparaison, panne réseau, fichier altéré, remplacement et retour arrière, planification, échec non répété.
- `tools/WorkboardSmoke update` : pastille, clignotement, trois largeurs, fenêtre au lancement, empreinte refusée, fermeture refusée, avec un faux GitHub.
- Installeur Windows réel, avec un identifiant d'essai : mise à jour silencieuse, fichier remplacé, application rouverte, désinstallation.
- `tools/CloudLinuxSmoke` : minuterie, passage de nuit sans nouvelle version, réglage coupé et rétabli, en service et en Docker.
- Page d'administration pilotée dans Edge.
- XML de la tâche Windows accepté par le Planificateur.

**Non vérifié** : une mise à jour complète depuis une vraie release publique ; la tâche planifiée sous le compte Système, qui demande une élévation (`tools/CloudWindowsSmoke`) ; la mise à jour de Cubane sous Linux ailleurs que dans les tests ; la nouvelle tâche GitHub des paquets de CubaneCloud.
