#!/bin/sh
# Serves the application from the SD card, and relays the folder of the encrypted files under its address (/sync/).
# Usage, on the router, after certificate.sh: sh site.sh
# The previous web server file is kept and put back if anything fails.
umask 077
BASE=/etc/coffre
CONF=/etc/nginx/conf.d/zz-coffre.conf # the name starts with zz so that the router's own site stays the default one
KEEP=/etc/sysupgrade.conf
OLD=$BASE/zz-coffre.conf.avant

stop() { echo "ARRET : $1"; exit 1; }
reload() { nginx -s reload >/dev/null 2>&1; }
undo() {
  if [ -f "$OLD" ]; then cp "$OLD" "$CONF"; else rm -f "$CONF"; fi
  reload
  stop "$1 La configuration precedente a ete remise."
}
get() { curl -s -m 20 --resolve "$SITE:443:$LAN" "$@"; }
admin() { [ "$(curl -s -m 10 -o /dev/null -w '%{http_code}' http://$LAN/)" = 200 ]; }

[ -f "$(dirname "$0")/settings.sh" ] || stop "settings.sh est absent : le copier a cote de ce script."
. "$(dirname "$0")/settings.sh"
network=$(echo "${LAN%.*}" | sed 's/\./\\./g')
data_host=$(echo "$DATA" | cut -d/ -f3)
[ -s "$BASE/tls/cert.pem" ] || stop "le certificat est absent : lancer d'abord certificate.sh."
for f in index.html service-worker.js service-worker-assets.js _framework; do
  [ -e "$APP/$f" ] || stop "$APP/$f est absent : copier d'abord l'application sur la carte SD."
done
[ "$(curl -sk -m 10 -X PROPFIND -H "Depth: 1" -o /dev/null -w '%{http_code}' "$DATA/")" = 401 ] || stop "le dossier des fichiers chiffres ne repond pas en WebDAV, ou ne demande pas de mot de passe."
admin || stop "la page d'administration ne repond pas deja avant le changement."
rm -f "$OLD"
if [ -f "$CONF" ]; then cp "$CONF" "$OLD" || stop "sauvegarde de la configuration impossible."; fi

cat > "$CONF" <<END
# The default limit of this router (32) is too small for the site name
server_names_hash_bucket_size 128;
server {
    listen 80;
    listen [::]:80;
    server_name $SITE;
    return 301 https://$SITE\$request_uri;
}
server {
    listen 443 ssl;
    listen [::]:443 ssl;
    server_name $SITE;
    ssl_certificate $BASE/tls/cert.pem;
    ssl_certificate_key $BASE/tls/key.pem;
    if (\$remote_addr !~ "^$network\.[0-9]+\$") { return 403; }

    root $APP;
    index index.html;
    gzip_static on;
    types {
        text/html html;
        text/css css;
        text/javascript js;
        application/json json;
        application/wasm wasm;
        image/png png;
        image/jpeg jpg;
        image/svg+xml svg;
        image/x-icon ico;
        font/woff2 woff2;
    }
    default_type application/octet-stream;

    add_header Content-Security-Policy "frame-ancestors 'none'" always;
    add_header X-Content-Type-Options "nosniff" always;
    add_header Referrer-Policy "no-referrer" always;
    add_header Cache-Control "no-cache" always;

    # Encrypted files of the devices, relayed to the WebDAV server
    client_max_body_size 20m;
    proxy_set_header Host $data_host;
    # A folder is only listed with its direct content, but can only be deleted whole
    set \$vaultdepth 1;
    set \$vaultrequest "\$request_method \$uri";
    if (\$vaultrequest ~ "^DELETE .*/\$") { set \$vaultdepth infinity; }
    proxy_set_header Depth \$vaultdepth;
    # Without this the browser would open its own password window
    proxy_hide_header WWW-Authenticate;
    # Only "name.enc", in the folder of a user or in the main one, and only the useful methods.
    # Named captures: the test of the method would clear the numbered ones.
    location ~ "^/sync/(?<vaultfile>(?:[a-z0-9_-]+/)?[A-Za-z0-9_-]+\.enc)\$" {
        if (\$request_method !~ "^(?:GET|HEAD|PUT|DELETE)\$") { return 405; }
        proxy_pass $DATA/\$vaultfile;
    }
    # The folder of a user can be listed, created and deleted: the application only deletes an empty one, after a renaming
    location ~ "^/sync/(?<vaultfolder>[a-z0-9_-]+/)\$" {
        if (\$request_method !~ "^(?:PROPFIND|MKCOL|DELETE)\$") { return 405; }
        proxy_pass $DATA/\$vaultfolder;
    }
    # The main folder can only be listed: deleting it would delete the files of everybody
    location = /sync/ {
        if (\$request_method != PROPFIND) { return 405; }
        proxy_pass $DATA/;
    }
    location ~ "^/sync" { return 404; }

    # A missing file is an error; any other address is a page of the application
    location ~ \.[a-z0-9]+\$ { try_files \$uri =404; }
    location / { try_files \$uri /index.html; }
}
END
nginx -t 2>"$BASE/nginx.log" || { cat "$BASE/nginx.log"; undo "configuration web refusee."; }
reload || undo "rechargement impossible."
sleep 3
admin || undo "la page d'administration ne repondait plus."
echo "OK    L'administration du routeur repond toujours"
get "https://$SITE/" | cmp -s - "$APP/index.html" || undo "l'application ne repondait pas."
echo "OK    L'application repond"
code() { get -o /dev/null -w '%{http_code}' "$@"; }
[ "$(code -X PROPFIND "https://$SITE/sync/")" = 401 ] || undo "le dossier ne repondait pas a la nouvelle adresse."
[ "$(code "https://$SITE/sync/essai-absent.enc")" != 200 ] || undo "un fichier etait lisible sans mot de passe."
echo "OK    /sync/ mene au dossier et demande un mot de passe"
get -D - -o /dev/null -X PROPFIND "https://$SITE/sync/" | grep -qi '^WWW-Authenticate' && undo "la fenetre de mot de passe du navigateur se serait ouverte."
[ "$(code -X MOVE "https://$SITE/sync/a.enc")" = 405 ] || undo "une commande inutile etait acceptee."
[ "$(code -X DELETE "https://$SITE/sync/")" = 405 ] || undo "le dossier principal pouvait etre supprime."
# For a folder that does not exist, the WebDAV server of the router may answer without asking for a password
direct() { curl -sk -m 10 -o /dev/null -w '%{http_code}' -X "$1" -H "Depth: $2" "$DATA/essai-absent/"; }
[ "$(code -X PROPFIND "https://$SITE/sync/essai-absent/")" = "$(direct PROPFIND 1)" ] || undo "les dossiers des utilisateurs ne repondaient pas."
[ "$(code -X DELETE "https://$SITE/sync/essai-absent/")" = "$(direct DELETE infinity)" ] || undo "un ancien dossier vide ne pouvait pas etre supprime."
[ "$(code "https://$SITE/sync/autre.txt")" = 404 ] || undo "un autre type de fichier etait accepte."
echo "OK    Seuls les fichiers .enc et les commandes utiles passent"
grep -qxF "$CONF" "$KEEP" || echo "$CONF" >> "$KEEP"
echo "Termine."
