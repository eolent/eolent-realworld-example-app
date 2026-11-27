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
