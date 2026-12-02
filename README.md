# RealWorld on Eolent

This is [RealWorld](https://github.com/realworld-apps/realworld) ("Conduit", a Medium-like blogging site) built on [Eolent](https://github.com/eolent/eolent), the open-source modular framework for multi-tenant business applications: an ASP.NET Core host with one Eolent module, `Conduit`, a public site, and an admin web project.

It was **built by an AI agent**, alone, from an empty folder, against a written brief: the agent used Eolent's own command line and MCP server to generate the application, the module and the screens, wrote the rest, and ran the RealWorld test suites (Hurl for the API, Playwright for the site) and Eolent's conformance suite until they passed. No person edited the code. How the runs were set up and recorded (the brief, the harness scripts, every transcript, the oracle history and the cost) is in the harness repository `eolent/eolent-realworld`, and `PROVENANCE.md` lists the runs this application came from; what the agent decided and where Eolent fell short are in [NOTES.md](NOTES.md) and [FINDINGS.md](FINDINGS.md).

## Run it for a demonstration (Docker Compose)

You need Docker with Compose v2.

```bash
cd deploy
cp .env.example .env
# fill in the three secrets, for example:
#   POSTGRES_PASSWORD=$(openssl rand -hex 24)   JWT_SIGNING_KEY=$(openssl rand -base64 48)   MODERATOR_PASSWORD=$(openssl rand -hex 16)
docker compose up -d --build
```

- The site and the API: http://localhost:8088 (`/api/...` is the RealWorld API, `/openapi/v1.json` the native API's description).
- The admin: http://localhost:8089 — sign in as the first moderator, `moderator@conduit.local` with your `MODERATOR_PASSWORD`.
- `docker compose down` stops it; `docker compose down -v` also deletes the data.

The stack is PostgreSQL, a one-shot `migrate` (the host image with `--migrate`), the host (Production environment) and `front` (Caddy serving the built site and admin and proxying `/api`). Compose refuses to start while a secret is missing, and the host refuses a signing key shorter than 32 bytes or the development key, and a bootstrap password shorter than 12 characters. [DEPLOYMENT.md](DEPLOYMENT.md) has the details (ports, backups).

`deploy/check.sh` builds and starts the stack from scratch with throwaway secrets on ports 18088/18089, runs the RealWorld Hurl suite against it and removes everything again.

## Develop

You need the .NET 10 SDK, Node.js 24, Docker, and for the API suite [Hurl](https://hurl.dev).

| Script | What it does |
|---|---|
| `dev/up.sh` | PostgreSQL in Docker (port 54329), the migrations, the host on http://localhost:8000 (Development), in the background; `dev/down.sh` stops both and drops the database |
| `dev/site-up.sh` | builds the public site for `SITE_API_URL` (default `http://localhost:8000/api`) and serves it on http://localhost:3000; `dev/site-down.sh` stops it |
| `dev/seed.sh` | makes the demo account `johndoe` with two articles and a comment through the public API |
| `dev/conformance.sh` | runs Eolent's conformance suite (`EOLENT_CONFORMANCE` = its folder) against `/api/v1` of the running host |

In Development the host signs tokens with a development key and creates the moderator `moderator@conduit.local` / `moderator-password-dev` (both from `src/RealWorld.Host/appsettings.Development.json`; a Production host refuses them).

Tests:

```bash
dotnet build                                   # warnings are errors
dotnet test tests/RealWorld.Conduit.Tests      # unit tests and the manifest check of the module
dotnet test tests/RealWorld.Architecture.Tests # the layer rules
dotnet test tests/RealWorld.Integration.Tests  # needs dev/up.sh running: the rules of the brief over HTTP, the database and host processes
dotnet run --project src/RealWorld.Host -- --manifests=check
(cd web && npm ci && npm run typecheck && npm test && npm run build)
(cd site && npm ci && npm run typecheck && npm test && npm run build)
hurl --test --variable host=http://localhost:8000 --variable uid=$RANDOM <realworld>/specs/api/hurl/*.hurl   # the RealWorld API suite
```

The commands `oracle` (the Hurl suite) and `e2e` (the Playwright suite) that NOTES.md mentions are `build/oracle.sh` and `build/e2e.sh` (CI runs them; the harness repository has the copies the agent had on its path). Without them, run Hurl as above and the Playwright files of `specs/e2e` of the RealWorld repository against http://localhost:3000.

## Layout

```
src/RealWorld.Host/              the host: modules, tenancy (one fixed tenant), its own JWTs, startup checks, the moderator bootstrap, migrations
src/RealWorld.Conduit/           the module, five layers: Domain, Contracts, Application (the use cases and rules), Infrastructure (EF Core), Api (both surfaces, module.json)
tests/RealWorld.Conduit.Tests/   unit tests of the module; tests/RealWorld.Architecture.Tests/ the layer rules; tests/RealWorld.Integration.Tests/ tests against the running application
web/                             the admin: Eolent's web template (React, @eolent/shell and ui) with the generated screens of Account, Article and Comment
site/                            the public Conduit site: Vite, React 19, TanStack Router and Query, the shared RealWorld stylesheet
deploy/                          the Compose stack, its check, backup and restore scripts
dev/                             the development scripts
```

## Two surfaces over one domain

| | RealWorld surface | Native surface |
|---|---|---|
| Paths | `/api/users`, `/api/user`, `/api/profiles/...`, `/api/articles/...`, `/api/tags` | `/api/v1/accounts`, `/api/v1/articles`, `/api/v1/comments`, `/api/v1/me/access` (and the kernel's tenants, audit and localization) |
| What it is | plain minimal-API endpoints, the RealWorld contract | Eolent operations: in the manifest and `/openapi/v1.json`, keyset lists, `If-Match`, idempotent creates, localized errors |
| Errors | `{"errors": {"<field>": ["can't be blank" \| "is invalid" \| "has already been taken"]}}`: 422 validation, 409 a taken username or e-mail, 401 `{"errors":{"token":["is missing"]}}`, 403/404 `{"errors":{"<resource>":["forbidden" \| "not found"]}}` | `application/problem+json` (`Eolent.Validation` 400, `Eolent.Forbidden` 403, ...) |
| Tokens | `Authorization: Token <jwt>` or `Bearer <jwt>`, both read by the host | the same tokens |

Both call the same application services, so every rule (ownership, validation, the moderator flag) exists once, and both go through the same authentication and permission checks.

## Permissions

| Permission | Held by | Rule |
|---|---|---|
| `Conduit.Articles.Read`, `.Create`, `.Update`, `.Delete` | every account (member) | create: the author is the caller; update and delete: own only |
| `Conduit.Articles.Moderate` | moderator | with `Delete`: delete another's article through the native `DELETE` |
| `Conduit.Comments.Read`, `.Create`, `.Delete` | member | delete: own only |
| `Conduit.Comments.Moderate` | moderator | with `Delete`: delete another's comment through the native `DELETE` |
| `Conduit.Accounts.Read`, `.Update`, `.SetModerator` | moderator | the only reader of other accounts' e-mail addresses (each read is in the audit log); `POST /api/v1/accounts/{id}/actions/set-moderator`; the last moderator cannot be demoted |
| `Audit.AuditLogs.Read` | moderator | the audit log |

A moderator holds the member set plus the moderator rows. Accounts are made by registration only; the first moderator comes from `Conduit:Bootstrap:Moderator` at the first start.

## Notices

- The shared Conduit stylesheet (`site/public/styles.css`) and the default avatar (`site/public/default-avatar.svg`) are from the RealWorld project and MIT-licensed; they are shipped with their notice in [NOTICE](NOTICE).
- Every dependency of the public site is listed with its licence in [site/THIRD-PARTY.md](site/THIRD-PARTY.md) (`npm run licenses` in `site/` regenerates it).
- The Eolent packages are Apache-2.0.

## Licence

Apache License 2.0 ([LICENSE](LICENSE)); the two files of the RealWorld project that this repository ships are the RealWorld project's, distributed under its MIT licence; [NOTICE](NOTICE) has the text and says what is still to be checked against the upstream licence file.
