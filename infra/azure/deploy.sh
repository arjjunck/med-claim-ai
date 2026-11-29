#!/usr/bin/env bash
# Deploys the current version to the existing Azure demo (Container Apps + PostgreSQL Flexible Server).
#
#   ./infra/azure/deploy.sh build     # build + push the images only (needs Docker, not Azure)
#   ./infra/azure/deploy.sh check     # read-only: find the resources, print what would change
#   ./infra/azure/deploy.sh deploy    # build + push images, then update Azure
#
# Where az cannot sign in locally (for example a university tenant that blocks the Azure CLI on personal
# devices), run "build" locally and "check" / "deploy" with SKIP_BUILD=1 in Azure Cloud Shell.
#
# Needs: az login, docker login (Docker Hub), and these variables (for example: set -a; source .env; set +a):
#   NVIDIA_API_KEY      the NVIDIA key (the agent calls the LLM itself)
#   JWT_KEY             signing key shared by the API and the agent (setting it signs every user out once)
#   AZURE_PG_USER       PostgreSQL admin user name of the Flexible Server
#   AZURE_PG_PASSWORD   its password
# Optional: TAG (image tag, default v2.0.0), DOCKERHUB_USER (default arjjunck), DATABASE_NAME (default
# mediclaim_ai), SKIP_BUILD=1 to reuse already pushed images, PLATFORMS (default linux/amd64,linux/arm64:
# Azure runs amd64, Oracle's free Ampere VMs run arm64).
#
# Secrets go into Container Apps secrets and are only referenced by environment variables; the script
# never prints them.
set -euo pipefail

MODE="${1:-check}"
TAG="${TAG:-v2.0.0}"
HUB="${DOCKERHUB_USER:-arjjunck}"
PLATFORMS="${PLATFORMS:-linux/amd64,linux/arm64}"
DB_NAME="${DATABASE_NAME:-mediclaim_ai}"
WEB_APP="${WEB_APP:-mediclaim-web}"
API_APP="${API_APP:-mediclaim-api}"
AGENT_APP="${AGENT_APP:-mediclaim-agent}"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"

say() { printf '\n== %s\n' "$*"; }
die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

build_images() {
  say "Building and pushing $PLATFORMS images ($TAG)"
  docker buildx build --platform "$PLATFORMS" -t "$HUB/mediclaim-api:$TAG" --push "$ROOT/backend"
  docker buildx build --platform "$PLATFORMS" -t "$HUB/mediclaim-agent:$TAG" --push "$ROOT/services/compliance-agent"
  docker buildx build --platform "$PLATFORMS" -t "$HUB/mediclaim-web:$TAG" \
    --build-arg NEXT_PUBLIC_SENTRY_DSN="${NEXT_PUBLIC_SENTRY_DSN:-}" \
    --build-arg NEXT_PUBLIC_POSTHOG_KEY="${NEXT_PUBLIC_POSTHOG_KEY:-}" \
    --build-arg NEXT_PUBLIC_POSTHOG_HOST="${NEXT_PUBLIC_POSTHOG_HOST:-https://eu.i.posthog.com}" \
    --push "$ROOT/frontend"
}

if [ "$MODE" = "build" ]; then build_images; say "Images pushed: $HUB/mediclaim-{api,agent,web}:$TAG"; exit 0; fi

