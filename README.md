# Serveur de jeu en C# pour un client de 2009

Lobby, chat, lanceur, partie et adversaires joués par le serveur, pour un client Windows de 2009 (version 0.9.22.14). Pour un joueur seul sur son PC, ou pour plusieurs sur un serveur avec des comptes. Projet non officiel, sans lien avec l'éditeur du jeu.

## Ce qui n'est pas ici

Aucun fichier du jeu n'est dans ce dépôt. Pour jouer, il faut avoir soi-même :

- le client 0.9.22.14, avec ses dossiers `Air` et `Game` : le serveur y lit la carte, les personnages et les nombres du jeu ;
- `sorts-2009.zip`, les scripts de sorts, de personnages et de maîtrises, à côté de l'exe. Le client 0.9.22.14 ne les contient pas. Ils viennent d'une version en ligne du 30 septembre 2009, avec les chemins d'origine : `DATA/Spells/*.luaobj`, `DATA/Characters/<nom>/Scripts/*.luaobj`, `DATA/Talents/*.luaobj`. Sans ce fichier, la partie démarre, mais les sorts n'ont pas d'effet ;
- Adobe AIR 1.5 (`adl.exe` et son `runtime`), pour le menu ;
- `d3dx9_39.dll` (DirectX, août 2008), dans `Game`.

## Compiler et lancer

Il faut le SDK .NET 10.

    dotnet build src/Amberline.Beta2009 -c Release
    Beta2009Server --game="...\Game\<programme du jeu>.exe"

## Dossiers

| | |
|---|---|
| `src/Amberline.Beta2009` | le serveur, le lanceur et les adversaires, dans un seul programme |
| `src/Amberline.Rtmp` | le protocole du menu (RTMP/AMF), repris de rtmp-sharp et Draven-AIR : voir `LICENSE` et `THIRD_PARTY_NOTICES.md` dans ce dossier |
| `tests` | les vérifications, sans client |
| `deploiement/vps` | l'installation sur un serveur Windows |
| `deploiement/linux` | l'installation sur un serveur Linux |
| `deploiement/client` | `touches.py`, qui coupe les touches de développement du client |

## Installation sur le PC

Dossier d'installation sur le PC, sans rien installer dans Windows :

    Beta 2009 jouable\
      Jouer a la beta 2009.cmd     lance Serveur\Beta2009Server.exe
      Serveur\Beta2009Server.exe   le serveur ; il ouvre le menu et s'arrête avec lui ; journal : server.log
      Serveur\sorts-2009.zip       les scripts de sorts et de maîtrises (non fourni, voir plus haut)
      Serveur\champions-abandonnes.zip   facultatif : six champions de mars 2009 jamais sortis (non fourni, voir « Champions abandonnés »)
      Client\                      copie du client (Air, Game), avec Air\lol.properties et Game\DATA\CFG\game.cfg adaptés, et Game\d3dx9_39.dll
      AIR\adl.exe, AIR\runtime\    le runtime Adobe AIR 1.5

Mettre à jour : fermer le jeu et le menu, puis remplacer `Beta2009Server.exe`. Rien d'autre ne change.

Compiler l'exe, depuis `src/Amberline.Beta2009` :

    dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o <dossier>

Sans argument, l'exe cherche `..\Client`. `--client=<dossier>` en donne un autre ; avec un autre argument seulement, il ne lance que le serveur.

Champions abandonnés : Tabu, Averdrian, Gavd, Rob Blackblade, Priscilla et Well, que la bêta fermée 1 (mars 2009) avait encore. `champions-abandonnes.zip`, à côté de l'exe, les ajoute ; sans lui, rien ne change. Il contient des fichiers du jeu et ne doit pas entrer dans ce dépôt, pas plus que l'outil qui le fabrique. Au double clic, le lanceur met ces fichiers dans la copie du client. Un client sans ces fichiers plante dès qu'un des six est dans la partie, même en face : en ligne, chaque joueur reçoit donc le même zip à la main, à côté de son lanceur, et le serveur refuse ces champions tant qu'un joueur de la partie ne les a pas. Leurs scripts sont dans `src/Amberline.Beta2009/old-champions.txt`, avec pour chaque sort ce qui vient des textes de 2009, ce qui en est déduit et ce qui est supposé.

