# Mettre la bêta 2009 sur un serveur Windows

Rien ici ne touche aux autres programmes du serveur : dossier, ports, données, comptes, tâche et droits Windows sont à part.

| | |
|---|---|
| Dossier | `C:\Beta2009` (`Serveur`, `Game`, `donnees`) |
| Lobby, chat et page d'inscription | TCP 24090, chiffré |
| Parties | UDP 24100 à 24109, une partie par port, donc 10 parties à la fois |
| Lancement | tâche planifiée « Beta 2009 », avec Windows, sous le compte « service local » ; elle relance le serveur en une minute s'il s'arrête |

Il faut un Windows 64 bits. .NET est dans l'exe. L'espace nécessaire est d'environ 700 Mo.

## Installer, fermé à Internet

`verifier.ps1` montre l'état du serveur et les ports déjà pris, sans rien changer.

Mettre dans un dossier au choix `HeroPak_client.zip`, `Map1.zip` et, pour la carte d'hiver, `Map2.zip`, pris dans le dossier `Game` de la bêta, et `fontconfig_en_US.txt`, pris dans `Game\DATA\Menu` (les noms des runes ; sans lui, elles n'ont qu'un numéro). Puis, dans PowerShell ouvert en administrateur, depuis ce dossier :

    powershell -ExecutionPolicy Bypass -File installer.ps1 -FichiersDuJeu <dossier> -CodeInvitation "<code>" -Demarrer

Le serveur n'écoute alors que sur 127.0.0.1 : personne ne peut l'atteindre depuis un autre ordinateur.

## L'essayer

    C:\Beta2009\Serveur\Beta2009Server.exe --essai=C:\Beta2009\donnees\serveur.json

Ce programme fait ce que feraient deux joueurs : inscription par la page, connexion, chat, salon, partie avec un bot, coupure, retour dans la partie, départ. Il supprime ensuite ses deux comptes. Il ne dit rien de ce que montre le vrai client. Depuis un autre ordinateur, copier l'exe et `serveur.json` suffit (ajouter `--code=<code>` s'il y en a un). Trois essais par heure au plus : au-delà, la limite des inscriptions le refuse.

## Ouvrir aux joueurs

    powershell -ExecutionPolicy Bypass -File installer.ps1 -Ouvrir -AdressePublique <IPv4> -Demarrer

Ajouter `-OuvrirPareFeu` si le pare-feu de Windows est actif. Celui de l'hébergeur, s'il y en a un, se règle chez lui : TCP 24090 et UDP 24100-24109. Sans code d'invitation, le script s'arrête, sauf avec `-InscriptionLibre`. Dans tous les cas, le serveur accepte au plus 12 essais d'inscription par heure et par adresse, et 30 nouveaux comptes par heure en tout.

Inscription libre, page servie par Caddy et AIR dans le téléchargement, en une fois :

    Set-ExecutionPolicy -Scope Process Bypass -Force
    .\installer.ps1 -Ouvrir -AdressePublique <IPv4> -InscriptionLibre -CodeInvitation '' -PortWeb 24091 -DossierAir <dossier> -Demarrer

Lancer le script directement, comme ici : avec `powershell -File`, Windows PowerShell perd le `''`. C'est `-CodeInvitation ''` qui enlève un ancien code. Si trop de comptes sont créés : `--inscriptions=non`.

Refermer : `installer.ps1 -Fermer`. Seulement empêcher les nouveaux comptes : `Gerer.cmd`.

La page est à `https://<IPv4>:24090/register`. La clé est celle du serveur lui-même, donc le navigateur affiche un avertissement. Pour une adresse sans avertissement, un serveur web comme Caddy peut la servir : `-PortWeb 24091` la donne en clair sur 127.0.0.1 seulement, et Caddy renvoie vers ce port : `<sous-domaine> { reverse_proxy 127.0.0.1:24091 }`. Le nom doit mener droit au serveur, sans passer par un intermédiaire comme Cloudflare : les limites se comptent par adresse. Ne pas ouvrir ce port. Donner cette adresse une fois, pour qu'elle soit dans le LISEZ-MOI des joueurs ; elle est gardée aux mises à jour suivantes :

    .\installer.ps1 -AdressePage https://<sous-domaine> -Demarrer

## Ce que reçoit chaque joueur

