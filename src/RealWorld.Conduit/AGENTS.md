# AGENTS.md: the Conduit module

Guidance for AI coding agents (and humans) working on this module. Read the repository's root `AGENTS.md` first; this file only adds what is specific to the module.

## What the module is

A module of an application on Eolent (ADR 0004 layout): a folder `src/RealWorld.Conduit/` with five layer projects (Domain, Contracts, Application, Infrastructure, Api) and the package project that references them, plus `tests/RealWorld.Conduit.Tests/`. Its first entity is `Account` (tenant-scoped, audited, versioned), with its operations under `/api/v1/accounts`, declared in `AccountEndpoints`; `module.json` is the manifest (permissions, entities, operations) and `ConduitModule` registers the module's services. A module created with `--external true` (what `eolent module add` does outside the eolent-dotnet repository) has the application's own prefix, `RealWorld`, and lives outside the `Eolent.` namespace; one created without it belongs to the eolent-dotnet repository and has the prefix `Eolent`.

Conduit is the RealWorld blogging platform: accounts (stage RW1), profiles and follows (RW2; `ProfileService`, the join entity `Follow`, the surface in `RealWorldProfileEndpoints`), articles and tags (RW3; `ArticleService`, the entity `Article` with its native API in `ArticleEndpoints`, the join entity `ArticleTag`, the surface in `RealWorldArticleEndpoints`), comments and favorites later. People use it through the RealWorld API under `/api/*` (plain minimal-API endpoints in `RealWorldUserEndpoints`, errors in the `{"errors": ...}` format of `RealWorldErrors`); moderators also through the native API under `/api/v1` (manifest, OpenAPI). Both surfaces call the same `AccountService`, which holds every rule and every ownership check once. There is no PRD or ERD in the hub for it: the RealWorld specification (`specs/api/openapi.yml` and its Hurl suite) and the brief in `NOTES.md` stand in for them.

Rules that are specific to this module:

- `Account.PasswordHash` is in no request or response record, no event and no log line; it is listed in `sensitiveProperties`, so the audit log redacts it. `Account.IsModerator` is in no request or response record either: only `POST /api/v1/accounts/{accountId}/actions/set-moderator` and `ConduitBootstrap` change it.
- Accounts are made by registration only (`POST /api/users`); the generated native create was removed on purpose.
- `Follow` is a join entity written by hand (no native endpoint, no permission of its own; following needs a caller, reading a profile is public). It is `IVersioned` although it is never changed: only then does the data layer report a lost delete race as `ConcurrencyConflictException`, which `ConflictRetry` repeats. A profile (`Profile`, `RealWorldProfile`) never carries an e-mail address.
- Articles: the author is the caller; only the author changes an article (a moderator neither); only the author deletes it on the surface, and a caller with `Conduit.Articles.Moderate` also deletes another's through the native `DELETE` (`DeleteAsync(..., allowModeration: true)`). These checks are in `ArticleService`, never only in an endpoint. The slug is made once (kebab title + 8 characters of the id) and never changes. Tags are `ArticleTag` rows with a position; an update diffs them, and bumps the article's `UpdatedAt` so the article's version is where concurrent changes meet.
- Updates without a version (`PUT /api/articles/{slug}`, the native `PATCH /api/v1/articles/{articleId}`, declared `.RetriesOnConflict()`) run through `ConflictRetry`; the native `DELETE` keeps `If-Match`. A list item (both surfaces) has no body; counts come from queries.
- `ProfileTests.Every_surface_endpoint_but_the_public_ones_refuses_an_anonymous_caller` lists the public endpoints of `/api/*`; a new public one must be added there on purpose.
- The permissions of a caller come from `ConduitGrantStore` (the host registers it as the `IGrantStore`): the member set for every account, the moderator set for the flagged ones (`ConduitPermissions`).
- A new endpoint under `/api/*` maps the kernel's `RequireAuthenticatedCaller()` or `RequirePermission(...)` (a public read declares neither on purpose); one under `/api/v1/` is an `EolentOperation`.

## Layout

