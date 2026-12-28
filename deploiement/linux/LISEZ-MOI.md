# Mettre la bêta 2009 sur un serveur Linux

Même serveur, mêmes données et mêmes ports que sous Windows (`deploiement/vps`). Essayé sur Ubuntu 24.04, x86-64. Il faut systemd, python3, curl et OpenSSL 3. .NET est dans le programme.

| | |
|---|---|
| Dossier | `/opt/beta-2009` (`Serveur`, `Game`, `donnees`) |
| Service | `beta-2009`, compte `beta2009` ; il démarre avec la machine et revient seul après un plantage |
| Lobby, chat, inscription | TCP 24090, chiffré |
| Parties | UDP 24100 à 24109 |
| Seulement sur la machine | 24091 (pages, pour Caddy) et 24092 (état, pour le bot) : ne pas les ouvrir |

## Faire le paquet

    deploiement/linux/construire.sh <dossier de sortie, nouveau> [--lanceur <Beta2009Server.exe>]

Le paquet contient aussi le lanceur Windows, dans `Serveur/lanceur` : sous Linux, le serveur ne peut pas donner son propre programme aux joueurs. Le lanceur doit savoir faire tout ce que font ceux déjà installés. Si ce dépôt n'a pas tout le code du serveur en ligne, faire le paquet depuis le dépôt complet.

## Installer avec les données du serveur Windows

1. Arrêter la bêta sous Windows (`arreter.ps1`), puis copier `C:\Beta2009` : dossier, ou archive `.tar.gz` de son contenu. Une archive de `donnees\sauvegardes` ne suffit pas : elle n'a ni le jeu, ni AIR.
2. Décompresser le paquet sur le serveur Linux, puis :

       sudo ./beta2009.sh installer --reprise <copie> --ip <IPv4 publique> --nom <beta.exemple.fr>

La copie n'est pas changée. Dans `reglages.json`, seuls `GameFolder`, `PublicAddress`, `ListenAddress` et `PublicName` changent. Comptes, amis, clé du serveur, lien et réglages restent. La copie contient la clé et les mots de passe sous forme protégée : la supprimer ensuite, ou la garder privée.

Pour refaire la copie juste avant la bascule : `sudo ./beta2009.sh reprendre --reprise <copie>`. Les données d'avant restent à côté (`donnees.avant-<date>`).

Ne jamais laisser les joueurs sur deux serveurs à la fois : leurs comptes ne se rejoignent pas.

## Changer d'adresse sans perdre les joueurs

Chaque lanceur garde dans `serveur.json` l'adresse du serveur et l'empreinte de sa clé. Avec `PublicName`, le serveur donne son nom aux lanceurs. Au démarrage, un lanceur de cette version ou d'une plus récente demande ce nom, vérifie que le même serveur y répond, avec la même clé, et l'écrit dans son `serveur.json`. Il suit ensuite le nom quand le DNS change.

À faire **avant** le changement, sur l'ancien serveur, assez tôt pour que chaque joueur ouvre au moins une fois ce lanceur :

1. le nom doit mener droit au serveur, sans intermédiaire comme Cloudflare, et TCP 24090 doit y répondre ;
2. installer cette version avec `installer.ps1 -NomPublic <beta.exemple.fr>`.

Un joueur qui n'a pas ouvert ce lanceur avant l'arrêt de l'ancien serveur doit reprendre le dossier du joueur, ou remplacer son `serveur.json`.

## Administrer

    sudo ./beta2009.sh gerer                          le menu : comptes, mots de passe, bannir, inscriptions, annonce
    sudo ./beta2009.sh gerer --comptes                une commande, les mêmes que sous Windows
    sudo systemctl stop beta-2009                     arrêter (start, restart, status)
    sudo tail -f /opt/beta-2009/donnees/serveur.log   le journal

`beta2009.sh` est aussi dans `/opt/beta-2009`. Pour restaurer une sauvegarde : arrêter le service, `gerer --restaurer=<archive>`, le relancer. Le compte `beta2009` doit pouvoir lire l'archive.

## Mettre à jour

Depuis le nouveau paquet décompressé :

    sudo ./beta2009.sh mettre-a-jour

Une sauvegarde est faite avant. Si la nouvelle version ne répond pas, l'ancienne revient seule. `beta2009.sh retour` remet la version précédente. Les deux refusent tant qu'une partie est en cours, sauf avec `--maintenant`.
