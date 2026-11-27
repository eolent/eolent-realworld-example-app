# RealWorld on Eolent

This is [RealWorld](https://github.com/gothinkster/realworld) ("Conduit", a Medium-like blogging platform: accounts, articles, comments, tags, favorites, follows, a feed) built on
[Eolent](https://github.com/eolent/eolent), the open-source modular framework for multi-tenant business applications. It has a .NET host with one Eolent module, a public Conduit site, and an admin web
project.

## Built by an agent

An AI coding agent wrote the code in this repository, in recorded stages. A person wrote each stage's brief, reviewed the result and accepted it, but did not edit the application. The agent worked from
the pinned RealWorld specification and test suites, and from Eolent's own agent surface (its MCP server and command line, and the `AGENTS.md` and `llms.txt` files shipped with the application and its module). It was told not to
read other RealWorld implementations. [PROVENANCE.md](PROVENANCE.md) lists the runs and their verification results. Each run's brief, tool calls, oracle history, cost and interventions are under `agent/`.
The agent's own logs are [NOTES.md](NOTES.md) (decisions and deviations, stage by stage) and [FINDINGS.md](FINDINGS.md) (where Eolent's generators, templates or documents were not enough, and what
that cost).

## Run it for a demonstration (Docker Compose)

You need Docker with the Compose plugin. The stack in `deploy/` runs:

- PostgreSQL;
- `migrate`: the host image with `--migrate`, which applies the migrations and exits;
- the host, in the Production environment;
- Caddy, the only published service. On one address it serves the public Conduit site and proxies `/api` (both surfaces) and `/openapi` to the host. On a second address it serves the admin.

```bash
cd deploy
cp .env.example .env && chmod 600 .env
# Fill in .env:
#   SITE_ADDRESS=:80                                 plain http on this machine (or a domain, for HTTPS)
#   POSTGRES_PASSWORD=$(openssl rand -hex 24)
#   CONDUIT_SIGNING_KEY=$(openssl rand -hex 32)      at least 32 bytes
#   CONDUIT_MODERATOR_EMAIL=you@example.com
#   CONDUIT_MODERATOR_PASSWORD=...                   at least 12 characters
docker compose up -d --build
```

Then open http://localhost (the site, with the API under `/api`) and http://localhost:8081 (the admin). Sign in to either one with the moderator's e-mail and password, or register on the site.

- **Secrets come only from `deploy/.env`, which is not committed.** `.env.example` lists every variable with no usable value.
  - Compose refuses to start when the database password, the signing key, or the moderator's e-mail or password is missing.
  - The Production host also refuses a signing key that is short or is the development value, and a moderator password that is short.
- **The Eolent packages are not on nuget.org yet.** The host image restores them from a folder of `.nupkg` files: `deploy/nuget-feed/`, or the folder that `NUGET_FEED` names (see
  [deploy/nuget-feed/README.md](deploy/nuget-feed/README.md)). `deploy/check.sh` builds that folder from your local NuGet cache.
- **`bash deploy/check.sh` checks the whole stack.** It works on a project of its own (`realworld-check`), with throwaway secrets it generates. It:
  1. checks that `docker compose config` passes, and that it fails when any one secret is missing;
  2. builds the stack and starts it from scratch, then checks the site, a deep link, both APIs, the admin, and that `/health` is not public;
  3. runs the 13 RealWorld Hurl files against `http://127.0.0.1:18080` (with the harness's `oracle`, or with `hurl` and `HURL_DIR`);
  4. stops the stack and removes its volumes, also after a failure.

  It uses ports 18080, 18081 and 18443, so it can run while `dev/up.sh` runs.
- [DEPLOYMENT.md](DEPLOYMENT.md) covers a real machine: a domain and HTTPS, upgrades, and backups with a tested restore (`deploy/backup.sh`, `restore-drill.sh`, `restore.sh`).

## Develop

You need the .NET 10 SDK, Docker, Node 24, and `curl` and `jq` for the seed script.

| Script | What it does |
|---|---|
| `dev/up.sh` | starts PostgreSQL in Docker (port 54329), applies the migrations, and runs the host in Development on http://localhost:8000; idempotent |
| `dev/down.sh` | stops the host and the database container (the data is kept) |
| `dev/site-up.sh` | builds the public site for `SITE_API_URL` (default `http://localhost:8000/api`) and serves it on http://localhost:3000; `dev/site-down.sh` stops it |
| `dev/seed.sh` | creates the `johndoe` fixtures (an account, two articles and a comment) through the API |
| `dev/conformance.sh` | runs the Eolent conformance suite against `/api/v1` (needs `EOLENT_CONFORMANCE`, the folder of the suite) |
| `deploy/check.sh` | runs the Compose stack and the Hurl suite against it (above) |

The admin web project has its own development server: `npm ci && npm run dev` in `web/` serves it on http://localhost:5173, with `/api` proxied to `dev/up.sh`.

Tests and checks:

```bash
dev/up.sh                       # the host tests use its PostgreSQL (or REALWORLD_TEST_POSTGRES)
dotnet build                    # warnings are errors; the layer rules are analyzers
dotnet test                     # architecture, module and host tests
dotnet run --project src/RealWorld.Host -- --manifests=check      # the manifest matches the endpoints; no database needed
(cd site && npm ci && npm run typecheck && npm test)
(cd web && npm ci && npm run typecheck && npm test)
```

The RealWorld suites run without the harness, too:

- The API suite is `specs/api/hurl/*.hurl` of the RealWorld repository:

  ```bash
  hurl --test --jobs 1 --variable host=http://localhost:8000 --variable uid=$(date +%s) <folder>/*.hurl
  ```

- The browser suite is the Playwright suite in `specs/e2e/` of the RealWorld repository. Run it against `dev/up.sh`, `dev/site-up.sh` and `dev/seed.sh`.

`oracle` and `e2e` are commands of the harness that built this repository. They run these same suites and record the runs. They are not part of the repository.

## Layout

```
src/RealWorld.Host/             the host: composition (RealWorldHost.cs), tokens (AccessTokens.cs), grants, startup checks, CORS for the dev site, migrations
src/RealWorld.Conduit/          the Conduit module: Domain, Contracts, Application, Infrastructure, Api (the native API, the RealWorld surface, module.json)
tests/                          architecture rules, module tests, host tests (real host, real PostgreSQL)
site/                           the public Conduit site (Vite, React 19, TanStack Router and Query, the shared stylesheet)
web/                            the admin web project over the native API (the Eolent kit)
dev/                            development scripts (above) and the conformance fixtures
deploy/                         the Compose stack, its public image (deploy/public/), check.sh, backups
Dockerfile                      the host image
AGENTS.md, llms.txt             guidance for agents (and people) working in the code
NOTES.md, FINDINGS.md           the agent's decisions, and what Eolent did not provide
PROVENANCE.md, agent/           the recorded runs that produced the code
```

## Two surfaces over one domain

Both surfaces call the same application services, so every rule (validation, ownership, permissions) exists once.

- **The RealWorld surface, `/api/*`.**
  - The API of the RealWorld specification, which the site uses. It is plain minimal-API code in the module's Api project.
  - It is authenticated and authorized with the kernel's helpers. Public reads declare neither on purpose.
  - Tokens are the host's own HS256 JWTs (`sub`, `tenant_id`), sent as `Authorization: Token <jwt>` or `Bearer <jwt>`.
  - It is in English only.
- **The native Eolent API, `/api/v1/*`.**
  - An ordinary Eolent module API: OpenAPI at `/openapi/v1.json`, operations declared in `src/RealWorld.Conduit/RealWorld.Conduit.Api/module.json`, and conformance with the Eolent specification.
  - Updates take `If-Match`. Its messages are localized.
  - The admin uses it.
  - `GET /api/v1/me/access` lists the caller's permissions.

There is one tenant, which holds everything. It is created from `Tenants:Bootstrap` and resolved as a fixed tenant, so clients send no tenant header.

Error bodies of the RealWorld surface are an object with the one key `errors`:

| Status | Body |
|---|---|
| 422 | `{"errors":{"<field>":["can't be blank"]}}`, `["is invalid"]`, `["has already been taken"]` |
| 409 | a username or e-mail address that is taken: `{"errors":{"username":["has already been taken"]}}` |
| 401 | no or a bad token: `{"errors":{"token":["is missing"]}}`; a failed login: `{"errors":{"credentials":["invalid"]}}` |
| 403 | `{"errors":{"<resource>":["forbidden"]}}`, for example `article` |
| 404 | `{"errors":{"<resource>":["not found"]}}` |
| 503 | an update that lost its retries against concurrent writers: `{"errors":{"server":["is busy, try again"]}}` with `Retry-After` |

The native API answers errors as `application/problem+json` (RFC 9457) with Eolent's codes and a `traceId`.

## Permissions

The rules are enforced in the application services, so both surfaces obey them.

| Permission | Held by | Rule |
|---|---|---|
| `Conduit.Articles.Read`, `.Create`, `.Update`, `.Delete` | member | create: the author is the caller; update and delete: own only |
| `Conduit.Articles.Moderate` | moderator | with `Delete`: delete another's article through the native `Delete` operation |
| `Conduit.Comments.Read`, `.Create`, `.Delete` | member | delete: own only |
| `Conduit.Comments.Moderate` | moderator | as for articles |
| `Conduit.Accounts.Read`, `.Update`, `.SetModerator` | moderator | the only reader of other accounts' e-mail; the native patch takes no moderator flag |

- **Who holds what.** Every account holds the member set. An account with the moderator flag also holds the moderator set.
- **The moderator flag.**
  - It is set only by `POST /api/v1/accounts/{accountId}/actions/set-moderator`. Nothing under `/api/*` maps it.
  - The last moderator cannot be demoted.
  - The first moderator comes from `Conduit:Bootstrap:Moderator` at startup, while there is none.
- **E-mail addresses.** An address is in no profile, article, comment or list. Only the account itself (`GET`/`PUT /api/user`) and a moderator (through the native `Account` record) can read it.
- **Password hashes.** The hash (PBKDF2) is in no response, OpenAPI description, event or log.

## Notices

- **The RealWorld assets.** `site/public/styles.css` (the shared Conduit stylesheet) and `site/public/default-avatar.svg` (the default avatar) are unchanged copies of the RealWorld project's assets, under
  the MIT License. The notice is [NOTICE](NOTICE). The built site ships it as `NOTICE.txt`, next to the two files.
- **The site's dependencies.** Every package that the site ships to the browser is listed with its licence in [site/THIRD-PARTY.md](site/THIRD-PARTY.md). The same file names the Ionicons stylesheet and the fonts that
  `index.html` loads from their CDNs.
- **Eolent.** The Eolent packages (`Eolent.*` on NuGet, `@eolent/*` vendored as tarballs in `site/kit/` and `web/kit/`) are licensed by the Eolent project. See its repository.
