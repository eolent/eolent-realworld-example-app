# Deployment

How to run RealWorld on one machine with Docker Compose (`deploy/`). It is the template's deployment kit, adapted: no identity provider (the host issues its own tokens), one fixed tenant, and a `front` service that serves the public site, the admin and the API.

## The services

| Service | Image | Published |
|---|---|---|
| `postgres` | `postgres:17-alpine`, data in the volume `postgres-data` | no |
| `migrate` | the host image with `--migrate`: applies the migrations and exits; the host waits for it | no |
| `host` | `Dockerfile` at the root: the ASP.NET Core host, Production environment, port 8080 inside the network | no |
| `front` | `deploy/front/Dockerfile`: Caddy with the built site (`site/`) and admin (`web/`); `/api` and `/openapi` go to the host, `/health` is not routed | `HTTP_PORT` (8088) for the site and API, `ADMIN_PORT` (8089) for the admin |

## First start

```bash
cd deploy
cp .env.example .env        # .env is not committed
# POSTGRES_PASSWORD: hexadecimal (openssl rand -hex 24); JWT_SIGNING_KEY: at least 32 bytes (openssl rand -base64 48); MODERATOR_PASSWORD: at least 12 characters
docker compose up -d --build
docker compose ps
```

The first start creates the tenant `conduit` (`Tenants:Bootstrap` in `appsettings.json`) and the first moderator (`MODERATOR_USERNAME`, `MODERATOR_EMAIL`, `MODERATOR_PASSWORD`). Compose refuses to start while one of the three secrets is empty; the host refuses (and its container restarts) when the signing key is shorter than 32 bytes or the development key, or the moderator password is shorter than 12 characters or the development one: `docker compose logs host` names the setting.

`SITE_ADDRESS=:80` serves plain http. With a domain that points at the machine (`SITE_ADDRESS=conduit.example.com`), publish 80 and 443 and Caddy gets the certificate.

## Upgrades

Build and tag new images (`APP_VERSION`), then `docker compose up -d --build`: `migrate` runs first, the host starts after it. A rollback is the previous tag (migrations are forward only: restore the backup taken before the upgrade if a migration must be undone).

## Backups

From `deploy/` on the machine: `bash backup.sh [--to <folder>] [--keep <days>]` writes a `pg_dump` with a checksum while the application runs; `bash restore-drill.sh [<dump>]` restores the newest dump into a scratch database and says PASS or FAIL; `bash restore.sh <dump>` replaces the database (it stops the host, asks for the database name, restores, migrates and starts the host).

## The check

`deploy/check.sh` builds and starts the stack from scratch under the project name `realworld-check` with throwaway secrets on ports 18088 and 18089, waits for it, runs the RealWorld Hurl suite against it and removes the containers, volumes and the secrets file, also when something failed.
