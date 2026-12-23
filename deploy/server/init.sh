#!/usr/bin/env bash
# Writes the settings of this server to .env, with new random passwords: ./init.sh demo.example.org
set -euo pipefail
cd "$(dirname "$0")"
domain=${1:?Name the domain, such as demo.example.org}
# The database keeps the passwords of its first start, so new ones would lock the API out.
[ ! -e .env ] || { echo ".env exists already" >&2; exit 1; }
umask 077
ipv6=false
[ ! -e /proc/sys/net/ipv6 ] || ipv6=true
cat >.env <<EOF
DOMAIN=$domain
# Does this server have IPv6?
IPV6=$ipv6
OWNER_PASSWORD=$(openssl rand -hex 24)
APP_PASSWORD=$(openssl rand -hex 24)
CLEANUP_PASSWORD=$(openssl rand -hex 24)
# The commit to run, as an image tag. "latest" is the newest one on the main branch.
VERSION=latest
# The real search, instead of the simulator. See docs/12-integrations.md for its terms.
# MEDICATION_SEARCH_URL=https://rxnav.nlm.nih.gov/REST/
EOF
mkdir -p backups && chmod 700 backups
echo "Wrote $PWD/.env"
