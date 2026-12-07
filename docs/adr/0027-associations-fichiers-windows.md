# ADR 0027 — Associations de fichiers Windows

- Date : 4 décembre 2026
- Statut : implémenté

Le menu **Fichier > Applications par défaut…**, visible sous Windows, propose une liste modifiable d'extensions textuelles (.txt, .ini, .json, langages, configuration…). La validation inscrit explicitement l'exécutable courant dans les capacités Windows et « Ouvrir avec », pour l'utilisateur courant uniquement, sans élévation. Aucune inscription au démarrage ni lors de la publication.

La déclaration est construite et validée dans Core ; App écrit les valeurs dans HKCU et notifie l'Explorateur. ProgID propre `Cubane.TextFile`, `Applications\Cubane.exe`, `OpenWithProgids` et `RegisteredApplications` : aucun écrasement des valeurs par défaut d'extensions ni des clés UserChoice. Le chemin de l'exécutable et `%1` sont entre guillemets. L'ouverture de fichier au démarrage réutilise le parcours existant (une nouvelle fenêtre par lancement, dossier parent ouvert dans l'explorateur).

Les paramètres Windows sont ouverts via `ms-settings:defaultapps?registeredAppUser=Cubane`. L'utilisateur choisit ses associations ; sur une version Windows sans navigation ciblée, rechercher Cubane ou l'extension dans la page générale. Un échec d'ouverture fournit un chemin manuel. Une inscription interrompue est signalée et peut être rejouée. Les inscriptions sont additives ; retirer une extension du champ ne supprime pas une déclaration précédente.

Le dossier publié doit rester au même emplacement ; relancer la commande après déplacement. Le lancement via `dotnet Cubane.dll` n'est pas proposé comme cible d'association. Linux conserve l'ouverture par argument ; aucune configuration XDG n'est ajoutée à cette étape.

Sources Microsoft : [Default Programs](https://learn.microsoft.com/en-us/windows/win32/shell/default-programs), [Application Registration](https://learn.microsoft.com/en-us/windows/win32/shell/app-registration), [Launch the Default Apps settings page](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-default-apps-settings).
