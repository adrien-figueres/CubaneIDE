<p align="center">
  <img src="docs/images/banniere.svg" alt="Cubane : vos projets, votre code et vos agents IA au même endroit" width="100%">
</p>

<p align="center">
  <a href="https://github.com/adrien-figueres/CubaneIDE/releases/latest"><b>Télécharger</b></a> ·
  <a href="CHANGELOG.md">Nouveautés</a> ·
  <a href="#compiler-cubane">Compiler</a>
</p>

Cubane est un environnement de développement gratuit, construit autour des agents IA. On discute avec eux dans une conversation, et on voit au fur et à mesure ce qu'ils modifient dans le projet.

![Accueil de Cubane, avec la liste des conversations et la zone de saisie](docs/images/accueil.png)

## Ce qu'on peut faire avec

| Suivre chaque modification | Garder le code sous les yeux |
|---|---|
| ![Conversation avec la liste des fichiers modifiés](docs/images/modifications.png) | ![Conversation et éditeur côte à côte](docs/images/editeur.png) |
| On compare le fichier avant et après, et on peut restaurer tout le fichier ou seulement un bloc. | L'éditeur, le terminal, Git, l'aperçu web et les documents s'ouvrent à côté de la conversation. |

Cubane fonctionne avec Claude Code et Codex. Plusieurs agents peuvent travailler en même temps, et les conversations sont rangées par projet.

### Le mode Bureau

Le mode Bureau montre les agents dans un bâtiment en 3D. Chaque projet est une pièce et chaque conversation récente une personne à son poste. On voit d'un coup d'œil qui travaille et qui attend qu'on lise sa réponse.

![Vue d'ensemble du Bureau, avec une pièce par projet et l'état de chaque agent](docs/images/bureau.png)

On peut aussi s'y promener à pied. L'écran de chaque agent affiche sa tâche et ses dernières actions, et un clic sur lui ouvre une fiche qui mène à sa conversation. Le Bureau s'ouvre depuis la barre du haut ou avec Ctrl+Maj+D.

![Un agent à son poste, avec sa fiche ouverte à droite](docs/images/bureau-poste.png)

Les projets et l'historique restent sur votre machine, et les agents utilisent votre propre compte. Il existe aussi [CubaneCloud](src/Cubane.Cloud/README.md), encore en chantier, qui permet de suivre ses agents depuis un navigateur.

## Installer

1. Téléchargez la [dernière version](https://github.com/adrien-figueres/CubaneIDE/releases/latest).
2. Installez-la :
   - **Windows 10 et 11** : lancez `Cubane-Setup-….exe`. .NET est inclus et il n'y a pas besoin des droits administrateur.
   - **Linux x64 (expérimental)** : décompressez `cubane-…-linux-x64.tar.gz`, puis lancez `./Cubane`.
3. Installez et connectez [Claude Code](https://docs.anthropic.com/en/docs/claude-code) ou [Codex](https://github.com/openai/codex), puis ouvrez un projet.

Comme l'installeur n'est pas signé, Windows peut afficher un avertissement au premier lancement.

Par la suite, Cubane vous prévient quand une nouvelle version sort et peut l'installer directement. Pour le serveur, voir [CubaneCloud](src/Cubane.Cloud/README.md#mises-à-jour).

> [!NOTE]
> Cubane est encore un prototype. Il est utilisé tous les jours sous Windows 11 et n'existe qu'en français pour l'instant. Attention, les agents s'exécutent avec vos droits, sans bac à sable.

## Compiler Cubane

Il faut le [SDK .NET 10](https://dotnet.microsoft.com/download). Ensuite :

```sh
dotnet run --project src/Cubane.App      # lancer
dotnet test                              # tester
```

La documentation explique aussi comment [publier une version](docs/publier-une-version.md). Les [décisions d'architecture](docs/adr) et le [cahier des charges](CAHIER_DES_CHARGES.md) sont dans le dépôt.

## Licence

Cubane est gratuit, y compris au travail, mais ce n'est pas un logiciel libre. Le code est public pour que chacun puisse le lire et le compiler pour son propre usage. Le reprendre dans un autre projet, le modifier ou le redistribuer demande mon accord écrit. Les détails sont dans le fichier [LICENSE](LICENSE).

## Crédits

Cubane est créé par Adrien FIGUERES. Les icônes de fichiers viennent de [Material Icon Theme](https://github.com/material-extensions/vscode-material-icon-theme) et l'affichage des SVG repose sur [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia), tous deux sous licence MIT.