Touches de développement : le client de 2009 garde les menus et les triches de ses développeurs (Tab ouvre l'éditeur de particules, Alt+C active les triches). `python3 deploiement/client/touches.py <Input.ini d'origine> <résultat>` les coupe en mettant un `;` devant leurs 84 lignes ; le résultat remplace `Client\Game\DATA\CFG\defaults\Input.ini`. Les touches du jeu ne changent pas, et Tab montre toujours le tableau des scores tant qu'on le tient.

Triches, seulement contre des bots : dans le chat de la partie, `/cheats` donne la liste (`/gold`, `/level`, `/full`, `/cooldown`, `/god`, `/map`). Le serveur les refuse dès qu'il y a des joueurs dans les deux camps, même si l'un d'eux est parti. Seul celui qui tape voit la réponse ; ses alliés voient qu'une triche a servi. `!cheats`, `!gold`… marchent aussi. Les gestes se tapent aussi `!dance`, `!taunt`, `!laugh`, `!joke`.

Chat de la partie : Entrée parle à l'équipe, Maj+Entrée à tout le monde. Ping : G puis clic gauche, Alt+clic gauche, ou le bouton « ! » à côté de la petite carte.

Jouer dans une fenêtre : dans `Game\DATA\CFG\game.cfg`, section `[General]`, il faut `Windowed=1` et aussi `UserSetResolution=1`, sinon le client reprend le plein écran.

VSync : le client de 2009 n'a pas d'option pour cela et demande toujours à Direct3D de ne pas attendre l'écran. Au double clic, le lanceur met à côté du jeu un petit `d3d9.dll` à nous, qui passe tout à celui de Windows et ne change que cette valeur (source et construction : `src/Amberline.Beta2009.VSync`). L'exe du jeu n'est pas modifié. Pour la couper : `VSync=0` dans la section `[General]` du même `game.cfg` ; le fichier reste, parce qu'il sert aussi au clavier. S'il trouve un autre `d3d9.dll`, il n'y touche pas.

Clavier : le client de 2009 applique Maj deux fois, la seconde d'après un clavier américain ; sur un clavier français, ni les chiffres ni « / » ne sortaient dans le chat. Le même `d3d9.dll` corrige cela en mémoire, pavé numérique compris.

Effets : le client de 2009 déplace les personnages à chaque image, mais les effets des sorts 30 fois par seconde seulement ; ils sautillaient derrière ce qu'ils suivent. Le même `d3d9.dll` les fait avancer à chaque image, en mémoire (`effects.c`). Les particules naissent toujours au rythme d'origine, 30 fois par seconde, car leur nombre en dépend. Pour retrouver l'ancien mouvement : `SmoothEffects=0` dans la section `[General]` de `game.cfg`.

Choisir ses touches : `Beta2009Server.exe --keys` ouvre une fenêtre où l'on clique sur une action puis sur la nouvelle touche. Trois dispositions sont prêtes : celle de 2009, et D et F pour les sorts d'invocateur, en QWERTY et en AZERTY (où la grande carte reste sur la touche M). Les choix sont gardés avec le compte Windows, dans `%APPDATA%\Beta 2009\keys.json`, donc pour toutes les copies de la bêta sur le PC et après une mise à jour. Avant chaque partie, le lanceur les écrit dans `Game\DATA\CFG\Input.ini`, que le client lit avant `defaults\Input.ini` ; le fichier d'origine ne change pas. Le jeu nomme les touches par leur place : `[q]` est la touche A d'un clavier français. Il écrit toujours Q, W, E, R, A et S sur ses icônes ; notre `d3d9.dll` y met les touches choisies, en mémoire. La touche `[,]` (`;` en AZERTY) ne marche pas dans le client, la touche à droite de Maj gauche n'a pas été essayée : la fenêtre refuse les deux. Et le chat reste sur Entrée.

Essayer sans le lobby : `--play=<clé>` démarre la partie tout de suite, pour des clients lancés à la main avec cette clé. `--players=<1 à 10>` ajoute des joueurs, un camp puis l'autre, `--first-wave=<secondes>` change la première vague, `--siege=<secondes>` fait tomber les bâtiments du milieu adverse un par un, `--camp=<1 à 12>` place le premier champion à côté d'un camp de monstres, qui apparaît tout de suite.

Champions joués par le serveur : dans le lobby, le créateur de la partie les ajoute avec le bouton des bots de chaque équipe (Easy ou Medium). Sans le lobby, `--bots=<n>` en ajoute n par équipe (cinq champions au plus par équipe), et `--bot-level=1` les met en Medium. En Medium, ils prennent aussi des camps de la jungle, le dragon et le Baron.

Vérifier les règles sans client, plus vite que le temps réel (les fichiers du client 2009 sont lus, pas copiés) :

    dotnet run --project tests/Amberline.Beta2009.Checks -c Release -- <dossier Game>

Avec l'archive des sorts en second argument, il vérifie aussi les sorts et les objets (une à deux minutes).

## Deux façons de jouer

**Seul, sur son PC** (sans rien changer) : le nom tapé à la connexion devient le nom du joueur, n'importe quel mot de passe passe. Les maîtrises, les pages de runes, les runes gagnées et les résultats sont gardés, par nom, dans `maitrises.json`, `runes.json`, `runes-gagnees.json` et `resultats.json` à côté de l'exe.

**À plusieurs, sur un serveur** :

    Beta2009Server --serveur=<dossier de données>      sur le serveur
    Beta2009Server --rejoindre=<serveur.json>          chez le joueur ; inutile si serveur.json est à côté de l'exe

Le client de 2009 ne parle qu'à l'exe du joueur, sur 127.0.0.1. L'exe envoie le lobby et le chat au serveur par une seule connexion chiffrée (TLS), et vérifie la clé du serveur grâce à `serveur.json`. La partie va directement au serveur, un port UDP par partie. Le compte se crée sur la page `https://<serveur>:24090/register` ; « Create Account » et « Forgot My Password », dans le menu du jeu, y mènent, ou à la page donnée par `Page` dans `serveur.json` (`MenuLinks` remplace ces adresses dans la copie du joueur, à chaque démarrage). Seul, sans serveur, le menu reprend ses adresses de 2009.

**Ports sur le PC du joueur.** Des serveurs pour d'autres versions du jeu prennent 2099 à 2299, 5222 et 8390 à 8396 sur 127.0.0.1. Celui-ci doit pouvoir tourner en même temps, donc le lanceur (double clic) a les siens, choisis à chaque démarrage et écrits dans `Air\lol.properties` ; si l'un est pris, il passe au suivant de la même dizaine :

| | En ligne | Seul |
|---|---|---|
| Lobby (`remoting_port`, `messaging_port`) | 24210 | 24215 |
| Menu et lanceur (`maestro_port`) | 24220 | 24225 |
| Jeu et lanceur | 24230 | 24235 |
| Partie (UDP) | celui du serveur | 24245 |
| Chat (`xmpp_server_url`) | 127.0.0.209:5222 | 127.0.0.214:5222 |

Le menu ne peut pas changer le port du chat, seulement son adresse. Le lanceur donne aussi au menu un identifiant AIR à lui (`LolClient2009`, `LolClient2009-Seul`), parce que toutes les versions s'appellent `LolClient` et qu'AIR n'en ouvre qu'une à la fois. Seul le dossier `Client` à côté du lanceur est modifié. Le même lanceur ne s'ouvre pas deux fois. Un seul jeu de la bêta à la fois : le client de 2009 ferme lui-même une autre partie de la même version. Lancé avec des options (`--client`, `--lobby-port`...), l'exe garde les anciens ports : 2099, 5222, 8393, 8390, 5119.

Chat : dans `Air\lol.properties`, il faut `startChat=true` et `xmpp_use_ssl=false`. Avec `startChat=false`, tout marche sauf le chat.

**`Air\lol.properties` doit garder des fins de ligne Windows (CRLF).** Avec des fins de ligne LF, le client lit tout le fichier comme une seule entrée fausse et se connecte à l'ancien serveur officiel : la connexion échoue et `server.log` ne montre aucune connexion. Le Bloc-notes garde les CRLF ; beaucoup de scripts et d'éditeurs écrivent des LF. Au double clic, le lanceur répare ces fins de ligne avant d'ouvrir le menu et l'écrit dans `server.log` ; à part cela, il n'écrit dans ce fichier que les ports et l'adresse du chat. Il ne le fait que pour le dossier `Client` à côté du sien, et si le fichier contient `host=127.0.0.1`.

Au premier lancement sans dossier `Client`, l'exe demande où est la copie de la bêta et en prépare une à part.

La copie du joueur est réglée en plein écran à la taille de l'écran (1920 de large au plus quand l'écran le permet) et en qualité moyenne (celle que la bêta choisit pour un ordinateur moyen), sauf les effets des sorts, en qualité haute : en moyenne, le client ne les anime que 20 fois par seconde au lieu de 30. Une copie faite avant ce changement y passe une seule fois (`EffectsRaised` dans game.cfg). Ensuite il ne touche plus à ces réglages : les options du jeu y écrivent. `--essai=<serveur.json>` essaie un serveur comme deux joueurs, sans client.

