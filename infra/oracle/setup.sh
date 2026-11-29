#!/usr/bin/env bash
# One-time setup of a fresh Ubuntu VM (Oracle Cloud Always Free Ampere A1) for MediClaim AI.
# Run it on the VM from a clone of the repository:
#
#   git clone https://github.com/arjjunck/med-claim-ai && cd med-claim-ai
#   ./infra/oracle/setup.sh
#
# Safe to run again: it keeps an existing .env and only starts or updates the containers.
# Optional: DOMAIN=demo.example.com ./infra/oracle/setup.sh  (default: <public-ip>.sslip.io, a free
# hostname that resolves to the VM's address, so HTTPS works without buying a domain).
set -euo pipefail

DIR="$(cd "$(dirname "$0")" && pwd)"
ENV_FILE="$DIR/.env"
COMPOSE=(sudo docker compose -f "$DIR/docker-compose.yml" --env-file "$ENV_FILE")

say() { printf '\n== %s\n' "$*"; }
die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

[ "$(uname -s)" = Linux ] || die "Run this on the VM (Linux), not on your own computer."
command -v apt-get >/dev/null || die "This script expects Ubuntu (apt-get)."

say "Installing Docker (Ubuntu packages)"
if ! command -v docker >/dev/null || ! sudo docker compose version >/dev/null 2>&1; then
  sudo apt-get update -y
  sudo apt-get install -y docker.io docker-compose-v2
  sudo systemctl enable --now docker
fi
sudo docker compose version

say "Opening ports 80 and 443 in the VM firewall"
# Oracle's Ubuntu images ship iptables rules that reject everything except SSH. The cloud-side
# security list must also allow 80/443 (see README).
for rule in "-p tcp --dport 80" "-p tcp --dport 443" "-p udp --dport 443"; do
  # shellcheck disable=SC2086  # the rule is intentionally split into words
  sudo iptables -C INPUT $rule -j ACCEPT 2>/dev/null || sudo iptables -I INPUT 1 $rule -j ACCEPT
done
if command -v netfilter-persistent >/dev/null; then
  sudo netfilter-persistent save
else
  sudo DEBIAN_FRONTEND=noninteractive apt-get install -y iptables-persistent
  sudo netfilter-persistent save
fi

if [ ! -f "$ENV_FILE" ]; then
  say "Creating $ENV_FILE (secrets stay on this VM, readable only by you)"
  if [ -z "${DOMAIN:-}" ]; then
    ip="$(curl -4 -fsS https://checkip.amazonaws.com | tr -d '[:space:]')"
    [[ "$ip" =~ ^[0-9]+(\.[0-9]+){3}$ ]] || die "Could not find the public IP; run again with DOMAIN=..."
    DOMAIN="${ip//./-}.sslip.io"
  fi
  read -rsp "NVIDIA API key (input hidden): " nvidia_key; echo
  [ -n "$nvidia_key" ] || die "The NVIDIA API key is required."
  umask 077
  cat > "$ENV_FILE" <<EOF
DOMAIN=$DOMAIN
TAG=v2.0.0
POSTGRES_PASSWORD=$(openssl rand -hex 24)
JWT_KEY=$(openssl rand -base64 48 | tr -d '\n')
NVIDIA_API_KEY=$nvidia_key
EOF
  unset nvidia_key
else
  say "Keeping existing $ENV_FILE"
fi
DOMAIN="$(grep '^DOMAIN=' "$ENV_FILE" | cut -d= -f2-)"

say "Starting the containers"
"${COMPOSE[@]}" pull
"${COMPOSE[@]}" up -d

say "Nightly database backup (03:00, kept 7 days, in ~/mediclaim-backups)"
mkdir -p "$HOME/mediclaim-backups"
sudo tee /etc/cron.d/mediclaim-backup >/dev/null <<EOF
0 3 * * * root docker compose -f $DIR/docker-compose.yml --env-file $ENV_FILE exec -T db pg_dump -U mediclaim mediclaim_ai | gzip > $HOME/mediclaim-backups/mediclaim-\$(date +\%F).sql.gz && find $HOME/mediclaim-backups -name '*.sql.gz' -mtime +7 -delete
EOF

say "Waiting for HTTPS at https://$DOMAIN (certificate and migrations, up to 3 minutes)"
check() { # name, expected status, curl args...
  local name="$1" want="$2" got=""; shift 2
  for _ in $(seq 1 36); do
    got="$(curl -s -o /dev/null -w '%{http_code}' --max-time 10 "$@" || true)"
    [ "$got" = "$want" ] && break
    sleep 5
  done
  printf '  %-34s %s (want %s)\n' "$name" "$got" "$want"; [ "$got" = "$want" ]
}
ok=1
check "web /login" 200 "https://$DOMAIN/login" || ok=0
check "API via web (bad login -> 401)" 401 -X POST -H 'Content-Type: application/json' \
  -d '{"email":"nobody@example.com","password":"wrong-password"}' "https://$DOMAIN/api/auth/login" || ok=0
check "agent via web /agent/health" 200 "https://$DOMAIN/agent/health" || ok=0
if [ "$ok" = 1 ]; then
  say "Live: https://$DOMAIN"
else
  say "Not healthy yet. Logs: sudo docker compose -f $DIR/docker-compose.yml logs --tail 100"
  exit 1
fi
