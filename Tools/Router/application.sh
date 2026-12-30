#!/bin/sh
# Replaces the application on the SD card with the archive sent by deploy.ps1.
# Usage, on the router: sh application.sh <archive>
# The new files are extracted beside the current ones, which are only replaced when everything is there.
# The folder of the encrypted files is never touched.
stop() { echo "ARRET : $1"; exit 1; }

ARCHIVE=$1
[ -f "$ARCHIVE" ] || stop "l'archive de l'application est absente."
[ -f "$(dirname "$0")/settings.sh" ] || stop "settings.sh est absent : le copier a cote de ce script."
. "$(dirname "$0")/settings.sh"
case "$APP" in /*/*/*) ;; *) stop "APP n'est pas un dossier d'application valable." ;; esac

# Without the SD card the files would go to the memory of the router, and disappear at the next start
parent=$(dirname "$APP")
while [ ! -d "$parent" ]; do parent=$(dirname "$parent"); done
case "$(df -P "$parent" 2>/dev/null | awk 'NR==2 {print $6}')" in
  ''|/|/tmp|/tmp/mountd|/overlay|/rom) stop "la carte SD n'est pas a l'emplacement prevu : verifier APP dans settings.sh (dossiers vus : $(ls /tmp/mountd 2>/dev/null | tr '\n' ' '))." ;;
esac
model=$APP
[ -d "$APP" ] || model=$parent
owner=$(ls -ldn "$model" | awk '{print $3 ":" $4}')

rm -rf "$APP.new"
mkdir -p "$APP.new" || stop "dossier impossible a creer sur la carte SD."
tar -xzf "$ARCHIVE" -C "$APP.new" || { rm -rf "$APP.new"; stop "copie incomplete : l'application en place n'a pas change."; }
for f in index.html service-worker.js service-worker-assets.js _framework; do
  [ -e "$APP.new/$f" ] || { rm -rf "$APP.new"; stop "$f est absent de l'archive : l'application en place n'a pas change."; }
done
# Some file systems of SD cards have no owner nor permissions
chown -R "$owner" "$APP.new" 2>/dev/null
chmod -R u+rwX,go+rX "$APP.new" 2>/dev/null

rm -rf "$APP.old"
if [ -d "$APP" ]; then mv "$APP" "$APP.old" || stop "l'application en place n'a pas pu etre remplacee."; fi
if ! mv "$APP.new" "$APP"; then
  [ -d "$APP.old" ] && mv "$APP.old" "$APP"
  stop "la nouvelle application n'a pas pu etre mise en place."
fi
rm -rf "$APP.old" "$ARCHIVE"
echo "OK    Application copiee sur la carte SD"
