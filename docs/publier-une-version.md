# Publier une version

1. Décrivez les nouveautés dans `CHANGELOG.md`, sous un titre `## À venir`. Le script le remplace par le numéro de version.
2. À la racine du dépôt, lancez `build.cmd` :

| Commande | Exemple depuis `01.000.01` |
| --- | --- |
| `build.cmd` | `01.000.02` |
| `build.cmd mineure` | `01.001.00` |
| `build.cmd majeure` | `02.000.00` |

Ajoutez `-SansPublier` pour un essai complet qui s'arrête avant le commit.

Le numéro s'écrit `MM.mmm.BB` : majeure sur 2 chiffres, mineure sur 3, build sur 2. Une version sans tag sur GitHub n'a pas encore été publiée : elle est reprise telle quelle.

## Ce que fait le script

1. Il vérifie que `main` n'est pas en retard et que le compte GitHub du propriétaire est connu de `gh`.
2. Il liste les mises à jour de dépendances et les vulnérabilités connues, sans rien modifier, et demande s'il faut continuer.
3. Il fixe la version, compile la solution, lance les tests sous WSL, puis fabrique l'installeur de Cubane et les paquets de CubaneCloud dans `dist`.
4. Il montre les fichiers modifiés. Après confirmation, il les commite **tous**, puis pousse `main` et le tag `v…`.
5. Le tag déclenche `.github/workflows/release.yml`, qui refait les tests et crée la release. Le script attend le résultat.

En cas d'échec avant le commit, les fichiers de version sont rétablis. Si le push échoue, relancez `build.cmd` : la même version est reprise.

Prérequis : SDK .NET 10 ou plus récent, WSL (voir `tools\Invoke-InWsl.ps1`), Inno Setup 6 et GitHub CLI connecté.

## Contenu de la release

La release contient l'installeur Windows, l'archive Linux x64 et leurs empreintes (`SHA256SUMS.txt`).

- Le workflow s'arrête sans rien publier si le tag ne correspond pas à la version, si la section du journal manque ou si un test échoue.
- Les paquets de CubaneCloud restent dans `dist\remote` : ils ne sont pas joints à la release.
- Pour un essai du workflow sans publication : onglet **Actions > Release > Run workflow**. Les fichiers sont joints à l'exécution.
