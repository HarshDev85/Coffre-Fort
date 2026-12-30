#!/bin/sh
# Gets a Let's Encrypt certificate for "*.DOMAIN" through DuckDNS and renews it automatically.
# Usage, on the router: sh certificate.sh [--test]
#   --test: asks for a test certificate, not accepted by browsers, to check the method first.
# Everything is in /etc/coffre. The messages have no accents: the router's terminal may not show them.
umask 077
BASE=/etc/coffre
HOME_DIR=$BASE/acme
ACME="$HOME_DIR/acme.sh"
KEEP=/etc/sysupgrade.conf
SOURCE=https://raw.githubusercontent.com/acmesh-official/acme.sh/3.1.8

stop() { echo "ARRET : $1"; exit 1; }

# Downloads one file and keeps it only if it is exactly the one that was checked
fetch() {
  curl -sSf -m 60 -o "$2.new" "$SOURCE/$1" || stop "telechargement impossible ($1)."
  sum=$(openssl dgst -sha256 "$2.new" | sed 's/.*= *//')
  [ "$sum" = "$3" ] || { rm -f "$2.new"; stop "le fichier $1 n'est pas celui attendu."; }
  mv "$2.new" "$2"
}

issue() {
  echo "Demande du certificat (1 a 3 minutes)..."
  "$ACME" --home "$HOME_DIR" --issue --force --server "$1" --dns dns_duckdns -d "*.$DOMAIN" --keylength ec-384 > "$BASE/certificat.log" 2>&1 \
    || { tail -n 15 "$BASE/certificat.log" | sed "s/${token:-no-token}/[token masque]/g"; stop "certificat non obtenu."; }
}

[ -f "$(dirname "$0")/settings.sh" ] || stop "settings.sh est absent : le copier a cote de ce script."
. "$(dirname "$0")/settings.sh"
cert="$HOME_DIR/*.${DOMAIN}_ecc/fullchain.cer"
is_real() { [ -s "$cert" ] && ! openssl x509 -in "$cert" -noout -issuer | grep -q STAGING; }
[ "$1" = --test ] && is_real && stop "un vrai certificat est deja en place, l'essai le remplacerait."

# 1. acme.sh in its own folder, and the DuckDNS token (asked once, then kept by acme.sh for the renewals)
mkdir -p "$HOME_DIR/dnsapi" || stop "dossier $HOME_DIR impossible a creer."
fetch acme.sh "$ACME" b605e8d65db2002d4c54d1f065d67c3317b7758cf1fe2ebb61bbefc5635d2c7b
fetch dnsapi/dns_duckdns.sh "$HOME_DIR/dnsapi/dns_duckdns.sh" 8be535b8d6270b7a37671da954d89c896df7af29c2f38d5029054ec315fe77af
chmod 700 "$ACME"
if ! grep -qs DuckDNS_Token "$HOME_DIR/account.conf"; then
  printf "Token DuckDNS (rien ne s'affiche) : "
  read -rs token; echo
  token=$(printf %s "$token" | tr -d ' \r\n')
  printf %s "$token" | grep -qE '^[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}$' || stop "ce n'est pas la forme d'un token DuckDNS."
  export DuckDNS_Token="$token"
fi

# 2. Certificate (skipped when a real one is already there)
if [ "$1" = --test ]; then
  issue letsencrypt_test
  echo "OK    Certificat d'essai obtenu : relancer sans --test."
  exit 0
fi
is_real || issue letsencrypt
is_real || stop "le certificat est encore celui d'essai."
echo "OK    Vrai certificat, valable jusqu'au $(openssl x509 -in "$cert" -noout -enddate | cut -d= -f2)"
mkdir -p "$BASE/tls"
# The router's own service has no reload that reads conf.d again: nginx is asked directly
"$ACME" --home "$HOME_DIR" --install-cert -d "*.$DOMAIN" --ecc --key-file "$BASE/tls/key.pem" --fullchain-file "$BASE/tls/cert.pem" \
  --reloadcmd "nginx -t && nginx -s reload" >> "$BASE/certificat.log" 2>&1
[ -s "$BASE/tls/key.pem" ] && [ -s "$BASE/tls/cert.pem" ] || stop "certificat non copie."

# 3. Nightly renewal check, and folder kept by a router update
line="17 3 * * * $ACME --cron --home $HOME_DIR > $BASE/renouvellement.log 2>&1"
crontab -l 2>/dev/null | grep -qF "$ACME --cron" || { crontab -l 2>/dev/null; echo "$line"; } | crontab -
/etc/init.d/cron enable; /etc/init.d/cron restart
crontab -l | grep -qF "$ACME --cron" || stop "renouvellement non programme."
grep -qxF "$BASE/" "$KEEP" || echo "$BASE/" >> "$KEEP"
echo "OK    Renouvellement verifie chaque nuit a 3 h 17"
echo "Termine."
