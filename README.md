<p align="center">
  <img src="docs/images/banniere.svg" alt="Cubane : vos projets, votre code et vos agents IA au même endroit" width="100%">
</p>

<p align="center">
  <a href="https://github.com/adrien-figueres/CubaneIDE/releases/latest"><b>Télécharger</b></a> ·
  <a href="CHANGELOG.md">Nouveautés</a> ·
  <a href="#compiler-cubane">Compiler</a>
</p>

Cubane est un environnement de développement gratuit. Vous discutez avec vos agents IA, vous voyez ce qu'ils changent, et vous gardez la main.

![Accueil de Cubane, avec la liste des conversations et la zone de saisie](docs/images/accueil.png)

## Ce que vous pouvez faire

| Suivre chaque modification | Garder le code sous les yeux |
|---|---|
| ![Conversation avec la liste des fichiers modifiés](docs/images/modifications.png) | ![Conversation et éditeur côte à côte](docs/images/editeur.png) |
| Comparez avant et après, puis restaurez un fichier ou un simple bloc. | Éditeur, terminal, Git, aperçu web et documents, à côté de la conversation. |

- **Plusieurs agents à la fois** : Claude Code et Codex, avec des conversations rangées par projet.
- **Chez vous** : projets et historique restent sur votre machine. Les agents utilisent votre propre compte.
- **À distance, si vous voulez** : [CubaneCloud](src/Cubane.Cloud/README.md), encore en chantier, permet de suivre vos agents depuis un navigateur.

## Installer

1. Téléchargez la [dernière version](https://github.com/adrien-figueres/CubaneIDE/releases/latest).
2. Installez-la :
   - **Windows 10 et 11** : lancez `Cubane-Setup-….exe`. .NET est inclus et les droits administrateur ne sont pas nécessaires.
   - **Linux x64 (expérimental)** : décompressez `cubane-…-linux-x64.tar.gz`, puis lancez `./Cubane`.
3. Installez et connectez [Claude Code](https://docs.anthropic.com/en/docs/claude-code) ou [Codex](https://github.com/openai/codex), puis ouvrez un projet.

L'installeur n'est pas signé : Windows peut afficher un avertissement au premier lancement.

Cubane annonce ensuite les nouvelles versions et les installe en un clic. Pour le serveur, voir [CubaneCloud](src/Cubane.Cloud/README.md#mises-à-jour).

> [!NOTE]
> Cubane est un prototype, en français uniquement, utilisé au quotidien sous Windows 11. Les agents s'exécutent avec vos droits, sans bac à sable.

## Compiler Cubane

Avec le [SDK .NET 10](https://dotnet.microsoft.com/download) :

```sh
dotnet run --project src/Cubane.App      # lancer
dotnet test                              # tester
```

Pour aller plus loin : [publier une version](docs/publier-une-version.md) · [décisions d'architecture](docs/adr) · [cahier des charges](CAHIER_DES_CHARGES.md)

## Crédits

Créé par Adrien FIGUERES. Icônes de fichiers : [Material Icon Theme](https://github.com/material-extensions/vscode-material-icon-theme) (MIT). Affichage des SVG : [Svg.Skia](https://github.com/wieslawsoltes/Svg.Skia) (MIT).
