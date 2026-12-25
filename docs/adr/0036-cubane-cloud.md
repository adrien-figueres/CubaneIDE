# ADR 0036 — CubaneCloud : serveur central, utilisateurs et appareils appairés

- Date : 24 décembre 2026.
- Statut : acceptée, réalisation en cours. Remplace la déclaration des appareils par dossier de profil (ADR 0034 et 0035). Le canal local entre l'IDE et son profil (ADR 0034) est conservé.

## Besoin

Cubane Remote lisait des dossiers de profil déclarés à l'installation, avec un compte unique. L'utilisateur veut un serveur central, renommé CubaneCloud : un administrateur y gère les utilisateurs, chaque Cubane Desktop s'y connecte avec un compte, et chacun retrouve ses appareils et leurs conversations.

## Décisions

### Place du serveur

Le serveur est facultatif et gratuit, comme Cubane. Cubane Desktop reste complet seul et hors ligne ; aucune fonction existante n'est retirée pour inciter à l'installer. Une panne du serveur n'interrompt ni l'IDE ni ses agents. Sa valeur tient à ce qu'un PC seul ne peut pas offrir :

- contrôle à distance : suivre ses agents et leur écrire depuis un navigateur ;
- équipe et coworking : comptes, appareils, suspension et révocation au même endroit, puis limites d'utilisation.

### Comptes

- Le mot de passe du premier administrateur est saisi à l'installation. Il n'existe aucun mot de passe par défaut.
- Lancé sans installeur, un serveur sans compte propose cette création dans la page, uniquement depuis la machine qui l'héberge.
- L'administrateur crée, suspend et supprime les utilisateurs, réinitialise leur mot de passe et révoque leurs appareils. Le dernier administrateur actif ne peut être ni suspendu ni supprimé.
- Un fichier de comptes illisible empêche le démarrage : repartir de zéro rouvrirait la création du premier administrateur.

### Appareils

- Cubane Desktop demande l'adresse du serveur, le nom d'utilisateur et le mot de passe. Le mot de passe sert une fois ; l'appareil reçoit ensuite un jeton propre, révocable, dont le serveur ne garde que l'empreinte.
- Le PC ouvre une connexion WebSocket sortante. Il n'y a ni port à ouvrir ni dossier à partager côté PC.
- Le serveur transmet les demandes de la page (arborescence, conversation, état, message) et l'IDE y répond depuis son propre profil. L'IDE reste seul à écrire l'historique et à lancer ses agents, avec les autorisations de dossiers de l'ADR 0034.
- Un utilisateur ne voit que ses appareils. L'administrateur voit la liste du parc, pas les conversations des autres.
- Le premier lancement de Cubane Desktop propose la connexion. Il reste utilisable sans serveur.

### Conversations

Aucune copie sur le serveur par défaut : elles transitent sans être enregistrées, et ne sont consultables que lorsque Cubane est ouvert sur le PC. L'utilisateur peut activer la copie, appareil par appareil. L'écran précise que l'administrateur du serveur peut techniquement lire ces copies. Désactiver l'option les supprime.

### Lieu d'exécution des agents

L'administrateur choisit : sur les PC (par défaut), sur le serveur, ou au choix de l'utilisateur. Cubane Desktop et la page affichent toujours le lieu retenu, et un changement est annoncé avant le prochain message.

L'exécution sur le serveur demande des projets hébergés, des identifiants IA par utilisateur et une isolation entre utilisateurs. Elle fera l'objet d'un ADR. D'ici là, le backoffice la montre comme indisponible et le serveur la refuse.

### Limites d'utilisation

L'administrateur peut fixer à chaque utilisateur un plafond par jour ou par mois, en messages ou en jetons. Le coût reste indicatif, car tous les agents ne le fournissent pas.

- Avertissement à 80 %, puis refus des nouveaux messages au plafond. Un tour en cours se termine toujours.
- L'utilisateur voit sa consommation et sa limite dans Cubane Desktop et sur la page.
- Hors ligne, le PC applique la dernière limite connue et envoie sa consommation à la reconnexion.
- Un PC non relié à un serveur n'a aucune limite.

Ces limites aident à gérer une équipe ; elles ne sont pas une mesure de sécurité. Qui contrôle son PC peut le déconnecter ou lancer un agent hors de Cubane.

### Accès

Machine seule, réseau local ou Internet avec un nom de domaine, modifiable après l'installation. Tout accès hors de la machine impose HTTPS.

## Stockage

Un fichier JSON dans le dossier de données, remplacé de façon atomique. Le volume (utilisateurs et appareils) ne justifie pas une base de données ni une dépendance de plus. À revoir si l'exécution sur le serveur ajoute des données plus nombreuses.

## État au 24 décembre 2026

Réalisé : comptes, backoffice, appairage, relais, copie facultative, limites d'utilisation, écran de Cubane Desktop, installeur. `tools/RemoteSmoke` relie le vrai IDE, le vrai serveur et un faux agent sur un profil temporaire. Les pages ont été pilotées dans Edge sans fenêtre.

Reste à faire :

- certificat public automatique pour un accès par Internet, et changement d'accès depuis le backoffice ;
- choix du lieu d'exécution et exécution sur le serveur ;
- image Docker construite depuis les sources (`compose.yaml`), encore fondée sur un profil monté.

L'installeur ne demande plus de profil. Sous Linux, le serveur utilise le compte système `cubane-cloud`. Mettre à jour une version antérieure retire ses droits sur les dossiers des utilisateurs. Le service, les dossiers et la règle de pare-feu gardent leur ancien nom interne, pour que la mise à jour remplace l'installation au lieu d'en créer une seconde.

Vérifié le 24 décembre 2026 : installation réelle sous Linux (systemd et Docker) par `tools/RemoteLinuxSmoke`, et sous Docker Desktop avec appairage HTTPS et empreinte par `tools/RemoteSetupSmoke … docker`.

Non vérifié : service Windows depuis ces changements (`tools/RemoteWindowsSmoke`, qui demande une élévation), mise à jour réelle d'une version antérieure, connexion entre deux machines, accès par Internet.