| Project | Holds | May use |
|---|---|---|
| `RealWorld.Conduit.Domain` | entities and their rules | the kernel |
| `RealWorld.Conduit.Contracts` | what other modules may use: lookups and events | nothing |
| `RealWorld.Conduit.Application` | use cases, validators, store interfaces | Domain, Contracts, the kernel |
| `RealWorld.Conduit.Infrastructure` | the EF Core model and stores | Application, Domain, Contracts |
| `RealWorld.Conduit.Api` | `module.json`, `ConduitModule`, endpoints | Application, Infrastructure, Contracts |
| `RealWorld.Conduit` | the package that references the layers | |

Architecture tests (`tests/Eolent.Architecture.Tests`) and the banned-API analyzer fail a build that breaks these rules. Another module is used through its `Contracts` project only, and only if `module.json` lists it under `dependencies` (ADR 0009).

## How to add things (do it in this order)

1. **A property of an entity**: Domain (the property), Infrastructure (`AccountModel`: type, length, index), Application (the validator and the DTOs), Api (the response record and the endpoint). Update the PRD requirement and the ERD first.
2. **A new entity**: run `eolent entity add <Entity> --module Conduit --field name:string:required ...` (MCP tool `add_entity`; it writes the files of all layers, the registration, the endpoint mapping, the permissions and the manifest, and runs the tests; `--dry-run` shows the steps; `--json` for an agent), then `eolent migrations add <Name>` (MCP tool `add_migration`). Do it by hand only for what the command cannot do (references, rules, events). The entity name in `module.json` must match the class name; a tenant-scoped entity must implement `ITenantScoped`.
3. **An operation**: declare it once with `EolentOperation` in `AccountEndpoints`, add its permission to `module.json`, then run the module's tests with `EOLENT_UPDATE_MANIFESTS=1` (they rewrite `operations`), build, and run them again.
4. **An event**: add it to `module.json` (`events`, direction `publishes`, with `entity`), and create it through `IOutbox.Publish` inside the use case so it is saved with the change.
5. **A permission or feature**: only in `module.json`, with the module's PascalCase prefix; check it with `RequirePermission` on the endpoint.

## Rules that are easy to break

- Never use `Guid.NewGuid()` for an entity or an event; use `IIdGenerator`.
- Never write `TenantId` yourself, and never use `IgnoreQueryFilters()` outside tests (the Infrastructure layer bans it).
- Never set `Version` yourself; the data layer does. A change endpoint must call `CheckIfMatch` before it looks at the body.
- Do not reference another module's tables, entities or Infrastructure. Use its `Contracts` lookups, and keep only its ids in your tables.
- A document that must not change after it is issued takes a snapshot of what it needs from other modules (ADR 0009, rule 4).
- The module ships no migrations: the application owns them (`docs/data-layer.md`).

## What the platform does for you (so you do not write it again)

- **Idempotency**: `.Idempotent()` on an endpoint makes the platform read the `Idempotency-Key`, replay the stored response for a repeat, and refuse a reused key with another body. The claim is saved in the same transaction as the work, which is why a use case must save through `IUnitOfWork.CommitAsync`: an idempotent endpoint whose use case saves any other way is not protected (the platform logs a warning).
- **Concurrency**: `.RequiresIfMatch()` and `.EmitsETag()` declare the contract; the endpoint calls `CheckIfMatch` and `SetETag`, the data layer sets `Version`.
- **Tenant isolation, audit and the outbox** come from the data layer and the unit of work.

## Tests

`dotnet test tests/RealWorld.Conduit.Tests`. Write the rules as tests of the use cases with the store replaced by a list in memory (see `AccountServiceTests`); add a test on a real database for anything the database enforces (unique indexes, constraints) in the data tests of the repository. Name each test after the PRD requirement it checks.

The store tests of the template run on the in-memory provider: they do not check how a query is translated or how the database compares text and ids. Text search (`Contains`) follows the database collation: on SQL Server it is usually case-insensitive and on PostgreSQL case-sensitive, so decide the rule you want and normalise in the store. The repository's data tests check the patterns the template uses (paging by sort value and id) on a real PostgreSQL and SQL Server (`KeysetPagingContract`); add a test there for any other query shape you introduce.
