# Oracle Cloud Always Free deployment

The whole stack on one free Ampere A1 (ARM) VM with Docker Compose: PostgreSQL 17 with pgvector, the
.NET API, the NestJS agent, the Next.js web app, and Caddy for automatic HTTPS.

```
Internet ──HTTPS 443──> Caddy ──> web (Next.js :3000) ── /api/*   ──> api   (.NET :8080)  ──┐
                                                       ── /agent/* ──> agent (NestJS :3001) ──┼──> db (PostgreSQL 17 + pgvector)
                                                                                              └──> NVIDIA API
```

Only Caddy is published (80/443); the database and services are on the internal Compose network.

## 1. Create the VM (Oracle Cloud console)

1. Sign up at **cloud.oracle.com** (Always Free). Pick a home region you can live with: it cannot be
   changed, and free Ampere capacity varies by region (London or Frankfurt are reasonable for Ireland).
2. **Compute → Instances → Create instance**
   - Image: **Canonical Ubuntu 24.04**
   - Shape: **Ampere → VM.Standard.A1.Flex**, 2 OCPUs and 12 GB memory (the free allowance is 4 OCPUs
     and 24 GB in total). If it says "out of capacity", try another availability domain or later.
   - Networking: create a new VCN with a **public subnet**, and **assign a public IPv4 address**.
   - SSH keys: **upload your public key** (`~/.ssh/id_ed25519.pub`; create one with
     `ssh-keygen -t ed25519` if you have none).
3. **Open ports 80 and 443:** Networking → Virtual cloud networks → your VCN → Security → the subnet's
   **security list** → Add ingress rules: source `0.0.0.0/0`, TCP, destination ports `80,443`.

## 2. Set up the server

```bash
ssh ubuntu@<public-ip>
git clone https://github.com/arjjunck/med-claim-ai && cd med-claim-ai
./infra/oracle/setup.sh
```

The script installs Docker, opens 80/443 in the VM's own firewall (Oracle's Ubuntu image blocks them),
asks for the NVIDIA key (hidden), generates the database password and JWT key into `infra/oracle/.env`
(mode 600, never committed), starts everything, installs a nightly database backup, and checks web, API
and agent over HTTPS. The address is `https://<ip-with-dashes>.sslip.io`, a free hostname that points at
the VM, so Let's Encrypt can issue a certificate without buying a domain. To use your own domain, point
an A record at the VM and run `DOMAIN=demo.example.com ./infra/oracle/setup.sh` on a fresh setup (or
edit `DOMAIN` in `.env` and run `sudo docker compose -f infra/oracle/docker-compose.yml --env-file
infra/oracle/.env up -d`).

## Operate

```bash
cd ~/med-claim-ai
C="sudo docker compose -f infra/oracle/docker-compose.yml --env-file infra/oracle/.env"
$C ps                         # status
$C logs -f --tail 100 api     # logs
$C pull && $C up -d           # update to the images in .env (TAG)
ls ~/mediclaim-backups        # nightly pg_dump, 7 days; copy off the VM now and then:
                              #   scp ubuntu@<ip>:mediclaim-backups/*.sql.gz .
```

Restore a backup: `gunzip -c <file>.sql.gz | $C exec -T db psql -U mediclaim -d mediclaim_ai` into an
empty database.

## Things to know

- **Idle reclamation:** Oracle may reclaim Always Free instances that stay almost idle for 7 days.
  Upgrading the account to Pay As You Go removes this; Always Free resources stay free. Set a budget
  alert at a small amount when you do.
- **Backups live on the same VM**, so they protect against mistakes, not against losing the VM. Copy
  them off occasionally.
- **Ubuntu security updates** install automatically (unattended-upgrades); reboot now and then with
  `sudo reboot` (the containers restart on their own).
- **Not production:** one VM, no replicas, no managed database. It is a portfolio demo; the AWS
  Terraform in `infra/terraform` shows the production-shaped design.
