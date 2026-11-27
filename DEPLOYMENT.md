# Deploying RealWorld

This is the reference deployment: **one machine with Docker**, with PostgreSQL, the host (Production), and Caddy in front of them. Caddy serves the public Conduit site with HTTPS, and the admin web project. It is what `deploy/` sets up.

What has been run is `deploy/check.sh` on one machine, over plain http. It does the following:

- builds the images;
- starts the stack in order (database, migrations, host, Caddy) from empty volumes;
- checks that the site, a deep link, both APIs and the admin answer, and that `/health` is not public;
- runs the 13 RealWorld Hurl files through Caddy;
- removes everything.

The `deploy/` scripts (`backup.sh`, `restore-drill.sh`, `restore.sh`) come from the Eolent template. This application has not run them.

Try these once on your machine before you rely on them: a real domain and its certificate, the cron example, an upgrade and a rollback, and a backup with its restore.

It is not high availability: a restart of the host is a short outage, and there is one database. That is the right size for a demonstration and for a small site. See "What this does not cover" at the end.

## What you need

- **A machine** running Linux with Docker Engine and the Compose plugin (`docker compose version` works), ports 80 and 443 reachable from the internet, and a few gigabytes of disk. A small virtual server is enough to start.
- **A domain name** that points at the machine (an `A` or `AAAA` record). Caddy gets and renews the certificate by itself; for that it must be able to answer on port 80 and 443.
- **No identity provider.** RealWorld signs people in itself: accounts are its own, and the host issues its own tokens.
- **The Eolent packages.** They are not on nuget.org yet. Give the build a folder of their `.nupkg` files: `deploy/nuget-feed/`, or the folder that `NUGET_FEED` names in `.env` (see `deploy/nuget-feed/README.md`).

## 1. The migrations

The migrations are in `src/RealWorld.Host/Migrations` and are part of the repository. The `migrate` service applies them at every start, before the host starts. A change of an entity needs a migration of its own (`eolent migrations add <Name>`).

## 2. Put the application on the machine

Clone your repository on the machine (or copy it), then go to the deployment folder:

```bash
git clone <your repository> app && cd app/deploy
cp .env.example .env
chmod 600 .env
```

While the Eolent packages are not on nuget.org, copy their `.nupkg` files into `deploy/nuget-feed/` (or set `NUGET_FEED`). The host image restores from that folder and from nuget.org. This note goes away when the packages are published.

## 3. Fill in `deploy/.env`

`.env` holds secrets. It is not committed (`.gitignore`) and should be readable by you only.