La page d'inscription propose un dossier à télécharger : le lanceur et `serveur.json`. Il ne contient aucun fichier du jeu. Au premier lancement, le lanceur demande où est la copie de la bêta du joueur (0.9.22.14, le dossier avec `Air` et `Game`), en fait une copie réglée pour ce serveur (plein écran, qualité moyenne) et ne change rien à l'original. Les autres versions du jeu peuvent rester ouvertes : le lanceur a ses propres ports sur le PC du joueur.

Le menu de 2009 a besoin d'Adobe AIR (`adl.exe` et `runtime`). `installer.ps1 -DossierAir <dossier>` l'ajoute à ce que les joueurs téléchargent. C'est un programme d'Adobe : à toi de décider si tu le distribues. Sans lui, chaque joueur doit mettre un dossier `AIR` à côté de `Serveur`.

`serveur.json` n'est pas secret : adresse, port, empreinte de la clé. Il change si `donnees\cle-du-serveur.pfx` est perdu ou si l'adresse change, et il faut alors le redonner à tout le monde.

`Client\Air\lol.properties` doit garder des fins de ligne Windows (CRLF), sinon le client cherche l'ancien serveur officiel. Le lanceur s'en occupe.

## Administrer

`C:\Beta2009\Gerer.cmd` ouvre un menu : comptes, mot de passe oublié, bannir, supprimer, code, inscriptions, sauvegarde, annonce. Les mêmes choses en commandes :

    cd C:\Beta2009\Serveur
    .\Beta2009Server.exe --serveur=C:\Beta2009\donnees --comptes
    .\Beta2009Server.exe --serveur=C:\Beta2009\donnees "--nouveau-mot-de-passe=nom"
    .\Beta2009Server.exe --serveur=C:\Beta2009\donnees "--bannir=nom"          (ou --debannir, --supprimer)
    .\Beta2009Server.exe --serveur=C:\Beta2009\donnees "--annonce=Le serveur redémarre dans 5 minutes."
    .\Beta2009Server.exe --serveur=C:\Beta2009\donnees --inscriptions=non       (ou oui ; --code=... change le code)

L'annonce s'ouvre dans une fenêtre du menu, chez tous les joueurs connectés. Un joueur change lui-même son mot de passe sur `/account`.

`arreter.ps1` et `demarrer.ps1` arrêtent et lancent. Journal : `donnees\serveur.log`. Sorts lancés ou refusés par les joueurs, une ligne chacun, et parties de scripts que le serveur ne connaît pas : `donnees\sorts.log` (sans chat ni adresse, 20 Mo au plus avec `sorts.log.1`). Réglages : `donnees\reglages.json`, relus au démarrage.

## Tous amis

Tous les comptes sont amis entre eux, les nouveaux aussi, sans rien demander ni accepter. Un joueur qui retire un ami le garde dans sa liste ; un compte banni ou supprimé n'y est plus. Pour revenir aux demandes d'amis, mettre `"EverybodyIsFriends": false` dans `donnees\reglages.json`, puis redémarrer le serveur quand personne ne joue : chacun retrouve sa liste d'avant.

## Parties normales

Dans « Normal Game », un joueur seul (Solo) ou une équipe (Arranged Team) attend dans une file, et le serveur lance la partie dès que deux équipes complètes attendent. Par défaut, seulement à cinq contre cinq : il faut donc dix joueurs. `"NormalTeamSizes": "3,5"` dans `donnees\reglages.json` ouvre aussi le trois contre trois ; vide, il n'y a pas de file.

## Runes

Chaque compte a toutes les runes supérieures, et garde celles qu'il a gagnées avant. « Get Runes » ne donne alors rien de plus. Un `donnees\reglages.json` déjà en place n'est pas changé : s'il contient `"RunesAreWon": true`, y mettre `false`.

`"RunesAreWon": true` remet la règle de la bêta : un nouveau joueur n'a aucune rune, en prend au hasard dans « Get Runes » jusqu'à 90, et les échange dans « Combiner » (2 contre 1 du même rang, 5 contre 1 du rang au-dessus). Dans les pages, seules comptent alors les runes que le joueur a gagnées. Pour tout changement, redémarrer le serveur quand personne ne joue.

## Joueurs inactifs

Comme en 2009 : un joueur qui ne donne aucun ordre est prévenu dans le chat à 6 minutes, par une boîte à 7, et déconnecté à 8. Quand il ferme le message, le lanceur le ramène dans la partie. Cela ne vaut que si au moins deux personnes jouent. `"MinutesAway": 0` dans `donnees\reglages.json` l'enlève ; redémarrer le serveur quand personne ne joue.