Installation sur un serveur Windows, commandes d'administration, sauvegarde : `deploiement/vps/LISEZ-MOI.md`. Sur un serveur Linux : `deploiement/linux/LISEZ-MOI.md`.

Vérifier les comptes, le lobby, le chat et les entrées hostiles, sans client ni fichier du jeu :

    dotnet run --project tests/Amberline.Beta2009.LobbyChecks -c Release

Maîtrises : le lobby montre l'arbre de la bêta (30 points), le serveur vérifie chaque choix et le garde avec le compte. `Checks` compare l'arbre et les emplacements de runes aux fichiers de la bêta.

Runes : chacun a les 85 runes supérieures, et garde celles gagnées avant. Il y a trois pages. Un serveur peut aussi suivre la règle de la bêta (`RunesAreWon` à `true`) : chacun part sans rune, en tire au hasard dans « Get Runes » jusqu'à 90 et les échange dans « Combiner ». Le serveur vérifie la couleur et l'emplacement, garde les pages avec le compte et donne à la partie les runes de la page choisie. Les noms viennent de `Game/DATA/Menu/fontconfig_en_US.txt` ; sans ce fichier, le lobby écrit « Rune 5255 ».

## Hosting your own server (English)

You need the files listed at the top of this page. No game file comes with this repository. The server's own messages are in French.

