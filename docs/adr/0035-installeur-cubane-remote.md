# ADR 0035 — Installeur de Cubane Remote, compte et accès réseau

- Date : 23 décembre 2026.
- Statut : acceptée. Complète l'ADR 0034.

## Besoin

Cubane Remote doit s'installer comme service Windows, service Linux ou conteneur Docker, avec un assistant, et être consultable depuis d'autres appareils.

## Décision

### Un moteur, deux assistants

`Cubane.Core/Remote` contient le plan validé (`RemoteSetupPlan`), le moteur (`RemoteInstaller`) et une cible par hébergement. L'assistant graphique `Cubane.Remote.Setup` (Avalonia, Windows) et l'assistant console (`Cubane.Remote setup`, intégré au serveur) ne font que recueillir les choix.

Chaque installation copie les nouveaux fichiers à côté des anciens, arrête, échange, démarre, puis interroge `/health`. Un échec ou une annulation rétablit la version, la configuration et le certificat précédents ; une première installation ratée retire ce qu'elle a posé. Changer de mode demande une désinstallation.

### Compte et chiffrement

- L'installeur exige toujours un compte administrateur. Le mot de passe est conservé sous forme d'empreinte PBKDF2-SHA256 (600 000 itérations).
- Session par cookie `HttpOnly`, `SameSite=Strict`, sept jours au plus sans visite. Changer le mot de passe ferme les sessions. Dix essais par minute et par adresse.
- L'accès réseau impose HTTPS ; le serveur refuse de démarrer sans compte ni certificat. Le certificat est créé sur place (820 jours, renouvelé par une mise à jour à moins de 90 jours de l'échéance) ou fourni en PFX ou PEM.
- Le nom demandé doit être connu, ce qui bloque le détournement DNS. Le contrôle d'origine de l'ADR 0034 est conservé.
- Lancé à la main sans configuration, le serveur reste local et sans compte, comme avant.

### Droits du serveur

| | Service Windows | systemd | Docker |
|---|---|---|---|
| Compte | virtuel `NT SERVICE\CubaneRemote`, sans mot de passe | propriétaire du profil, système en lecture seule | propriétaire du profil sous Linux, sans privilège |
| Programme | `Program Files\Cubane Remote` | `/opt/cubane-remote` | image construite sur place |
| Données | sous-dossier `data`, réservé aux administrateurs et au service | `/var/lib/cubane-remote` | mêmes dossiers, montés |

Dans les trois cas, le profil est en lecture seule sauf `agents/remote/inbox`, où sont déposés les messages. Sous Windows, les données ne sont pas dans `ProgramData` : un compte ordinaire pourrait y préparer un dossier piégé avant l'installation.

Le pare-feu Windows est ouvert pour les réseaux privés et de domaine. Sous Linux, l'assistant indique la commande sans toucher au pare-feu.

## Limites

- Un certificat créé sur place provoque un avertissement du navigateur. L'empreinte affichée permet de le vérifier. Pas de Let's Encrypt intégré.
- Un certificat fourni doit être renouvelé en relançant l'assistant.
- L'installeur Windows n'est pas signé : SmartScreen peut avertir.
- L'image Docker demande Internet à l'installation.
- Le compte est unique : pas de rôles.
- Lancé depuis les Applications installées, le désinstalleur est effacé au redémarrage suivant.

## Validation

- `RemoteSetupTests` : mot de passe, certificats, noms, ports, droits, mise à jour, retour arrière, désinstallation.
- `tools/RemoteLinuxSmoke` : paquet linux-x64 réellement installé dans un conteneur Ubuntu 24.04 jetable, avec son systemd et son Docker. Réseau, local, connexion, dépôt d'un message, mise à jour, échec et retrait.
- `tools/RemoteSetupSmoke` : parcours de l'assistant avec un faux moteur, et avec `docker <paquet>` une vraie installation Docker Desktop sur un profil temporaire.
- Serveur Windows en HTTPS et page de connexion pilotés dans Edge.
- `tools/RemoteWindowsSmoke/run.ps1` (24 décembre 2026, une élévation) : service Windows réellement installé sur un profil temporaire. HTTPS, compte, dépôt d'un message, droits, pare-feu, mise à jour, retour arrière et retrait. L'essai passe par l'assistant console, donc par le même moteur que l'assistant graphique.
- Paquet linux-arm64 (24 décembre 2026) : assistant, serveur, page et lecture d'un profil sous QEMU.
- **Non vérifié** : l'assistant graphique mené jusqu'à une vraie installation du service et son inscription dans les Applications installées ; l'accès depuis un autre appareil ; linux-arm64 sur une vraie machine, avec systemd ou Docker.
