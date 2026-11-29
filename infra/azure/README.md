# Azure deployment (live demo)

Updates the existing demo in place: Azure Container Apps (web, API, and a new internal agent app) and
Azure Database for PostgreSQL Flexible Server, in Switzerland North.

```
Internet ──HTTPS──> mediclaim-web (Next.js, port 3000)
                        /api/*   ──> mediclaim-api   (internal, .NET, migrations on start) ──┐
                        /agent/* ──> mediclaim-agent (internal, NestJS)                  ─────┼──> PostgreSQL Flexible Server
                                                                                              └──> NVIDIA API
```

## What changes compared with v1.1.0

- PostgreSQL: the `vector` extension is allow-listed (`azure.extensions`); the API's migrations then
  create it, convert embeddings to `halfvec(2048)`, add full-text search, organisations and row-level
  security, versioning, the job queue, tracing and agent tables.
- API: new image; `Jwt__Key` moves to a Container Apps secret shared with the agent.
- Agent: new internal container app (scales to zero).
- Web: nginx + React replaced by Next.js, so ingress moves from port 80 to 3000; `AGENT_UPSTREAM` added.
- Every user signs in again once (new JWT key).

## Run

```bash
az login
docker login
set -a; source .env; set +a          # NVIDIA_API_KEY, JWT_KEY
export AZURE_PG_USER=... AZURE_PG_PASSWORD=...
./infra/azure/deploy.sh check        # read-only: what it found and what it will change, plus rollback commands
./infra/azure/deploy.sh deploy       # build + push linux/amd64 images (TAG, default v2.0.0), update Azure, smoke test
```

### If `az login` is blocked on your machine

Some tenants (for example university Azure for Students accounts) block the Azure CLI on personal
devices with a conditional-access policy ("Your sign-in was successful but does not meet the criteria").
Build the images locally and run the Azure part in **Azure Cloud Shell** (portal.azure.com, the `>_`
icon, Bash), which is already signed in and has `az`, `jq` and `curl`:

```bash
# On your machine (Docker, no Azure needed)
docker login
./infra/azure/deploy.sh build

# In Cloud Shell
git clone https://github.com/arjjunck/med-claim-ai && cd med-claim-ai
read -rsp "NVIDIA key: " NVIDIA_API_KEY; echo; export NVIDIA_API_KEY
export JWT_KEY="$(openssl rand -base64 48)"
read -rp "Postgres admin user: " AZURE_PG_USER; read -rsp "Postgres admin password: " AZURE_PG_PASSWORD; echo
export AZURE_PG_USER AZURE_PG_PASSWORD
./infra/azure/deploy.sh check
SKIP_BUILD=1 ./infra/azure/deploy.sh deploy
```

`check` prints rollback commands with the current images. The database has automatic backups, so a
point-in-time restore to before the deploy undoes the migrations if needed.
