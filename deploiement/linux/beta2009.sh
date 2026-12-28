#!/usr/bin/env bash
# Le serveur de la bêta 2009 sur un serveur Linux, comme service systemd. À lancer avec sudo.
#   beta2009.sh installer     --reprise <C:\Beta2009 copié : dossier ou .tar.gz> --ip <IPv4> [--nom <nom>]
#   beta2009.sh reprendre     --reprise <copie plus récente> [--ip <IPv4>] [--nom <nom>] [--maintenant]
#   beta2009.sh mettre-a-jour [--maintenant]
#   beta2009.sh retour        [--maintenant]
#   beta2009.sh gerer         [--comptes, --bannir=nom... ; sans rien : le menu]
# Partout : --dossier <chemin> pour un autre dossier que /opt/beta-2009.
# installer et mettre-a-jour se lancent depuis le paquet décompressé. Détails : LISEZ-MOI.md.
set -euo pipefail
umask 022
SERVICE=beta-2009 COMPTE=beta2009 D=/opt/beta-2009
ICI=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
mourir() { printf 'ERREUR : %s\n' "$*" >&2; exit 1; }
usage() { sed -n '3,8s/^#   //p' "${BASH_SOURCE[0]}" >&2; exit 2; }

[ $# -ge 1 ] || usage
ACTION=$1; shift
REPRISE='' IP='' NOM='' MAINTENANT='' RESTE=()
while [ $# -gt 0 ]; do
  case $1 in
    --reprise|--ip|--nom|--dossier)
      [ $# -ge 2 ] || usage
      case $1 in --reprise) REPRISE=$2;; --ip) IP=$2;; --nom) NOM=$2;; --dossier) D=${2%/};; esac
      shift 2;;
    --maintenant) MAINTENANT=1; shift;;
    *) [ "$ACTION" = gerer ] || usage; RESTE+=("$1"); shift;;
  esac
done
# Ce chemin entre dans le fichier du service et dans sed.
[[ $D =~ ^(/[A-Za-z0-9._-]+)+$ ]] || mourir "le dossier doit être un chemin complet, avec seulement des lettres, chiffres, points, tirets et _."
[ "$(id -u)" = 0 ] || mourir "à lancer avec sudo."
UNITE=/etc/systemd/system/$SERVICE.service
DATE=$(date +%Y%m%d-%H%M%S)
NEUF=''
trap '[ -z "$NEUF" ] || rm -rf -- "$NEUF"' EXIT