say "Finding resources"
az account show --query name -o tsv >/dev/null 2>&1 || die "Not signed in to Azure: run az login"
RG="${RG:-$(az containerapp list --query "[?name=='$WEB_APP'].resourceGroup | [0]" -o tsv)}"
[ -n "$RG" ] || die "Container app $WEB_APP not found; set RG and WEB_APP"
ENV_ID="$(az containerapp show -g "$RG" -n "$WEB_APP" --query properties.managedEnvironmentId -o tsv)"
az containerapp show -g "$RG" -n "$API_APP" --query name -o tsv >/dev/null 2>&1 || die "Container app $API_APP not found in $RG; set API_APP"
PG="${PG_SERVER:-$(az postgres flexible-server list -g "$RG" --query "[0].name" -o tsv)}"
[ -n "$PG" ] || die "No PostgreSQL Flexible Server in $RG; set PG_SERVER"
PG_HOST="$(az postgres flexible-server show -g "$RG" -n "$PG" --query fullyQualifiedDomainName -o tsv)"
PG_VERSION="$(az postgres flexible-server show -g "$RG" -n "$PG" --query version -o tsv)"
EXTENSIONS="$(az postgres flexible-server parameter show -g "$RG" -s "$PG" -n azure.extensions --query value -o tsv)"
WEB_IMAGE_NOW="$(az containerapp show -g "$RG" -n "$WEB_APP" --query 'properties.template.containers[0].image' -o tsv)"
API_IMAGE_NOW="$(az containerapp show -g "$RG" -n "$API_APP" --query 'properties.template.containers[0].image' -o tsv)"
WEB_PORT_NOW="$(az containerapp show -g "$RG" -n "$WEB_APP" --query properties.configuration.ingress.targetPort -o tsv)"
API_UPSTREAM="$(az containerapp show -g "$RG" -n "$WEB_APP" --query "properties.template.containers[0].env[?name=='API_UPSTREAM'].value | [0]" -o tsv)"
API_UPSTREAM="${API_UPSTREAM:-http://$API_APP}"
AGENT_EXISTS="$(az containerapp list -g "$RG" --query "[?name=='$AGENT_APP'].name | [0]" -o tsv)"

cat <<EOF
Resource group:      $RG
Environment:         ${ENV_ID##*/}
PostgreSQL:          $PG ($PG_HOST, version $PG_VERSION)
azure.extensions:    ${EXTENSIONS:-<empty>}
Web:                 $WEB_IMAGE_NOW (port $WEB_PORT_NOW) -> $HUB/mediclaim-web:$TAG (port 3000)
API:                 $API_IMAGE_NOW -> $HUB/mediclaim-api:$TAG (runs migrations on start)
Agent:               ${AGENT_EXISTS:-<new>} -> $HUB/mediclaim-agent:$TAG (internal, port 3001)
Web upstreams:       API_UPSTREAM=$API_UPSTREAM  AGENT_UPSTREAM=http://$AGENT_APP

Rollback (images):   az containerapp update -g $RG -n $API_APP --image $API_IMAGE_NOW
                     az containerapp update -g $RG -n $WEB_APP --image $WEB_IMAGE_NOW
                     az containerapp ingress update -g $RG -n $WEB_APP --target-port $WEB_PORT_NOW
Rollback (database): point-in-time restore to before $(date -u +%Y-%m-%dT%H:%M:%SZ) (automatic backups)
EOF

case "${PG_VERSION%%.*}" in 1[3-9]) ;; *) die "pgvector halfvec needs PostgreSQL 13+; server is $PG_VERSION" ;; esac
[ "$MODE" = "deploy" ] || { say "Check only; nothing changed. Run with 'deploy' to apply."; exit 0; }

for v in NVIDIA_API_KEY JWT_KEY AZURE_PG_USER AZURE_PG_PASSWORD; do [ -n "${!v:-}" ] || die "$v is not set"; done

[ "${SKIP_BUILD:-}" = "1" ] || build_images

say "PostgreSQL: allow-list the vector extension"
if ! tr ',' '\n' <<<"$EXTENSIONS" | grep -qix 'vector'; then
  az postgres flexible-server parameter set -g "$RG" -s "$PG" -n azure.extensions \
    --value "${EXTENSIONS:+$EXTENSIONS,}VECTOR" -o none
fi

