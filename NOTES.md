# NOTES

A short log, newest last: deviations from the brief's "What is decided", design choices a reader would not guess, and what is left.

## RW1: accounts and tokens (2026-11-27)

**State.** `oracle auth errors_auth`: both files pass (43 requests). `dotnet build` (warnings as errors), `dotnet test` (architecture 6, module 25, host 28) and `dotnet run --project src/RealWorld.Host -- --manifests=check` pass.

### How it is built

- Created with `dotnet new eolent-saas -n RealWorld -o .` (the MCP `new_application` would have made a subfolder; see FINDINGS) and `add_module Conduit --entity Account` (username, email, bio, image), then `add_migration Initial`.
- **Host composition** moved from `Program.cs` into `src/RealWorld.Host/RealWorldHost.cs` (`Build(args, configure)` and `RunAsync`), so the tests build exactly the production host with their own settings. `Program.cs` is two lines.
- **No identity module** (decision 3). Removed from the host, the package list and `deploy/compose.yaml`. The host issues HS256 JWTs itself (`AccessTokens.cs`: `sub` = account id, `tenant_id`, `iss` = `aud` = `realworld`, 1 day) with `JsonWebTokenHandler`, which comes with the JwtBearer package the template already referenced (no new package). It accepts `Authorization: Token <jwt>` (an `OnMessageReceived` hook) and `Bearer <jwt>`. Each user response carries a fresh token.
- **One tenant** (decision 2): `Tenants:Bootstrap` in `appsettings.json` has a fixed `Id`, and the host sets `TenancyOptions.FixedTenantId` from that setting. `AdministratorEmail` is a placeholder (`administrator@conduit.invalid`) because the tenants bootstrap requires one, and no identity module will ever bind it.
- **Grants** (decision 3): `ConduitGrantStore` (Application layer) reads only the moderator flag. Every account gets `ConduitPermissions.Member`; a moderator also gets `ConduitPermissions.Moderator`. An unknown principal and every host-level request get nothing. The host registers it as the `IGrantStore`. `GET /api/v1/me/access` is `MapEolentAccess("conduit")` inside `MapEolentConduit`, so its operation (`conduitMeAccessGet`) belongs to the conduit manifest. All 12 permissions of the brief are declared now, including those for articles and comments, so the sets are complete from RW1 on.
- **Password hash** (decision 4): `PasswordHasher` uses `Rfc2898DeriveBytes.Pbkdf2`, SHA-512, 210,000 iterations, a 16-byte salt, stored as `pbkdf2-sha512$iter$salt$hash`. A login for an unknown address still verifies against a dummy hash, so its timing does not reveal which addresses exist. `passwordHash` is in the entity's `sensitiveProperties`. It is not `[AuditIgnore]` on purpose: the audit entry then records that it changed, redacted.
- **Startup refusal** (decision 4): `StartupChecks` runs in `RealWorldHost.Build`, before anything else, in every environment except Development. The rules:
  - Signing key (`Conduit:Tokens:SigningKey`): refused when missing, under 32 bytes, or equal to the development key.
  - Bootstrap password (`Conduit:Bootstrap:Moderator:Password`): refused when missing, under 12 characters, or equal to the development password.
  - Messages name the setting, never its value.
  - Skipped for `--manifests=check`, `--openapi=`, `--migrate` and EF design time (`EF.IsDesignTime`), which serve nothing.
  - The development values are only in `appsettings.Development.json`.
- **Error branch** (decision 5): `RealWorldErrors.UseConduitRealWorldErrors()` is `UseWhen(/api and not /api/v1)`. It sits after `UseAuthentication` and before `UseEolentAuthenticationCheck`, and inside `UseEolentProblemDetails`, so it answers first. Its mapping:
  - Validation → 422. `Required` → "can't be blank", anything else → "is invalid". The field is the last segment of the item's pointer.
  - `Conduit.Accounts.UsernameTaken` and `Conduit.Accounts.EmailTaken` → 409 "has already been taken".
  - 401 → `token: is missing`. 403 and 404 → `<resource>: forbidden | not found`, where the resource comes from the path (user, profile, article, comment, tag, or `resource`).
  - 405 → `method: is not allowed`. 412 and 409 → 409 `<resource>: was changed by another request`.
  - 503 → `server: is busy, try again` with `Retry-After: 2`. Any other failure → 500 `server: could not handle the request`, logged.
  - An unreadable body → 422 `body: is invalid`.
  - Wrong credentials → 401 `credentials: invalid`, written by the login endpoint itself.
