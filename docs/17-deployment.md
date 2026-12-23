# Deployment

The public demo runs on one Linux server with Docker Compose. Nothing here depends on a hosting provider.

```mermaid
flowchart LR
  Browser -->|443| Caddy --> nginx --> API --> PostgreSQL
  API --> Simulator
  Cleanup --> PostgreSQL
  Backup --> PostgreSQL
  API -.-> Telemetry
  Cleanup -.-> Telemetry
```

Only Caddy has public ports. It gets the certificate, renews it, and sends HTTP to HTTPS. Grafana listens on the server itself.

## What you need

- A server with 2 cores, 4 GB of memory, and 20 GB of disk space, with an x86-64 processor. All containers together use about 700 MB at rest, and most of that is the telemetry.
- Docker with Compose, and `git`.
- A domain name that points to the server.
- A firewall that lets in the ports 80, 443, and the one for SSH.
- Encrypted disks and automatic security updates, which most providers offer as an option.

## Install

```bash
git clone https://github.com/guibilar/clinic-intake.git
cd clinic-intake/deploy/server
./init.sh demo.example.org        # writes .env, with new random passwords
docker compose up -d --wait
```

`.env` holds every secret of the server. It is not in the repository, and only its owner can read it. Keep a copy in a password manager.

The settings in `.env`:

| Setting | Meaning |
| --- | --- |
| `DOMAIN` | The name in the certificate |
| `IPV6` | `true` when the server has IPv6. Without it, all IPv6 visitors share one limit. `init.sh` finds out |
| `VERSION` | The images to run: `latest`, or the full ID of a commit on the main branch |
| `MAX_WORKSPACES` | Demo workspaces at the same time, 100 by default |
| `MEDICATION_SEARCH_URL` | The real medication search instead of the simulator. Read [its terms](12-integrations.md) first |

## Images

After CI passes on the main branch, the [Images](../.github/workflows/images.yml) workflow builds the three images, scans them, and publishes them on the GitHub container registry. A known serious vulnerability that has a repair stops the publication. A weekly run brings in the repairs of the base images.

The first publication makes private packages. Make the three packages public once, on their pages on GitHub, so that the server needs no password for them.

## Update and roll back

```bash
git pull && docker compose pull && docker compose up -d --wait
docker compose restart proxy telemetry backup   # they read their files from the repository only at the start
docker image prune -f                           # deletes the images of earlier versions
```

Patients wait for a few seconds while the API starts. An open form sends its last answers again, so nobody loses anything.

To roll back, set `VERSION` to the earlier commit and run `docker compose up -d --wait`. The database stays as it is, because [each migration must work with the version before](08-scalability.md#database).

The passwords belong to the database since its first start. A new password in `.env` alone locks the API out: change it with `ALTER ROLE` too.

## Watch it

```bash
ssh -L 3000:localhost:3000 <server>   # then open http://localhost:3000
docker compose ps                     # "backup" is unhealthy when the last backup is more than 26 hours old
```

Two things need an account outside of the server, so they are not set up here:

- **An outside check** of `https://<domain>/health` every few minutes. It covers the proxy, the API, and the database. Nothing on the server can tell you that the server is down.
- **A contact point in Grafana**, so that an [alert](14-runbooks.md) sends a message.

## Backups

The container `backup` writes one file each day into `deploy/server/backups`, and deletes it after 3 days. The first page of the demo promises that limit to visitors, so a copy on another machine must follow it too.

The demo has nothing that must survive: the migrations and the seed data build an empty one again. A backup only lets visitors keep their clinic after a fault.

```bash
docker compose exec backup sh /backup.sh now
./restore.sh backups/clinic-20260501T030000Z.dump
```

The restore first fills a second database. When that works, it stops the API and exchanges the two. It also works on a new server, after `init.sh`.

### The tested restore

On 23 December 2026, on one machine, with this setup:

| Case | Result |
| --- | --- |
| Restore into the running system | A workspace from before the backup works again with the same cookie. A later one is gone. About 5 seconds without service |
| A file that is cut off | The restore stops with an error. The system keeps running, and no data change |
| A new server without a database | The same workspace works. 38 seconds for everything |
| A backup with a workspace that expired later | The cleanup deletes it within seconds |

IPv6 was not tested, because that machine has none.

## Remove it

`docker compose down --volumes` deletes the containers, the database, the certificates, and the telemetry. The files in `backups` stay until you delete them.