| Variable | What to put | Where it comes from |
|---|---|---|
| `SITE_ADDRESS` | the domain of the public site, for example `conduit.example.com` (Caddy gets the certificate); `:80` is plain http, for a demonstration | your DNS |
| `ADMIN_ADDRESS` | the admin: `:8081` (plain http on `ADMIN_PORT`, the default) or a second domain such as `admin.example.com` | your DNS |
| `HTTP_PORT`, `HTTPS_PORT`, `ADMIN_PORT`, `PUBLISH_IP` | only to move the published ports, or to publish on one interface only (`127.0.0.1`) | you |
| `POSTGRES_PASSWORD` | a long random password, **hexadecimal only** (`openssl rand -hex 24`): it goes into a connection string | you |
| `CONDUIT_SIGNING_KEY` | the HS256 key of the tokens: at least 32 bytes (`openssl rand -hex 32`) | you |
| `CONDUIT_MODERATOR_USERNAME`, `CONDUIT_MODERATOR_EMAIL`, `CONDUIT_MODERATOR_PASSWORD` | the first moderator, created at the first start; the password has at least 12 characters | you |
| `COMPOSE_PROFILES` | `web` (Caddy with the site and the admin); without it, only the database, the migrations and the host start | |
| `NUGET_FEED` | a folder of the Eolent `.nupkg` files, while they are not on nuget.org (default `./nuget-feed`) | |
| `OUTBOX_RETAIN_DELIVERED` | how long the host keeps the events it has delivered before it deletes them (`7.00:00:00`, seven days, when empty; `0` keeps them for ever) | you |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | where to send traces and metrics, or nothing | your collector |
| `OTEL_SERVICE_NAME` | the service name in the telemetry (the application's name when empty) | you |

Compose refuses to start when `SITE_ADDRESS`, `POSTGRES_PASSWORD`, `CONDUIT_SIGNING_KEY`, `CONDUIT_MODERATOR_EMAIL` or `CONDUIT_MODERATOR_PASSWORD` is empty. The host itself refuses a signing key that is short or is the development value, and a moderator password that is short or is the development value.

## 4. Start it

```bash
docker compose up -d --build
docker compose ps
```

What happens, in this order: `postgres` starts and becomes healthy; `migrate` (the host image run with `--migrate`) applies the migrations and exits; only then `host` starts; `caddy` serves the public site on `SITE_ADDRESS` and the admin on `ADMIN_ADDRESS`, gets the certificates, and proxies `/api` (both surfaces) and `/openapi` to the host on both addresses. Only `caddy` is published.

Check it:

```bash
docker compose ps                                                           # migrate: exited (0); the others: running (healthy)
docker compose exec host wget -qO- http://localhost:8080/health/ready       # {"status":"ready"}
curl -I https://app.example.com/                                            # 200, with a certificate
curl -s https://app.example.com/api/tags                                    # {"tags":[]} on a new database
curl -s -o /dev/null -w '%{http_code}\n' https://app.example.com/api/user  # 401: the API needs a token
```

`/health/ready` is deliberately not reachable from outside (Caddy does not route `/health`); you read it inside the network, as above. When the host is not ready the body is a status and reason codes (`database_unreachable`, `migrations_pending`, `not_ready`), and the log of the host says why.

If `migrate` does not finish, read its log (`docker compose logs migrate`): the reason is the first thing it prints (no migration yet, a database that was made from the model, a database that does not answer).

## 5. The tenant and the first moderator

There is one tenant, from `Tenants:Bootstrap` in `appsettings.json`. The host creates it at its first start. The host also creates the first moderator from the `CONDUIT_MODERATOR_*` variables, but only while no moderator exists.

- The moderator signs in on the site or the admin with that e-mail and password.
- Anybody can register on the site.
- A moderator makes another account a moderator through the admin (`POST /api/v1/accounts/{id}/actions/set-moderator`).
- Changing the variables later creates no second moderator.

## 6. Upgrades and rollbacks

```bash
cd app && git pull
cd deploy
# change APP_VERSION in .env to a new tag (for example the date), then:
docker compose up -d --build
```

`migrate` runs first and applies the new migrations; then the host is replaced. **While the new image builds and `migrate` runs, the old host keeps serving against the schema as it is being changed**, so a migration that the old code cannot live with (a column it still reads is dropped, a required column is added) fails requests during that window: split such a change over two upgrades (add first, remove later). **The host is down for the few seconds of its restart.** Take a backup before an upgrade (step 7).

To go back to the previous code, check out the previous tag (`git checkout <previous tag>` in `app/`), set `APP_VERSION` in `.env` to that tag, and run `docker compose up -d --build` in `deploy/` (Compose builds from whatever is checked out, so a rollback that only changes `APP_VERSION` would build the new code under the old tag). **Migrations only go forward, and the old code then runs against the newer schema.** That is safe only if the migrations since that tag were **additive** (a new table, a new nullable column, a new index). If one of them dropped, renamed or changed what the old code reads or writes, the rolled-back host fails its requests: restore the backup you took before the upgrade (`restore.sh`) **with** the previous version instead, and accept that what was written since the backup is lost. `restore.sh` runs `migrate` with the image of the version that is checked out and tagged in `.env`, so do the checkout and set `APP_VERSION` first, then `docker compose build`, then `restore.sh`.

## 7. Backups, and proof that they can be restored

Run these in `deploy/` (with `bash`, because the files may not be executable after generation).

```bash
bash backup.sh                      # deploy/backups/app-<time>.dump, .counts (the manifest) and .sha256; 14 days kept
bash restore-drill.sh               # restores the newest dump into a scratch database: PASS or FAIL
```

- **`backup.sh`** takes a consistent dump while the application runs: the dump and the row counts of the manifest come from one snapshot. `--to <folder>` and `--keep <days>` change the folder and the retention; the time stamp in the file name orders the dumps.
- **`restore-drill.sh`** is the proof. It restores into a scratch database next to the live one (the live data is never touched) and says PASS only when the checksum, the restore, the latest migration and the row count of every table match the manifest and a tenant exists. **A backup that was never restored is a hope: run the drill after every backup.**
- **Schedule them.** For example, in `/etc/cron.d/app-backup` (a backup every night and the drill right after). Both write to a log, and the `||` part prints one line **only when something failed**, which is the one thing cron mails (to the address in `MAILTO`, if the machine can send mail) or you see in a monitoring of cron's output:

  ```
  MAILTO=you@example.com
  30 2 * * *  deploy  cd /home/deploy/app/deploy && { bash backup.sh && bash restore-drill.sh; } >> /var/log/app-backup.log 2>&1 || echo "The backup or the restore drill FAILED on $(hostname): see /var/log/app-backup.log"
  ```

  Without a mailer, watch the log yourself (`grep FAIL /var/log/app-backup.log`) or have your monitoring read the exit status of that command. A failure nobody is told about is no better than no backup.
- **Copy them off the machine.** A backup on the machine that fails is gone with it. Copy `deploy/backups` somewhere else after the backup, for example `rsync -a deploy/backups/ backup-host:/srv/app-backups/` or `rclone copy deploy/backups remote:app-backups`. The dumps hold all your tenants' data: encrypt them in transit and at rest (for example `age` or your storage's own encryption), and limit who can read the folder.
- **Point-in-time recovery** (WAL archiving) is not part of this kit. If losing a day of data is too much, add it at the PostgreSQL level (pgBackRest or WAL-G) and keep these dumps as the simple second line.
- **Recovering** (a lost disk, a bad change, a new machine): install the stack as in steps 2 to 4 on the new machine, copy a dump with its `.counts` and `.sha256` there, then

  ```bash
  docker compose up -d postgres
  bash restore.sh /path/to/app-<time>.dump     # asks you to type the name of the database; --yes is for scripts
  ```

  `restore.sh` checks the checksum and that the file is a readable archive, **then** stops the host, drops and recreates the database, restores it, runs the migrations (a current dump needs none; an older one is brought forward) and starts the host again. Practise this once on a spare machine before you need it.

