# CubaneCloud

CubaneCloud (anciennement Cubane Remote) est le serveur central, facultatif, de Cubane. Un administrateur y crée les comptes ; chaque utilisateur y relie ses PC depuis Cubane Desktop et retrouve leurs conversations dans un navigateur. Décisions : [ADR 0036](../../docs/adr/0036-cubane-cloud.md).

Cubane Desktop fonctionne très bien sans serveur, y compris hors ligne. CubaneCloud s’ajoute quand vous voulez :

- **piloter vos agents à distance** : suivre les conversations en cours et y répondre depuis un navigateur ;
- **gérer une équipe ou un espace de coworking** : un compte par personne, la liste des PC reliés, une suspension ou une révocation immédiate ;
- **garder la main sur vos données** : le serveur est chez vous et ne conserve aucune conversation sans votre accord.

CubaneCloud est gratuit, comme Cubane.

## Premier démarrage

1. Lancez `lancer-remote.cmd` à la racine du dépôt, puis ouvrez [127.0.0.1:8765](http://127.0.0.1:8765) sur la même machine.
2. Choisissez le nom et le mot de passe de l’administrateur. Il n’y a pas de mot de passe par défaut.
3. Dans **Administration**, ajoutez les utilisateurs.
4. Dans Cubane Desktop, ouvrez **Agents > Réglages > CubaneCloud…** et connectez-vous avec l’adresse du serveur et un compte. Le PC apparaît alors dans la page.

Le PC ouvre lui-même la connexion : aucun port ni dossier à partager de son côté. Hors de la machine du serveur, Cubane Desktop exige HTTPS.

## Conversations et messages

- Sans copie (par défaut), les conversations ne sont consultables que lorsque Cubane est ouvert et connecté sur le PC. Rien n’est enregistré sur le serveur.
- La copie s’active par PC dans Cubane Desktop. Les conversations restent alors consultables PC éteint, et l’administrateur du serveur peut techniquement les lire. La désactiver efface les copies.
- Les agents travaillent sur le PC, avec ses comptes et ses autorisations de dossiers. L’exécution sur le serveur n’est pas encore disponible.
- **Ctrl+Entrée** ou **Envoyer** transmet le message. Si l’agent travaille déjà dans cette conversation, le message attend la fin du tour.
- Un autre agent actif dans le même dossier ou un mode d’autorisation étendu demande une confirmation. Un dossier jamais autorisé est refusé : envoyez un premier message depuis Cubane.

**Quiconque connaît un compte peut lancer un agent sur les PC de ce compte.** Suspendre l’utilisateur ou révoquer l’appareil coupe la connexion aussitôt.

## Limites d’utilisation

Dans **Administration**, le bouton **Limite…** fixe un plafond par personne, par jour ou par mois, en messages ou en jetons. Il est commun à tous ses PC.

- Un avertissement apparaît à 80 %. Au plafond, les nouveaux messages sont refusés ; un tour en cours se termine toujours.
- La personne voit sa consommation et sa limite dans Cubane Desktop et sur la page.
- Hors ligne, le PC applique la dernière limite connue et transmet sa consommation à la reconnexion.
- Seuls les tours lancés depuis l’appairage comptent. Le coût affiché est indicatif : tous les agents ne le fournissent pas.

Ces limites aident à gérer une équipe. Elles n’empêchent pas quelqu’un de déconnecter son PC ou de lancer un agent hors de Cubane.

## Accès par Internet

Il faut un nom de domaine qui pointe vers votre réseau, une redirection du port sur la box et un certificat reconnu pour ce nom, à fournir dans l’assistant. CubaneCloud ne l’obtient pas encore lui-même. Un VPN évite d’exposer le serveur. L’accès se modifie à tout moment en relançant l’assistant.

## Données

Comptes, consommations, clés de session et copies sont dans le sous-dossier `keys` du dossier de données. Sans installeur, celui-ci est `cloud-server`, dans le profil Cubane du compte qui lance le serveur. Si `cloud.json` est illisible, le serveur refuse de démarrer : restaurez-le depuis une sauvegarde.

## Installation


Fabriquez les paquets depuis la racine du dépôt. Ils arrivent dans `dist/remote`.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\Build-RemoteInstaller.ps1
```

### Windows

Lancez `CubaneCloud-Setup-<version>.exe`. L’assistant propose un service Windows ou un conteneur Docker, puis demande l’accès, le port, le certificat et le compte. Relancez-le pour mettre à jour ou changer un réglage. La désinstallation est aussi dans les Applications installées de Windows.

### Linux

```sh
tar -xzf cubane-cloud-<version>-linux-x64.tar.gz
cd cubane-cloud-<version>-linux-x64
sudo sh install.sh
```

L’assistant installe un service systemd ou un conteneur Docker. Relancez-le pour mettre à jour. Autres commandes : `sudo sh install.sh status` et `sudo sh install.sh uninstall`.

Sans questions, par exemple depuis un script :

```sh
sudo sh install.sh setup --yes --mode service \
  --access network --user admin --password-file /root/mot-de-passe
```

`sh install.sh help` liste toutes les options. Droits du service, certificat et limites : [ADR 0035](../../docs/adr/0035-installeur-cubane-remote.md).

## Lancer sans installer

Depuis la racine du dépôt, publiez le serveur dans son dossier dédié.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Invoke-HiddenDesktop.ps1 dotnet publish src/Cubane.Remote --configuration Release --runtime win-x64 --self-contained false --output dist/CubaneRemote
.\dist\CubaneRemote\Cubane.Remote.exe
```

Le serveur écoute sur [127.0.0.1:8765](http://127.0.0.1:8765). Le runtime ASP.NET Core 10 doit être installé.

## Compiler soi-même pour Linux

Installez le runtime ASP.NET Core 10 sur le serveur et utilisez le SDK 10 pour publier l’application.

```sh
dotnet publish src/Cubane.Remote -c Release -o /opt/cubane-remote
dotnet /opt/cubane-remote/Cubane.Remote.dll
```

Pour un démarrage automatique, utilisez l’installeur.
