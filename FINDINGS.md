# FINDINGS

Places where Eolent's generated code, command line or MCP server, templates or documentation were not enough for the task. Each entry gives what I looked for, where I looked, what I did instead, and a guess of the minutes it cost.

## RW1

### 1. No Eolent documentation through the agent surface (~20 min)
- **Looked for:** how `IGrantStore`, `TenancyOptions.FixedTenantId`, `MapEolentAccess`, `RequireAuthenticatedCaller`, `ConflictRetry`, `sensitiveProperties`, module error codes and their messages, and the audit of a non-`Eolent.` namespace work.
- **Where:** the MCP `search_docs` answers *"This build has no snapshot of the Eolent documents; only the documents of the application are searched."* The application's `AGENTS.md` and `llms.txt` point to the eolent repository (specification, ADRs) and do not cover any of these.
- **Instead:** I dumped the XML documentation of every Eolent package in the NuGet cache into text files and searched them. I cut `module.schema.json` out of `Eolent.Kernel.dll`, and the tenants module's `module.json` and `i18n/*.json` out of `Eolent.Tenants.Api.dll`, to learn:
  - the keys of `entity` (`sensitiveProperties`), `errors` and `localization`;
  - that a message key is `<Code>.Title` / `<Code>.Detail`;
  - the `EmbeddedResource ... LogicalName="i18n/..."` convention, which only the doc comment of `EolentModule.LoadResources` mentions.
- **Would have helped:** the specification pages (`spec/*.md`) and the ADRs packaged with the tool, as the server promises "in a packaged tool".

### 2. The template has no host without the identity module, and no own tokens (~20 min)
- **Looked for:** a template or generator option for an application whose accounts are its own entity and whose host issues its own tokens (decision 3).
- **Where:** `eolent new --help`, `dotnet new eolent-saas --help` (options: only `--eolentVersion`), the root `AGENTS.md`.
- **Instead:** I rewrote the host by hand:
  - removed `IdentityModule`, `MapEolentIdentity`, the `Authentication:Authority` / `Audience` startup check, the `Identity` settings and the package;
  - added HS256 issue and validation (`AccessTokens.cs`), the `Token` scheme hook, and the `IGrantStore` registration;
  - edited `deploy/compose.yaml` and `.env.example`, which also assume the identity provider.
- **Would have helped:** `eolent new --identity none`, or a documented recipe for "an `IGrantStore` of your own plus `MapEolentAccess`". Nothing says that `MapEolentAccess` exists for this case, other than its doc comment.

### 3. No seam for testing the host in-process, and no host test project (~15 min)
- **Looked for:** how to start the template host in a test, which the brief's tests need: Production with bad secrets, two concurrent starts, log capture.
- **Where:** the template's `Program.cs` (top-level statements, no factory) and its tests (architecture tests only). `Directory.Packages.props` has no `Microsoft.AspNetCore.Mvc.Testing`.
- **Instead:**
  - moved the composition into `RealWorldHost.Build(args, configure)` / `RunAsync`;
  - wrote a harness on Kestrel at `127.0.0.1:0`, with a database per fixture on the dev PostgreSQL;
  - avoided adding a test package.
- **Would have helped:** a template host that exposes such a builder, plus a `tests/<App>.Host.Tests` project with a database fixture.

### 4. The generator cannot express a secret field, an internal flag or "registration only" (~10 min)
- **Looked for:** `--field` options for a field that is stored but never in a DTO (the hash, listed in `sensitiveProperties`) or never client-settable (the moderator flag), and an option to omit the native create.
- **Where:** `eolent --help`, the `add_entity` / `add_module` schema (types and lengths only).
- **Instead:** added `PasswordHash` and `IsModerator` by hand in Domain and Infrastructure, edited the manifest entity, and removed the generated `POST /api/v1/accounts` and the `Conduit.Accounts.Create` permission.
- **Also noticed in the generated code:**
  - `AccountEndpoints.cs` had an unused `ReadValue<T>` helper and a stray `\n,` in the object initializer of the patch;
  - the generated message for a new entity reads "Create a Account".
- **Would have helped:** a field flag such as `--field passwordHash:string:secret` (or `:internal`), and `--operations list,get,update`.