## 8. Logs, health and telemetry

- **Logs** are JSON, one line each, on the container's output: `docker compose logs -f host`. A line written while a request runs carries its `TraceId`, the id that the error response of that request quotes as `traceId`: that is how a support reference becomes the lines of the host. Docker keeps these logs per container; set a log driver or rotation in `compose.yaml` (`logging:`) for a long-running machine, or ship them with your usual agent.
- **Health**: `/health/live` (the process answers; the image's `HEALTHCHECK` calls it, so `docker compose ps` shows the host as `healthy`; Compose needs no `healthcheck:` block of its own for the host) and `/health/ready` (the database answers and no migration is pending).
- **The outbox does not grow for ever**: every event the application publishes is a row in `eolent_outbox` until it is delivered, and delivered rows are deleted by the host after `OUTBOX_RETAIN_DELIVERED` (seven days) in batches, once an hour; a log line says how many went. A row that is waiting, has failed or is **dead** is never deleted: a dead one is logged as an error when it dies and stays for you to look at (`select id, type, attempts, last_error from eolent_outbox where dead`).
- **Telemetry**: set `OTEL_EXPORTER_OTLP_ENDPOINT` (and `OTEL_SERVICE_NAME`) in `.env` and the host exports traces and metrics over OTLP; with nothing set, nothing is exported.

## 9. A checklist before you let people in

- [ ] `.env` is not in git and is readable by you only; the database password is long and random.
- [ ] The signing key and the moderator password are random and are used nowhere else. After the first sign-in, the moderator can change the password on the site's settings page.
- [ ] Only ports 80 and 443 (tcp, and udp 443 for HTTP/3) are open at the firewall, plus `ADMIN_PORT` if the admin is on a port. Consider an `ADMIN_ADDRESS` that only you can reach. The database and the host are not published (they are not, in `compose.yaml`).
- [ ] A backup ran, **the drill said PASS**, and a copy is somewhere else.
- [ ] You know who gets the log line when a backup or the drill fails.

## When something is wrong

| What you see | Likely cause |
|---|---|
| `migrate` exits 1, "has no migration yet" | step 1 was skipped: create the first migration and rebuild |
| `migrate` exits 1, "created from the model" | the database was made by a Development host (`EnsureCreated`) and cannot be migrated: **if it holds nothing you need**, remove just the database volume (`docker compose down`, then `docker volume rm <project>_postgres-data`, the project being the name in `compose.yaml`) and start again; **if it holds data**, take a backup first and treat it as a restore into an empty database |
| the host is not ready, `migrations_pending` | `migrate` did not run or failed: `docker compose run --rm migrate` |
| `docker compose up` stops at once with "set CONDUIT_SIGNING_KEY in .env" (or another variable) | that variable is empty or missing in `.env`: compose refuses it before any container starts |
| the host exits at start and names `Conduit:Tokens:SigningKey` or `Conduit:Bootstrap:Moderator:Password` | the key is shorter than 32 bytes, or the password is shorter than 12 characters, or one of them is the development value |
| the build of the host image fails at `dotnet restore` with "Unable to find package Eolent..." | the Eolent `.nupkg` files are not in `deploy/nuget-feed/` (or `NUGET_FEED`) |
| the site shows "Unable to connect to the server" | the host is not running or not ready: `docker compose ps`, `docker compose logs host` |
| Caddy has no certificate | the domain does not point at this machine, or ports 80 and 443 are not reachable |

## What this does not cover

Several host instances or a high-availability database; zero-downtime upgrades; a secrets manager (the `.env` file is the secret store here); point-in-time recovery and off-host copies (described above, not scripted); Kubernetes; Windows containers. The design and the reasons are in `docs/plans/deployment-kit.md` of the Eolent repository.
