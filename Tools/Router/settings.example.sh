# Settings of the router scripts. Copy this file to "settings.sh" (ignored by Git) and adapt it.
# No password nor token here: the DuckDNS token is asked on the router, which keeps it.

# Name created on duckdns.org, whose address is the local address of the router
DOMAIN=example.duckdns.org
# Address of the application. Never change it afterwards: browsers tie the vault to it.
SITE=coffre.$DOMAIN
# Local address of the router
LAN=192.168.8.1
# Folder of the application, as seen by the router
APP=/tmp/mountd/disk2_part1/Data/SITE/coffre
# Folder of the encrypted files, as served by the WebDAV server of the router
DATA=https://$LAN:6008/disk2_part1/Data/COFFRE-DATA
