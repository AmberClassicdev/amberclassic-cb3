#!/usr/bin/env bash
# Fait le paquet Linux : le serveur, le lanceur Windows à donner aux joueurs, beta2009.sh. Il faut le SDK .NET 10. Rien n'est publié.
#   construire.sh <dossier de sortie, nouveau> [--lanceur <Beta2009Server.exe>]
# --lanceur met cet exe au lieu de celui de cette version : il doit garder tout ce que savent faire les lanceurs déjà chez les joueurs.
set -euo pipefail
mourir() { printf 'ERREUR : %s\n' "$*" >&2; exit 1; }
[ $# = 1 ] || { [ $# = 3 ] && [ "$2" = --lanceur ]; } || { sed -n '3s/^#   //p' "$0" >&2; exit 2; }
SORTIE=$1 LANCEUR=${3:-}
[ ! -e "$SORTIE" ] || mourir "$SORTIE existe déjà."
[ -z "$LANCEUR" ] || [ "$(head -c 2 "$LANCEUR")" = MZ ] || mourir "$LANCEUR n'est pas un programme Windows."
ICI=$(cd "$(dirname "$0")" && pwd); RACINE=$(cd "$ICI/../.." && pwd)
[ -z "$(git -C "$RACINE" status --porcelain)" ] || mourir "des changements ne sont pas dans un commit : le paquet doit nommer une version exacte."
VERSION=$(git -C "$RACINE" rev-parse --short=9 HEAD)
mkdir -p "$SORTIE"; SORTIE=$(cd "$SORTIE" && pwd)
TRAVAIL=$(mktemp -d "$SORTIE/travail.XXXXXX"); trap 'rm -rf "$TRAVAIL"' EXIT
NOM=beta-2009-$VERSION-linux-x64; P=$TRAVAIL/$NOM; mkdir -p "$P/Serveur/lanceur"
publier() { dotnet publish "$RACINE/src/Amberline.Beta2009" -c Release -r "$1" --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$TRAVAIL/$1" -v quiet -nologo; }
publier linux-x64
install -m 755 "$TRAVAIL/linux-x64/Beta2009Server" "$P/Serveur/Beta2009Server"
if [ -z "$LANCEUR" ]; then publier win-x64; LANCEUR=$TRAVAIL/win-x64/Beta2009Server.exe; fi
install -m 644 "$LANCEUR" "$P/Serveur/lanceur/Beta2009Server.exe"
install -m 755 "$ICI/beta2009.sh" "$P/"; install -m 644 "$ICI/beta-2009.service" "$ICI/LISEZ-MOI.md" "$P/"
echo "$VERSION" > "$P/VERSION"
(cd "$P" && find . -type f ! -name SHA256SUMS -printf '%P\n' | LC_ALL=C sort | xargs -d '\n' sha256sum > SHA256SUMS)
tar -C "$TRAVAIL" --owner=0 --group=0 --numeric-owner -czf "$SORTIE/$NOM.tar.gz" "$NOM"
(cd "$SORTIE" && sha256sum "$NOM.tar.gz" > "$NOM.tar.gz.sha256")
echo "Paquet : $SORTIE/$NOM.tar.gz"