say "API: new image, migrations on start, shared JWT key"
az containerapp secret set -g "$RG" -n "$API_APP" --secrets "jwt-key=$JWT_KEY" -o none
az containerapp update -g "$RG" -n "$API_APP" --image "$HUB/mediclaim-api:$TAG" \
  --set-env-vars "Database__MigrateOnStartup=true" "Jwt__Key=secretref:jwt-key" \
                 "Jwt__Issuer=MediClaimAI" "Jwt__Audience=MediClaimAIUsers" -o none
say "Waiting for the API revision (migrations run now)"
for _ in $(seq 1 40); do
  state="$(az containerapp revision list -g "$RG" -n "$API_APP" --query "[?properties.active] | [-1].properties.runningState" -o tsv)"
  case "$state" in Running|RunningAtMaxScale) break ;; Failed|Degraded) die "API revision is $state: az containerapp logs show -g $RG -n $API_APP --tail 100" ;; esac
  sleep 15
done
echo "API revision: ${state:-unknown}"

say "Agent: create or update"
DATABASE_URL="postgresql://$(jq -rn --arg v "$AZURE_PG_USER" '$v|@uri'):$(jq -rn --arg v "$AZURE_PG_PASSWORD" '$v|@uri')@$PG_HOST:5432/$DB_NAME?sslmode=require"
AGENT_ENV=("DATABASE_URL=secretref:database-url" "NVIDIA_API_KEY=secretref:nvidia-api-key" "JWT_KEY=secretref:jwt-key"
           "JWT_ISSUER=MediClaimAI" "JWT_AUDIENCE=MediClaimAIUsers" "MEDICLAIM_API_URL=$API_UPSTREAM")
AGENT_SECRETS=("database-url=$DATABASE_URL" "nvidia-api-key=$NVIDIA_API_KEY" "jwt-key=$JWT_KEY")
if [ -z "$AGENT_EXISTS" ]; then
  az containerapp create -g "$RG" -n "$AGENT_APP" --environment "$ENV_ID" --image "$HUB/mediclaim-agent:$TAG" \
    --ingress internal --target-port 3001 --min-replicas 0 --max-replicas 1 --cpu 0.5 --memory 1.0Gi \
    --secrets "${AGENT_SECRETS[@]}" --env-vars "${AGENT_ENV[@]}" -o none
else
  az containerapp secret set -g "$RG" -n "$AGENT_APP" --secrets "${AGENT_SECRETS[@]}" -o none
  az containerapp update -g "$RG" -n "$AGENT_APP" --image "$HUB/mediclaim-agent:$TAG" --set-env-vars "${AGENT_ENV[@]}" -o none
fi

say "Web: Next.js image on port 3000"
az containerapp ingress update -g "$RG" -n "$WEB_APP" --target-port 3000 -o none
az containerapp update -g "$RG" -n "$WEB_APP" --image "$HUB/mediclaim-web:$TAG" \
  --set-env-vars "API_UPSTREAM=$API_UPSTREAM" "AGENT_UPSTREAM=http://$AGENT_APP" -o none

say "Smoke test"
WEB_URL="https://$(az containerapp show -g "$RG" -n "$WEB_APP" --query properties.configuration.ingress.fqdn -o tsv)"
check() { # name, expected status, curl args...
  local name="$1" want="$2"; shift 2
  local got; got="$(curl -s -o /dev/null -w '%{http_code}' --max-time 120 "$@")"
  printf '  %-34s %s (want %s)\n' "$name" "$got" "$want"; [ "$got" = "$want" ]
}
ok=1
check "web /login" 200 "$WEB_URL/login" || ok=0
check "API via web (bad login -> 401)" 401 -X POST -H 'Content-Type: application/json' \
  -d '{"email":"nobody@example.com","password":"wrong-password"}' "$WEB_URL/api/auth/login" || ok=0
check "agent via web /agent/health" 200 "$WEB_URL/agent/health" || ok=0
[ "$ok" = 1 ] || die "Smoke test failed; see the rollback commands above"
say "Deployed: $WEB_URL"
