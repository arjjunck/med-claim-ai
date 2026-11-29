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

`check` prints rollback commands with the current images. The database has automatic backups, so a
point-in-time restore to before the deploy undoes the migrations if needed.