### 5. The manifest update cannot recover from a removed permission (~3 min)
- **Looked for:** how to regenerate `operations` after removing `Conduit.Accounts.Create`.
- **Where:** the module `AGENTS.md` ("run the module's tests with `EOLENT_UPDATE_MANIFESTS=1`").
- **What happened:** the update test first builds the module catalog. The old `operations` still name the removed permission, so `AddEolent` throws `ManifestException` before `ManifestOperations.Update` runs.
- **Instead:** I emptied `operations` by hand, then ran the update.
- **Would have helped:** the update path loading the manifest without checking `operations`, or the guide mentioning the case.

### 6. `MapEolentAccess` documents another operationId than it declares (~2 min)
- **Doc comment:** `GET /api/v1/me/access (operationId identityMeAccessGet ...)`.
- **What it declares:** mapped with `MapEolentAccess("conduit")`, the operation is `conduitMeAccessGet`, and the manifest must list it under the conduit module. I pinned the actual name in the manifest test.

### 7. `auditReads` is not supported, so "an audited read" has no mechanism (~5 min)
- **Looked for:** how to record the moderator's read of other accounts' e-mail (decision 6).
- **Where:** the schema has `entity.auditReads`, but `ManifestOptions.SupportsAuditReads` is "False until the audit module supports it, and a manifest that sets it is then refused". `IAuditTrail.RecordAction` is documented for custom actions and mutating operations.
- **Instead:** nothing yet; it is listed as left in NOTES.

### 8. EF design time runs the application's startup (~3 min)
- **What happened:** `eolent migrations add` (`dotnet ef`) builds the host through `Program`. An application check that refuses to start outside Development (decision 4) therefore breaks the migration command, which runs in Production by default.
- **Where:** the template and `AGENTS.md` do not mention it.
- **Instead:** I skip the checks when `EF.IsDesignTime` is set, and for `--openapi`, `--manifests` and `--migrate`.

### 9. No way to invalidate the effective-permission cache from an application `IGrantStore` (~2 min)
- **What happens:** `AuthorizationOptions.CacheDuration` (30 s) delays a promotion or demotion. Nothing an application grant store can call says "this principal's grants changed".
- **Where:** the `EffectivePermissionCache` doc lists only `SweepIfLarge`.
- **Instead:** I accepted the delay (spec: within 60 s) and noted it.

### 10. `new_application` always makes a subfolder (~2 min)
- **What happened:** the brief wants the application in the current (empty) folder. `eolent new <Name>` runs `dotnet new eolent-saas -n <Name>` without `-o .`, and has no output option.
- **Instead:** I ran `dotnet new eolent-saas -n RealWorld -o .` directly.

### 11. The tenants bootstrap requires an administrator e-mail even without the identity module (~2 min)
- **What happens:** `Tenants:Bootstrap:AdministratorEmail` is "required when the table is empty". It creates a pending administrator invitation that, without the identity module, nobody will ever bind.
- **Instead:** I set a placeholder `administrator@conduit.invalid`.

## RW2

### 1. A concurrent delete of an unversioned row escapes as a raw EF exception (~15 min)
- **What happened:** two concurrent `DELETE /api/profiles/{u}/follow` of one pair, run through `ConflictRetry`: the loser's `DELETE` affected 0 rows and `EfUnitOfWork.CommitAsync` threw `Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException`, not `ConcurrencyConflictException`. `ConflictRetry` did not retry it, and the surface answered 500. My own concurrency test found it; the Hurl suite does not.
- **Where I looked:** the doc of `ConflictRetry` says "A concurrent delete is a conflict too; the next attempt finds no row". It does not say that this holds only for `IVersioned` entities.
- **Instead:** `Follow` implements `IVersioned` (a `Version` column on a row that is never changed), which makes the kernel map the lost delete. The application layer could not catch the EF exception itself (EF Core is banned there).
- **Would have helped:** the unit of work mapping every `DbUpdateConcurrencyException` to `ConcurrencyConflictException`, or the docs saying that a deletable entity needs `IVersioned` for this.