- **Moderator flag** (decision 7): it is in no request or response record. The body of `POST /api/v1/accounts/{accountId}/actions/set-moderator` is `{"moderator": true|false}`, **not `isModerator`**, so the OpenAPI description never names the flag; the tests check that. `SetModeratorAsync` counts the moderators and makes the change inside `IUnitOfWork.ExecuteSerializableAsync`. A test runs two concurrent demotions of the only two moderators: one gets 200, the other 409 `Conduit.Accounts.LastModerator`, and one moderator is left (5 rounds).
- **Bootstrap** (decision 7): `ConduitBootstrap` (a hosted service registered by the module after the tenants module, so it runs after the tenants bootstrap and after the migrations) runs in the fixed tenant. It creates the configured moderator while there is none. If its insert hits the unique index of username or e-mail, it succeeds only when that moderator now exists, and fails startup otherwise; the configured name never promotes an ordinary member.
- **Ownership in the service** (decision 6): `AccountService.UpdateAsync` lets an account change itself, and requires `Conduit.Accounts.Update` for anybody else. `SetModeratorAsync` requires `Conduit.Accounts.SetModerator`. The endpoint declarations and the service both check.
- **Rules of input**:
  - E-mail addresses are trimmed and stored in lower case, so uniqueness ignores case. Usernames are trimmed and compared exactly.
  - Unique indexes on (tenant, username) and (tenant, email).
  - Passwords are 8 to 256 characters (NIST minimum; the maximum bounds the hashing cost).
  - An empty bio or image becomes null.
- **Native API of Account**: list, get, PATCH (If-Match; username, email, bio, image, password) and set-moderator, all for moderators. The generated `POST /api/v1/accounts` and its permission `Conduit.Accounts.Create` were removed (decision 8: registration only); the generator made no delete.

### Deviations

- **PUT /api/user already runs through `ConflictRetry`** in RW1 (the brief asks for it from RW3). There is no `.RetriesOnConflict()` declaration for it, because a surface endpoint is not an `EolentOperation` and so has no description to put the 503 in. An exhausted retry (503 `Eolent.Unavailable`) is answered `503 {"errors":{"server":["is busy, try again"]}}` with `Retry-After: 2`. The native PATCH keeps its If-Match contract.
- **The moderator's read of other accounts' e-mail is not audited yet.** Decision 6 asks for "an audited read". The kernel refuses a manifest with `auditReads` (`ManifestOptions.SupportsAuditReads` is false; see FINDINGS), and `IAuditTrail.RecordAction` is for mutating actions. Left for a later stage.
- **Changes of the moderator flag reach the permission cache up to 30 s late** (`AuthorizationOptions.CacheDuration`, default 30 s). The application's `IGrantStore` has no hook to invalidate it. The flag in the database changes at once; the tests check the database and the native record, not `me/access` right after a change.
- **Deploy kit**: the host's environment in `deploy/compose.yaml` and the variables in `deploy/.env.example` now name RealWorld's secrets instead of the identity provider. The `web` part of the kit is untouched and its profile is commented out until a web project exists. The kit was not run in RW1.

### Where I learned Eolent

The MCP `search_docs` has no Eolent documents in this build. I read the XML documentation, the embedded `module.schema.json`, the tenants module's manifest and its `i18n/*.json`, and the `BannedSymbols.txt` files, all from the Eolent packages in the NuGet package cache (files the application ships with). I did not read the eolent-dotnet source checkout that happens to be on this machine.

### Running the tests

`tests/RealWorld.Host.Tests` start the real host in-process (Kestrel on a free port, Production environment, the shipped `appsettings.json`) on a fresh database of the PostgreSQL that `dev/up.sh` starts (`localhost:54329`), or of `REALWORLD_TEST_POSTGRES`. Each database is dropped afterwards. Run `dev/up.sh` before `dotnet test`.

Those tests cover the rules of decisions 4 to 7 that the Hurl files do not reach:

- `StartupTests`: a bad key or bad bootstrap password refuses to start, good ones start.
- `SecretTests`: no secret in logs, outbox, audit or events; the creation audit is redacted; the manifest marks the hash sensitive; the audit covers the `RealWorld.Conduit.` root.
- `AccountAccessTests`:
  - The description names neither the hash nor the flag.
  - The moderator's list shows e-mail and neither the hash nor the flag.
  - A member gets 403 on the native list, get and patch.
  - No other person's e-mail appears on `/api/*`.
  - `isModerator` is ignored by PUT and PATCH.
  - A member gets 403 on set-moderator; a moderator promotes and demotes.
  - Error bodies have the one key `errors`.
  - Both token schemes are read.
- `ModeratorTests`:
  - The bootstrap creates a moderator once.
  - Two concurrent starts both succeed with one moderator.
  - A bootstrap name that belongs to a member fails.
  - Concurrent demotions end with one moderator.
- `EndpointScopeTests`: the kernel's undeclared-endpoint check reports `/api/v1/` and ignores `/api/`.
- `AccountServiceTests` (module) hold the same rules without a database.

### Left

- The audited read of e-mail (see Deviations).
- Articles, comments, profiles, tags, favorites and follows (RW2 and later), with `.RetriesOnConflict()` on their native updates.
- The web project (later stages).