## Attaquer un ennemi qui s'enfuit

Un champion s'approche davantage d'un ennemi qui s'enfuit avant de frapper, selon une valeur des fichiers de la bêta (l'usage de cette valeur est déduit de son nom). `"ClosesInOnRunners": false` dans `donnees\reglages.json` revient à l'ancienne façon ; redémarrer le serveur quand personne ne joue.

## Triches contre les bots

Rien à régler. Dans le chat de la partie, `/cheats` donne la liste (`!cheats` sur un clavier français). Le serveur les accepte seulement si tous les joueurs sont dans le même camp, et les refuse dès qu'il y en a dans les deux. Chaque triche est écrite dans le journal.

## Montrer qui joue dans un bot Discord

    .\installer.ps1 -PortEtat 24092

Un programme de ce serveur Windows peut alors lire `http://127.0.0.1:24092/host/status.json` : les joueurs connectés et ce qu'ils font, les parties en cours, leur durée, les joueurs et leurs champions. Il n'y a ni identifiant, ni adresse, ni e-mail. Ce port n'écoute que sur 127.0.0.1 : ne pas l'ouvrir au pare-feu et ne pas le donner à Caddy, sinon tout le monde lirait les noms des joueurs. Une demande passée par un serveur web est refusée. Les noms sont choisis par les joueurs : le bot doit les afficher sans permettre de mention (`allowed_mentions`). Dans `online`, les marques de Discord comme `_` sont déjà précédées d'un `\` ; dans `cards`, les noms sont tels quels.

Le nombre de joueurs d'un salon ouvert n'est jamais donné : le bot en ferait une annonce avec une mention.

Le lancement de `installer.ps1` redémarre un serveur qui tournait, donc coupe les parties : attendre que personne ne joue.

## Sauvegarder et mettre à jour

Le serveur fait une sauvegarde par jour dans `donnees\sauvegardes` et garde les 14 dernières. `sauvegarder.ps1 -Vers <dossier>` en fait une ailleurs. Revenir à une sauvegarde : `arreter.ps1`, puis `--restaurer=<archive>`, puis `demarrer.ps1`. Une archive contient la clé du serveur et les mots de passe sous forme protégée : la garder privée.

Remettre seulement les résultats des joueurs depuis une sauvegarde, sans perdre les parties jouées depuis : `arreter.ps1`, puis `--voir-historiques=<archive ou copie du dossier comptes>` qui montre sans rien écrire, puis `--remettre-historiques=<la même>`, puis `demarrer.ps1`. Mots de passe, runes, pages et maîtrises ne changent pas. L'état d'avant est gardé dans `donnees\sauvegardes`. On peut le faire avec plusieurs archives, l'une après l'autre.

Une partie de compte que le serveur ne peut pas utiliser n'est plus effacée : elle est gardée dans `donnees\comptes\illisible-<numéro du compte>-….json`, et le journal le dit.

Mettre à jour : fermer Gerer.cmd, puis lancer `installer.ps1` du nouveau paquet, sans rien d'autre. Comptes et réglages restent, ouvert reste ouvert et fermé reste fermé. Une sauvegarde est faite avant, et si l'installation échoue ou si la nouvelle version ne démarre pas, l'ancienne est remise et relancée.

Un arrêt termine les parties en cours. Le menu et le chat des joueurs reprennent seuls au retour du serveur, sans retaper le mot de passe. Prévenir avec une annonce, puis attendre la fin des parties.

Retirer : `desinstaller.ps1`, qui laisse les comptes en place.

## Limites connues

- Essayé avec deux vrais clients, sous Linux (wine). À travers Internet, essayé seulement avec des joueurs simulés (`--essai`).
- Après une coupure du serveur de plus de 25 secondes, puis une seconde coupure, le menu de 2009 peut ne plus recevoir les nouvelles du serveur. Un message demande alors au joueur de relancer le menu ; ce message n'a pas encore été vu dans le vrai client.
- Les mots de passe et le chat sont chiffrés jusqu'au serveur. Les parties utilisent le chiffrement du jeu de 2009, qui est faible.
- Si le même compte se connecte ailleurs, le premier client ne reçoit pas d'explication : il affiche « An unknown error has occurred » à l'action suivante.
- Quitter avant la fin affiche « Your Team is Defeated ». La durée, les points et l'expérience de la page de fin restent à zéro.
- Seule la carte Summoner's Rift est proposée. Les parties normales et classées ne sont pas faites.