1. Start the server once with an empty data folder. It writes `reglages.json` there, then stops:

       Beta2009Server --serveur=<data folder>

   On Linux, the players' launcher is still a Windows program: put a Windows build of this project in a `lanceur` folder next to the server, as `Beta2009Server.exe`. Otherwise the sign-up page has nothing to download.

2. Fill in `reglages.json`, then start it again with the same command:
   - `PublicAddress`: the IPv4 address the players connect to. On a home network, the address of that computer there.
   - `PublicName`: optional, a host name that leads straight to this computer, such as `beta.example.org`. Launchers then keep the name instead of the address, so the server can move.
   - `ListenAddress`: `0.0.0.0` to let other computers in. With `127.0.0.1`, only this computer can connect.
   - `GameFolder`: a folder with `HeroPak_client.zip` and `Map1.zip`, both from the `Game` folder of the beta. Add `Map2.zip` to offer the winter map too.
   - `NormalTeamSizes`: the team sizes players can queue for under "Normal Game", such as `"5"` (the default) or `"3,5"`. A game starts once two full teams are waiting. Empty for no queue.
   - `RunesAreWon`: `false` (the default) gives every greater rune to everybody, who also keep those won before. `true` for runes as in the beta: players start with none, take random ones with "Get Runes", up to 90, and trade them in "Combiner".
   - `sorts-2009.zip` goes next to the program, as for a single player. So does `champions-abandonnes.zip`, if you want the unreleased champions: restart the server, and give the same file to the players, who put it next to their launcher. A player without it can still play, but nobody can pick these champions in their games.
3. Open TCP port 24090 and UDP ports 24100 to 24109 in your firewall, and on your router if players come from the Internet.
4. The server writes `serveur.json` in its data folder. Give that file to your players. It goes next to the launcher (`Beta2009Server.exe` in the player's folder), in place of any other `serveur.json`. Copy the whole file, not only the address: it also holds the key that the launcher checks. A `Page` line left from another server would send your players there.

**Creating an account.** Click "Create Account" on the login screen, or open `https://<server address>:24090/register` in a browser. The browser warns about the certificate, because the server made it itself: go on to the page. Then log in to the game with that username and password. An account belongs to one server, so an account from another server does not work on yours.

**Changing keys.** The "Beta 2009 - Keys" icon on the desktop, or `Beta2009Server.exe --keys`, opens a window for that, with D and F for summoner spells as a ready layout.

If "Create Account" opens the page of another server, your launcher is an older one. Open the address above by hand, or update the server and the launcher.

## Licence

Le code de ce dépôt est sous licence MIT : voir `LICENSE`. Les parties reprises d'autres projets gardent leurs propres mentions, dans `src/Amberline.Rtmp`.

Cette licence ne couvre que le code. Le jeu, ses noms, ses textes et ses images appartiennent à leurs propriétaires. Les noms et les courtes citations de textes du jeu présents dans le code n'en font pas partie.