### 2. No generator for a join entity or an entity without native endpoints (~10 min)
- **Looked for:** an `add_entity` option for an entity with two references and a unique pair, and no operations, no permissions, no screens (decision 8: "join entity ..., no native endpoint").
- **Where:** the `add_entity` schema (fields of scalar types only: no reference type, no unique index, no `--operations none`), the module's `AGENTS.md` ("do it by hand only for what the command cannot do (references, ...)").
- **Instead:** wrote the Domain class, `IFollowStore`, `FollowModel` and `EfFollowStore`, the registration and the manifest entry by hand, copying the shape of the generated Account files.
- **Would have helped:** `--field followerId:ref:Account`, `--unique followerId,followeeId` and `--operations none`.

### 3. No `migrations remove` in the command line or MCP server (~8 min)
- **What happened:** after changing `Follow` I needed to regenerate its (uncommitted) migration. The `eolent` tool offers `migrations add` and `apply` only. Deleting the two files left `HostContextModelSnapshot.cs` holding the old table, so a new `add` would have produced only an `AddColumn`.
- **Instead:** rebuilt the snapshot from `*_Initial.Designer.cs` (same model, other class header), re-ran `add_migration Follows`, and dropped and recreated the development database, which had the deleted migration applied.
- **Would have helped:** `eolent migrations remove` (`dotnet ef migrations remove` with the host's project options), and a word in `AGENTS.md` on resetting the development database.

### 4. Which Eolent package documentation applies is not obvious (~5 min)
- **What happened:** `search_docs` still has no Eolent documents (RW1 finding 1). The XML docs in `~/.nuget/packages/eolent.*` are of another build with the same version `0.1.0-alpha.0` and lack `ConflictRetry`, `UniqueViolationException` and `ConcurrencyConflictException`. The application restores from a repository-local package folder (`packageFolders` in `obj/project.assets.json`), whose XML has them.
- **Would have helped:** prerelease builds with distinct versions, or the docs served by the MCP server.

### 5. Small: the name of a validation item's pointer (~1 min)
- `ValidationItem.Required("/x")` takes a pointer, but the property that holds it is `BodyPath`, not `Pointer`. Found by the compiler.

## RW3

### 1. The MCP `add_entity` cannot give a text field a length, and the command line refuses lengths above 4000 (~8 min)
- **What happened:** `add_entity` with `"length": 200` (and any other value) failed with `the option "len=200" of "Title" is not required, a length, or precision=P,S`: the tool turns `length` into `len=N`, which the command line it runs does not accept (it wants `title:string:required:200`).
- **Then:** `eolent entity add ... --field body:string:required:100000` failed with the same message (`the option "100000" ... is not ... a length`). 4000 works, 8000 does not. Neither `--help`, the tool schema nor the message says there is a maximum, or what it is.
- **Instead:** I ran the command line directly with `:4000` for the body and widened it to 100,000 by hand (Domain rules, model, migration).
- **Would have helped:** the tool passing the length in the command line's syntax; a message such as "a length is 1 to 4000"; and a way to say "unbounded text" (`:text`).

### 2. The generator makes no native Delete, no reference field and no unique field (~15 min)
- **Looked for:** `--field authorId:ref:Account`, a unique `slug`, and `--operations ...,delete` (the stage needs a native `DELETE` with the `Delete` and `Moderate` permissions).
- **Where:** `eolent entity add --help`, the `add_entity` schema (types: string, int, long, decimal, bool, date, datetime, guid).
- **Instead:** added `Slug`, `AuthorId`, the foreign key and both indexes, `MapDelete` with `RequiresIfMatch`, and `IArticleStore.Remove` by hand. The generated endpoints had the same blemishes as in RW1 (an unused `ReadValue<T>`, a stray `\n,` in the patch's initializer, "Create a Article"). The generator also added `IArticleLookup` to Contracts; I kept it.
- **Would have helped:** a delete operation in the template (with If-Match), and `ref` / `unique` field options.

### 3. The template's update contract and the brief's `.RetriesOnConflict()` exclude each other, with no generator option (~6 min)
- **What happened:** the generated PATCH declares `.RequiresIfMatch()`; the kernel documents `RetriesOnConflict` as "not for an operation with `RequiresIfMatch`". Nothing generates a last-write-wins update.
- **Instead:** rewrote the native PATCH: no If-Match, `ConflictRetry` in a fresh scope per attempt, `.RetriesOnConflict()`. Noted as a deviation.
- **Would have helped:** `--concurrency if-match|retry` on `entity add`, or a note in the module guide about when to choose which.

### 4. The validation codes of the generated FluentValidation validators are not documented (~5 min)
- **Looked for:** which `ValidationItem.Code` `NotEmpty()` becomes through `ThrowIfInvalid`, so the RealWorld surface can say "can't be blank" (it needs a code ending in `.Required`).
- **Where:** the XML docs of `Eolent.Kernel.Validation` (`ThrowIfInvalid`: "one item per failure", nothing about codes).
- **Instead:** replaced the generated validators with hand-written rules that build `ValidationItem.Required`/`Invalid` (as for Account in RW1).
- **Would have helped:** the mapping of FluentValidation rules to item codes in the doc of `ThrowIfInvalid`.

### 5. Only keyset paging has a helper; offset paging with a total is hand work (~3 min)
- **What happened:** `ListQueryParser` and `ListCursorCodec` serve the native keyset list. The RealWorld list needs `offset`/`limit` and a total; there is no kernel helper for those parameters or for their validation.
- **Instead:** parsed them in the surface, validated them in the use case (`InvalidParameter`), counted and paged in the store.
- Not a defect (the native convention is keyset on purpose), but a recipe for "a second, offset-paged list next to the native one" would have saved the reading.

### 6. A unique violation of a child row is not a concurrency conflict for `ConflictRetry` (~4 min)
- **What happened:** two concurrent updates that add the same tag to one article can fail on the tag pair's unique index before the article's version check, depending on the order EF sends the commands. That is a `UniqueViolationException`, which `ConflictRetry` does not repeat.
- **Where:** the `ConflictRetry` doc speaks of concurrency tokens only.
- **Instead:** the use case catches the unique violation of `conduit_article_tags` and throws `ConcurrencyConflictException` (its constructor is public), so the retry repeats it.
- **Would have helped:** a sentence in the `ConflictRetry` doc on the case, or an option to treat named unique indexes as lost races.

### 7. Still no Eolent documents in `search_docs` (RW1 finding 1)
- The same answer as in RW1. Everything about `RetriesOnConflict`, `ConflictRetry`, `IPermissionChecker.HasAsync` and `EolentUnavailableException` came from the XML docs of the packages in the repository-local package folder.

## RW4

### 1. No way to give an entity an integer, database-drawn number beside its UUID (~10 min)
- **Looked for:** RealWorld comment ids are integers (`jsonpath "$.comment.id" isInteger`), while every generated entity has a UUIDv7 `Id` from `IIdGenerator`. I wanted a field option such as `--field number:long:sequence` (or `:identity`), or a documented recipe for "a public number next to the id".
- **Where:** the `add_entity` schema (types only, no generation option), `eolent entity add --help`, the module guide and `AGENTS.md` (nothing on sequences or numbering). `search_docs` still has no Eolent documents (RW1 finding 1).
- **Instead:** a `Number` property with `modelBuilder.HasSequence<long>(...)` and `HasDefaultValueSql("nextval('...')")` in the module's model, plus a unique index. The SQL is PostgreSQL's, written in a module layer that is otherwise provider-neutral. Infrastructure does not reference Npgsql, so `UseIdentityByDefaultColumn` was not available there.
- **Would have helped:** a generator field option for a database-drawn number, or a kernel helper (for example `IModuleModel` support for "a per-tenant number"; invoices need the same).

### 2. `entity add` makes an update operation and permission that cannot be left out (~6 min)
- **What happened:** the generator appended `Conduit.Comments.Update` to `module.json` after the module's own `Conduit.Comments.*` permissions (declared since RW1), and mapped a PATCH with If-Match. The brief has no comment update.
- **Also:** the same blemishes as in RW1 and RW3: an unused `ReadValue<T>`, a stray `\n,` in the patch's initializer, FluentValidation validators whose codes the surface cannot map (RW3 finding 4). The generated `CommentStoreTests` and `CommentServiceTests` were tied to the generated shapes.
- **Instead:** removed the PATCH, the permission and the validators. Emptied the comment operations in `module.json` before `EOLENT_UPDATE_MANIFESTS=1` (RW1 finding 5 again: a manifest that names a removed permission does not load). Rewrote the service tests.
- **Would have helped:** `--operations list,get,create,delete` (RW1-4 and RW3-2 asked for the same), and a generator that reuses permissions the manifest already declares.

### 3. The MCP `add_entity` still cannot pass a length (~1 min)
- RW3 finding 1 again: I used `eolent entity add ... --field body:string:required:4000` instead of the tool.

### 4. A unique violation of a join row is still not a lost race for `ConflictRetry` (~3 min)
- RW3 finding 6 again, for favorites: two concurrent favorites of one pair hit `ux_conduit_favorites_pair`.
- **Instead:** the use case turns that `UniqueViolationException` into `ConcurrencyConflictException`, so the retry repeats it.
- An "idempotent insert" helper in the unit of work (insert, or succeed when the unique key already exists) would remove this from every join table: this application now has three.

### 5. Whether rows removed by a database cascade are audited is not said (~4 min)
- **Looked for:** whether deleting an article through EF Core, with `ON DELETE CASCADE` to its comments and favorites, writes audit entries for the dependent rows. The manifest marks both entities `auditing: true`.
- **Where:** the XML docs of `Eolent.Audit.*` and `Eolent.Kernel.Data` (the audit is described as recorded from the unit of work's changes; nothing on cascades). No Eolent documents through `search_docs`.
- **Instead:** I rely on the database cascade (the tests check the rows are gone) and noted in NOTES that the dependents probably get no entry of their own. I did not load and delete the dependents one by one, which would be N rows per article delete.
- **Would have helped:** a sentence in the data or audit docs: "rows removed by a database cascade are not audited; load them if you need entries", or an option for it.

### 6. A 404 that names the missing resource is the module's own work (~4 min)
- **What happened:** the surface needs `article: not found` and `comment: not found` on the same route. `EolentException.NotFound()` carries only `Eolent.NotFound`. `EolentException.Of(code, 404, ...)` would allow a module code such as `Conduit.Comments.NotFound`, but each such code then needs an `errors` entry in the manifest and its texts in `i18n`, for every entity.
- **Instead:** the surface's endpoints name the resource in `HttpContext.Items` before each lookup, and the error branch reads it.
- Minor and arguably not Eolent's job. A `NotFound(entity)` that puts the entity name into the problem details (an extension member) would have kept the knowledge in the use case for both surfaces.

## RW5

### 1. `--ui` cannot add screens to an entity that exists (~15 min)
- **Looked for:** a way to write the generated screens of `Account`, `Article` and `Comment`, which earlier stages made without `--ui` (there was no `web/` then).
- **Where:** `eolent entity add --help`, `eolent web --help`, the `add_entity` schema. There are only `--ui` on `entity add` and `module add`. `entity add Article --ui --dry-run` answers "the entity already exists with another definition ... delete the entity's files and run the command again".
- **Instead:**
  - generated the same module and entities, with the same fields and `--ui`, in a throwaway application in the scratchpad (`eolent new RealWorld --web`, then `module add` / `entity add ... --ui`);
  - copied `web/src/modules/conduit/*` and `web/src/modules/index.ts` over;
  - typed them with `eolent web sync` against the real host.
- **Would have helped:** `eolent web screens <Entity> --module <Module>` (or `entity add --ui-only`), which reads the entity's fields and operations from the manifest and the OpenAPI description instead of from `--field`.

### 2. The generated screens follow the `--field` list, not the entity's operations (~10 min)
- **What happened:** the screens assumed the generator's default operations:
  - a create form for `Account`, which has no create (registration only) and whose permission `Conduit.Accounts.Create` does not exist;
  - an update form for `Comment`, which has no PATCH;
  - a `body` column in the article list, whose items have no body.
- **What caught it:** `eolent web sync` plus `npm run typecheck`, which is good. Without the sync the code would have compiled against nothing.
- **Instead:** removed the account create, made the comment detail read-only, added `articleId` to the comment create, and dropped the column. Then fixed the generated tests that described the removed forms.
- **Would have helped:** the generator reading the operations from the manifest (`operations` lists them, with their permissions) and writing only the screens that exist.

### 3. The web template knows only an OIDC sign-in (~20 min)
- **Looked for:** a kit `AuthSession` for an application that signs in with its own login (a password form and a token from its own API), which the stage asks for.
- **Where:** `@eolent/core` (`auth.d.ts`: `createStaticAuthSession`, "not a way to sign in"; `oidc`: `createOidcSession`), the template's `App.tsx`, `README.md` and `.env.example`.
- **What does not fit:** `AuthSession.signIn(returnTo)` is redirect-shaped and takes no credentials.
- **Instead:**
  - wrote `web/src/session.ts` (an `AuthSession` plus `login(email, password)`);
  - replaced the sign-in button with a form;
  - removed the `/callback` handling and `oidc-client-ts`;
  - removed the `VITE_*` settings from `vite-env.d.ts`, `.env.example` and the `Dockerfile`, which refuses to build without them;
  - removed the identity provider from the Caddyfile's CSP and from `deploy/compose.yaml`.
- **Would have helped:** `eolent web add --auth password|oidc`, or a documented recipe "an AuthSession over your own login".

### 4. The generated screens have no remove action (~10 min)
- **What happened:** the stage asks for one. The kit has `ConfirmDialog` and `useChange`, but nothing generated uses them for a `DELETE` with `If-Match`.
- **Instead:** wrote `remove.tsx`, gated by a permission passed in (here `Moderate`, not `Delete`), and put it in the list rows.
- **Would have helped:** a generated remove action (gated by the delete operation's permission, which the application can change) whenever the entity has a delete operation.

### 5. The conformance suite needs two tenants and principals that a fixed-tenant application without an identity module cannot provide on its own (~25 min)
- **What happened:**
  - the fixtures' schema requires tenants `a` and `b` and a token for each, even with `fixedTenant: true`;
  - the audit tests read `/api/v1/audit-logs` as both;
  - a token naming a tenant that does not exist is 401, so tenant B must be real, with an account that holds permissions in it.
- **Where:** `fixtures.schema.json`, `fixtures/example-fixed-tenant.json` (it has two tenants and gives no hint how a fixed-tenant deployment gets the second), the tests. No Eolent documents through `search_docs` (RW1 finding 1).
- **Instead:** wrote a Development-only host mode `--dev-principals` that:
  - creates tenant B (`TenantService.CreateAsync` with a fixed id, found in the XML docs) and its moderator;
  - prints the tokens.
  - Separately, a host-level grant decorator gives moderators `Audit.AuditLogs.Read`. The audit package exports no constant for it, so the string is written by hand.
- **Would have helped:** a section in the suite's README on fixed-tenant deployments ("tenant B is a second tenant you create for the test; the fixed tenant is tenant A"), and a documented way to mint test tokens for an application that issues its own.

### 6. An operation with `RetriesOnConflict` silently ignores a stale `If-Match` (~8 min)
- **What happened:** the native article PATCH (no `RequiresIfMatch`, by decision 9) answered 200 to `If-Match: "stale"` and overwrote the change. That is a precondition the client asked for and the server dropped. The generated admin form sends `If-Match` on every change and expects 412, so its "changed meanwhile" notice could never appear.
- **Where:** the kernel's `CheckIfMatch` answers 428 when the header is missing, so it cannot be called unconditionally. There is no "optional If-Match" in the operation builder.
- **Instead:** the endpoint calls `CheckIfMatch` only when the header is present, inside the retried attempt, and the description lists the 412.
- **Would have helped:** the kernel evaluating a sent `If-Match` on every operation that `EmitsETag`, or an `.AcceptsIfMatch()` next to `.RequiresIfMatch()`.
- **Related:** the suite's `concurrency` capability is all or nothing per deployment, with one resource. A deployment whose one creatable resource is last-write-wins must leave the whole capability out, including the ETag checks it would pass.

### 7. Installing the kit tarballs as the template's check script does is not portable (~5 min)
- **What happened:** `npm pkg set "dependencies.@eolent/<name>=file:<tarball>"` with `$EOLENT_KIT` writes this machine's absolute path into `package.json` and the lock file. Meanwhile the template's `Dockerfile` copies a `kit/` folder that nothing creates.
- **Instead:** copied the four tarballs into `web/kit/` and referenced them as `file:kit/<tarball>`. `docker build` of `web/` then works.
- **Would have helped:** `eolent web add --kit <folder>` doing exactly that.

### 8. Small ones (~5 min together)
- `new_application` (and `eolent new`) still always makes a subfolder (RW1 finding 10). For the scratch application that was what I wanted.
- The template's development proxy points at `http://localhost:5000`, while the application's own `dev/up.sh` (and the brief) use 8000. Edited `vite.config.ts`.
- `search_docs` still has no Eolent documents (RW1 finding 1). The behaviour of tokens for unknown tenants, `TenantService.CreateAsync(..., id)` and `ConfirmDialog` came from probing and from the packages' `.d.ts` and XML docs.

## RW6: the public site

### 1. Nothing makes a frontend that is not the kit's admin (~25 min)
- **Looked for:** a way to start a second web project on the kit's lower packages only (`@eolent/core`, `@eolent/api-client`), without `@eolent/ui`, `@eolent/shell` and Tailwind, for a public site with its own markup.
- **Where:** `eolent web add` and its MCP tool `add_web_project`, which take no such option and refuse when `web/` exists; `search_docs` ("frontend", "site", "parseError"); the kit packages' READMEs.
- **Instead:** wrote `site/` by hand:
  - copied the web project's `tsconfig.json` and tool versions, and vendored the two tarballs as in RW5 finding 7;
  - wrote a generator script for a **YAML** description that the host does not serve (the pinned `specs/api/openapi.yml`). `eolent web sync` only knows the host's own description and `web/`.
- **Would have helped:** `eolent web add --name site --bare` (core and api-client, no shell, no UI kit, no sign-in), and `eolent web sync --spec <file> --project <folder>`.

### 2. The application has no CORS setting, and no guide says where one goes in the pipeline (~10 min)
- **Looked for:** a CORS option of the host template or the kernel, and the place of `UseCors` among `UseEolentProblemDetails`, `UseAuthentication`, the application's own error branch and `UseEolentAuthenticationCheck`.
- **Where:** `search_docs` ("CORS", "origin"): only ADR titles that contain the word "origin"; the template's `Program.cs` and AGENTS.md; the web project, which avoids CORS with a development proxy.
- **Instead:** `SiteCors` registers a default policy in Development only, and `UseCors()` goes right after `UseRouting()`. A host test checks that a preflight is answered and that a 401 carries the header.
- **Would have helped:** a sentence in the host's AGENTS.md: "a browser client on another origin: `UseCors` after `UseRouting`, before authentication, Development only unless you mean it".

### 3. `Problem.errors` is typed as a list of nothing, so a parser cannot carry the RealWorld errors under that name (~5 min)
- **What happened:** the client's `parseError` returns a `Problem`, whose `errors` is `Record<string, never>[]` (the Eolent validation items). The natural place for `{"errors": {"email": [...]}}` is taken.
- **Instead:** the parser puts them in `fieldErrors`, which the index signature `[key: string]: unknown` lets through. The site narrows the problem with a type guard to read them back.
- **Would have helped:** a documented `extensions` member, or a generic `parseError<P extends Problem>` that the `ApiError` carries typed.

### 4. A network failure is not an error of the client (~5 min)
- **What happened:** `createClientFor` throws an `ApiError` for every HTTP answer, even a malformed 200 (`Eolent.Unexpected`, status 200). But when `fetch` itself rejects (offline, refused, timed out), the raw `TypeError` comes through.
- **Why it matters:** the suite asks for "Unable to connect" on a failed connection and for "unavailable" (not "signed out") at start. So the site has to classify "not an `ApiError`" as unreachable, which also catches its own bugs.
- **Would have helped:** an `ApiUnreachable` error (or `ApiError` with status 0 and code `Eolent.Unreachable`) thrown by the client for a rejected `fetch`.

### 5. The kit's `AuthSession` has no "cannot tell" state, and the client fixes the scheme and the token source (~10 min)
- **What happened:**
  - `AuthSession` knows a user or none, plus `hasEnded`. A session that holds a token it could not confirm (the server answered 5xx) has nowhere to say so, and `AuthUser` has no image for the navbar.
  - The client always writes `authorization: Bearer <getToken()>`. To send the stored token as `Token` on the one validating call, the site relies on an undocumented detail: the client copies the caller's headers first and writes `authorization` only when `getToken` returns a value.
- **Instead:** the site's session keeps its own snapshot (state and the full user) beside the kit's contract and exposes it with a `useSyncExternalStore` hook.
- **Would have helped:**
  - `AuthSession.getState?(): "loading" | "signedIn" | "signedOut" | "unavailable"`;
  - a `tokenScheme` option of the client;
  - a documented rule that an explicit `authorization` header wins.

### 6. Small ones (~5 min together)
- **Licence list.** The brief asks for a row in the licence list the application ships, and the template ships none (RW5 noted it too). `site/THIRD-PARTY.md` is the first.
- **Active class.** TanStack Router puts `active` on every `Link` whose route matches, and the feed toggle needs its own rule; `activeProps={{}}` turns that off. This is not Eolent's, but the kit's web project never meets it because `@eolent/shell` owns its links.
- **Docs.** `search_docs` now has the Eolent documents (`eolent-docs/...`), unlike RW1 to RW5. They were searched for CORS, custom error shapes and non-kit frontends, and have nothing on them.

## RW7: the public site, second half

### 1. Nothing new from Eolent was needed (~0 min)
The second half is all `site/`, which RW6 built outside the kit (RW6-1). This stage's three fixes were the site's own markup and routing, so no Eolent tool, template or document was consulted and none was missing. Finding RW6-1 still stands: a non-kit frontend has no generator, so every page of this half was written by hand in RW6.

## RW8: the stack in Compose

### 1. The deploy kit has room for one frontend only (~15 min)

- **Looked for:** how to serve a second frontend (the public site) beside the web project in `deploy/`. Looked in the template's `compose.yaml`, `web/Dockerfile`, `web/Caddyfile`, `DEPLOYMENT.md`, and `search_docs` for "deploy", "caddy" and "site".
- **Found:** the public service is built from `web/` and nothing else. No guide says where a second static frontend or a second address goes.
- **Did instead:** wrote `deploy/public/` (one Caddy image that builds both, with two site blocks). The service keeps its name, so the template's `restore.sh` still works.

### 2. The template's Caddy health check never turns healthy here (~5 min)

- **What happened:** `wget http://localhost:2019/config/` in the `caddy:2-alpine` container went to `::1`, where Caddy's admin endpoint (`localhost:2019`) did not answer. The container stayed `unhealthy` and `docker compose up --wait` failed.
- **Where:** on this machine (Docker 29, Compose v5). Without `--wait`, nothing notices.
- **Did instead:** pointed the check at `127.0.0.1`.

### 3. The image cannot get the Eolent packages without a change to the solution's restore (~10 min)

- **Template's way:** for packages that are not on nuget.org, the `Dockerfile` and `DEPLOYMENT.md` expect a `.nuget-feed` folder plus a `nuget.config` that names it, inside the solution.
  - A committed `nuget.config` that names a folder fails every restore where the folder is missing.
  - Nothing in the command line or the MCP server makes the folder.
- **Did instead:** a named build context `nuget-feed` (an empty `FROM scratch` stage that compose overrides). `deploy/check.sh` fills it from the local NuGet cache.
- **Would help:** a command such as `eolent packages export <folder>`, or the template doing this itself.

### 4. `DEPLOYMENT.md` and `.env.example` assume the identity module and an external provider (~15 min)

- **What happened:** an application without the identity module had to rewrite the steps about the identity provider, the tenant bootstrap variables, the checklist and the troubleshooting table by hand.
  - The variables are `AUTHENTICATION_*`, `TENANT_*`, `HOST_OPERATOR_*` and `WEB_CLIENT_ID`.
  - RW1 had already changed the compose environment.
- **Would help:** a template option (or sections marked per module) for an application that issues its own tokens.