installe() { [ -f "$D/beta-2009.txt" ] && [ -x "$D/Serveur/Beta2009Server" ] || mourir "pas de bêta 2009 dans $D."; }
paquet() {
  [ -f "$ICI/SHA256SUMS" ] || mourir "à lancer depuis le paquet décompressé."
  (cd "$ICI" && sha256sum --quiet -c SHA256SUMS) || mourir "paquet abîmé : le décompresser de nouveau. Rien n'a changé."
}
reglage() { python3 -I -c 'import json, sys; v = json.load(open(sys.argv[1], encoding="utf-8")).get(sys.argv[2]); print("" if v is None else v)' "$D/donnees/reglages.json" "$1"; }
# Une partie en cours tient un port UDP.
libre() {
  [ -z "$MAINTENANT" ] && systemctl is-active --quiet $SERVICE || return 0
  local un der
  un=$(reglage FirstGamePort); der=$(reglage LastGamePort)
  if ss -Hlun | awk -v a="${un:-24100}" -v b="${der:-24109}" '{n=split($4,p,":"); if (p[n]+0>=a && p[n]+0<=b) t=1} END{exit !t}'; then
    mourir "une partie est en cours. Attendre sa fin, ou ajouter --maintenant pour la couper. Rien n'a changé."; fi
}
serveur() { (cd "$D/donnees" && runuser -u $COMPTE -- env HOME="$D/donnees" "$@"); }
unite() { sed "s|@DOSSIER@|$D|g" "$D/Serveur/beta-2009.service" > $UNITE; systemctl daemon-reload; }
journal() { echo "Voir : journalctl -u $SERVICE et $D/donnees/serveur.log"; }
# Vrai quand la page répond et que le même programme tient toujours quelques secondes après.
sain() {
  local port adresse pid
  port=$(reglage TcpPort); adresse=$(reglage ListenAddress); if [ "$adresse" = 0.0.0.0 ]; then adresse=127.0.0.1; fi
  for _ in $(seq 1 60); do
    pid=$(systemctl show -p MainPID --value $SERVICE)
    # Le certificat est celui du serveur lui-même.
    if [ "$pid" != 0 ] && curl -ksS --noproxy '*' -m 3 -o /dev/null "https://$adresse:${port:-24090}/account" 2>/dev/null; then
      sleep 3
      if [ "$(systemctl show -p MainPID --value $SERVICE)" = "$pid" ]; then return 0; fi
    fi
    sleep 1
  done
  return 1
}
droits() { chown -R root:root "$1"; chmod -R u+rwX,go+rX,go-w "$1"; }
prive() { chown -R $COMPTE:$COMPTE "$1"; chmod -R u+rwX,go= "$1"; }
# Le programme du paquet, avec les archives que l'ancien dossier avait à côté du sien.
programme() { # destination, ancien dossier Serveur
  cp -R "$ICI/Serveur" "$1"; cp "$ICI/beta-2009.service" "$ICI/VERSION" "$1/"
  local f
  for f in "$2"/*.zip; do if [ -f "$f" ] && [ ! -e "$1/$(basename "$f")" ]; then cp "$f" "$1/"; fi; done
  droits "$1"; chmod 755 "$1/Beta2009Server"
}
# Windows ne distingue pas les majuscules, Linux si : chaque fichier que le serveur ouvre reprend son nom exact.
exact() { # dossier, chemin attendu dedans
  local ou=$1 partie trouve; local -a parties
  IFS=/ read -ra parties <<<"$2"
  for partie in "${parties[@]}"; do
    if [ ! -e "$ou/$partie" ]; then
      trouve=$(find "$ou" -mindepth 1 -maxdepth 1 -iname "$partie" -print -quit)
      [ -n "$trouve" ] || return 1
      mv "$trouve" "$ou/$partie"
    fi
    ou=$ou/$partie
  done
}
# Lit la copie du dossier Windows dans $NEUF/copie, sans rien changer à l'original.
lire_reprise() {
  [ -n "$REPRISE" ] || usage
  if [ -z "$IP" ] && [ -f "$D/donnees/reglages.json" ]; then IP=$(reglage PublicAddress); fi
  if [ -z "$NOM" ] && [ -f "$D/donnees/reglages.json" ]; then NOM=$(reglage PublicName); fi
  python3 -I -c 'import ipaddress, sys; ipaddress.IPv4Address(sys.argv[1])' "$IP" 2>/dev/null || mourir "--ip est l'adresse IPv4 publique de ce serveur."
  [[ -z $NOM || $NOM =~ ^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$ ]] || mourir "--nom est un nom comme beta.exemple.fr, sans https:// ni port."
  mkdir -p "$(dirname "$D")"; NEUF=$(mktemp -d "$D.neuf-XXXXXX"); mkdir "$NEUF/copie"
  if [ -d "$REPRISE" ]; then
    local source=$REPRISE part
    if [ ! -d "$source/donnees" ] && [ -d "$source/Beta2009/donnees" ]; then source=$source/Beta2009; fi
    for part in donnees Game Serveur; do if [ -d "$source/$part" ]; then cp -R --no-preserve=ownership "$source/$part" "$NEUF/copie/"; fi; done
  elif [ -f "$REPRISE" ]; then
    tar -xzf "$REPRISE" -C "$NEUF/copie" --no-same-owner --no-same-permissions || mourir "archive illisible : $REPRISE. Rien n'a changé."
    if [ ! -d "$NEUF/copie/donnees" ] && [ -d "$NEUF/copie/Beta2009/donnees" ]; then mv "$NEUF/copie" "$NEUF/dehors"; mv "$NEUF/dehors/Beta2009" "$NEUF/copie"; fi
  else mourir "$REPRISE n'existe pas."; fi
  local c=$NEUF/copie f
  [ -z "$(find "$c" -type l -print -quit)" ] || mourir "la copie contient un lien. Rien n'a changé."
  for f in donnees/reglages.json donnees/cle-du-serveur.pfx Game/HeroPak_client.zip Game/Map1.zip Serveur/sorts-2009.zip; do
    exact "$c" "$f" || mourir "$f manque dans la copie. Rien n'a changé."; done
  [ -d "$c/donnees/comptes" ] || mourir "donnees/comptes manque dans la copie. Rien n'a changé."
  exact "$c" Game/Map2.zip || echo "Sans Map2.zip : pas de carte d'hiver."
  exact "$c" Serveur/champions-abandonnes.zip || echo "Sans champions-abandonnes.zip : pas de champions [BETA]."
  exact "$c" Game/DATA/Menu/fontconfig_en_US.txt || echo "Sans fontconfig_en_US.txt : les runes n'ont qu'un numéro."
  rm -f "$c/donnees/en-marche"
  # Seulement ce qui dépend de la machine. Tout le reste, même inconnu ici, est gardé.
  python3 -I - "$c/donnees/reglages.json" "$D/Game" "$IP" "$NOM" <<'PY' || mourir "reglages.json illisible. Rien n'a changé."
import json, sys
chemin, jeu, ip, nom = sys.argv[1:]
r = json.load(open(chemin, encoding="utf-8-sig"))
r["GameFolder"], r["PublicAddress"] = jeu, ip
if r.get("ListenAddress") != "127.0.0.1": r["ListenAddress"] = "0.0.0.0"
if nom: r["PublicName"] = nom
json.dump(r, open(chemin, "w", encoding="utf-8"), indent=2, ensure_ascii=False)
PY
}
bilan() {
  echo "La bêta 2009 tourne : version $(cat "$D/Serveur/VERSION" 2>/dev/null || echo inconnue), $(find "$D/donnees/comptes" -maxdepth 1 -name '*.json' ! -name 'illisible-*' | wc -l) fichiers de comptes."
  if [ "$(reglage ListenAddress)" = 127.0.0.1 ]; then echo "Elle est fermée : ListenAddress vaut 127.0.0.1 dans reglages.json."
  else echo "À ouvrir dans le pare-feu et chez l'hébergeur : TCP $(reglage TcpPort), UDP $(reglage FirstGamePort)-$(reglage LastGamePort). Rien d'autre."; fi
}

case $ACTION in
installer)
  [ ! -e "$D" ] || mourir "$D existe déjà. Pour une nouvelle version : mettre-a-jour ; pour des données plus récentes : reprendre."
  [ ! -e $UNITE ] || mourir "un service $SERVICE existe déjà."
  for c in python3 curl ss runuser; do command -v $c >/dev/null || mourir "il manque $c."; done
  paquet; lire_reprise
  id $COMPTE >/dev/null 2>&1 || useradd --system --no-create-home --home-dir "$D/donnees" --shell /usr/sbin/nologin $COMPTE
  mkdir "$NEUF/tout"
  programme "$NEUF/tout/Serveur" "$NEUF/copie/Serveur"
  mv "$NEUF/copie/donnees" "$NEUF/copie/Game" "$NEUF/tout/"
  droits "$NEUF/tout/Game"; prive "$NEUF/tout/donnees"
  echo 'Dossier du serveur de la bêta 2009.' > "$NEUF/tout/beta-2009.txt"
  cp "$ICI/beta2009.sh" "$ICI/LISEZ-MOI.md" "$NEUF/tout/"; chmod 755 "$NEUF/tout" "$NEUF/tout/beta2009.sh"
  mv "$NEUF/tout" "$D"
  # Le serveur demande 1 Mo d'attente pour ce que les joueurs envoient pendant qu'il calcule ; Linux en donne cinq fois moins par défaut.
  if [ "$(cat /proc/sys/net/core/rmem_max 2>/dev/null || echo 1048576)" -lt 1048576 ]; then
    echo 'net.core.rmem_max = 1048576' > /etc/sysctl.d/90-beta-2009.conf
    sysctl -q -p /etc/sysctl.d/90-beta-2009.conf || echo "net.core.rmem_max n'a pas pu être changé."; fi
  unite; systemctl enable --quiet --now $SERVICE
  sain || mourir "installée dans $D, mais elle ne répond pas. $(journal)"
  bilan;;
reprendre)
  installe; libre; lire_reprise
  systemctl stop $SERVICE
  prive "$NEUF/copie/donnees"; droits "$NEUF/copie/Game"
  for p in donnees Game; do mv "$D/$p" "$D/$p.avant-$DATE"; mv "$NEUF/copie/$p" "$D/$p"; done
  for f in "$NEUF"/copie/Serveur/*.zip; do install -m 644 "$f" "$D/Serveur/"; done
  systemctl start $SERVICE
  sain || mourir "les données sont remplacées, mais le serveur ne répond pas. Les précédentes : $D/donnees.avant-$DATE. $(journal)"
  bilan; echo "Les données et le jeu d'avant sont gardés : *.avant-$DATE dans $D. À supprimer à la main.";;
mettre-a-jour)
  installe; paquet; libre
  NEUF=$(mktemp -d "$D.neuf-XXXXXX"); chmod 755 "$NEUF"
  programme "$NEUF/Serveur" "$D/Serveur"
  serveur "$NEUF/Serveur/Beta2009Server" "--serveur=$D/donnees" --sauvegarder || mourir "la sauvegarde a échoué. Rien n'a changé."
  cp "$D/donnees/reglages.json" "$NEUF/reglages.json"
  systemctl stop $SERVICE
  rm -rf "$D/Serveur.precedent"; mv "$D/Serveur" "$D/Serveur.precedent"; mv "$NEUF/Serveur" "$D/Serveur"
  unite; systemctl start $SERVICE || :
  if sain; then install -m 755 "$ICI/beta2009.sh" "$D/"; install -m 644 "$ICI/LISEZ-MOI.md" "$D/"; bilan; exit 0; fi
  echo "La nouvelle version ne répond pas : l'ancienne revient." >&2
  systemctl stop $SERVICE || :
  rm -rf "$D/Serveur.refuse"; mv "$D/Serveur" "$D/Serveur.refuse"; mv "$D/Serveur.precedent" "$D/Serveur"
  cat "$NEUF/reglages.json" > "$D/donnees/reglages.json"
  unite; systemctl start $SERVICE
  sain || mourir "l'ancienne version ne répond pas non plus. $(journal)"
  mourir "mise à jour annulée, l'ancienne version tourne. La version refusée est dans $D/Serveur.refuse.";;
retour)
  installe; [ -x "$D/Serveur.precedent/Beta2009Server" ] || mourir "pas de version précédente."
  libre; systemctl stop $SERVICE
  mv "$D/Serveur" "$D/Serveur.echange"; mv "$D/Serveur.precedent" "$D/Serveur"; mv "$D/Serveur.echange" "$D/Serveur.precedent"
  unite; systemctl start $SERVICE
  sain || mourir "elle ne répond pas. $(journal)"
  bilan;;
gerer)
  installe; if [ ${#RESTE[@]} = 0 ]; then RESTE=(--gerer); fi
  serveur "$D/Serveur/Beta2009Server" "--serveur=$D/donnees" "${RESTE[@]}";;
*) usage;;
esac
