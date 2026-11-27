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

## RW2: profiles and follows (2026-11-27)

**State.** `oracle` (all four files: `auth`, `errors_auth`, `profiles`, `errors_profiles`): 56 requests pass. `dotnet build` (warnings as errors), `dotnet test` (architecture 6, module 32, host 34) and `--manifests=check` pass. `dev/up.sh` and `dev/down.sh` run twice in a row without error.

### How it is built

- **`Follow`** (Domain): a join entity written by hand (not `add_entity`, which would have made native endpoints and permissions; decision 8 wants none). One row per (tenant, follower, followee): unique index `ux_conduit_follows_pair`, a second index by followee, foreign keys to `conduit_accounts` (inside the module), and a check constraint that nobody follows themselves. Listed in `module.json` as a tenant-scoped, audited entity; the audit entry holds only the two ids. Migration `Follows` (`add_migration`).
- **`Follow` is `IVersioned`**, although a follow is never changed: see FINDINGS RW2-1. Without a version, two concurrent unfollows of one pair made the loser's delete a raw `DbUpdateConcurrencyException` (500). With it, the kernel reports `ConcurrencyConflictException`, `ConflictRetry` repeats the use case, and the next attempt finds nothing to delete.
- **`ProfileService`** (Application) holds the rules, so a later native surface can call it:
  - `GetAsync`: public. `following` is a query of the join table for the caller, false for an anonymous caller and for one's own profile.
  - `FollowAsync` / `UnfollowAsync`: 401 without a caller, 404 for an unknown username, **422 `{"errors":{"profile":["is invalid"]}}` for oneself** (the brief allows only the three RealWorld words; "is invalid" fits). Both are idempotent: following twice keeps one row, unfollowing what one does not follow answers 200 with `following: false`. A concurrent duplicate follow hits the unique index and is treated as success.
  - No permission is checked: the brief's table has no follow permission, and a follow changes only the caller's own relations. Being an authenticated account is the rule.
- **Surface** (`RealWorldProfileEndpoints`): `GET /api/profiles/{username}` declares nothing (public read on purpose; a token, when sent, is read for `following`); `POST` and `DELETE /api/profiles/{username}/follow` declare `RequireAuthenticatedCaller()`. Follow and unfollow run through `ConflictRetry` like `PUT /api/user`; an exhausted retry is the same 503 `server: is busy, try again`. The error branch of RW1 already named `/api/profiles/...` the resource `profile`.
- **Usernames are matched exactly** (case-sensitive), as in RW1's uniqueness rule.

### Tests of this stage

- `ProfileServiceTests` (module, in memory): anonymous read never follows; the profile record has no e-mail or secret; `following` per caller and in one direction; follow twice / unfollow twice; no self-follow (and no commit); 404 for all three use cases; 401 without a caller.
- `ProfileTests` (host, real database):
  - an anonymous read has exactly `username, bio, image, following` and no e-mail;
  - `following` per caller (follower with `Bearer`, another account, the followee itself);
  - self-follow and self-unfollow are 422 in the RealWorld shape, and no row is written;
  - unknown account: 404 `profile: not found` for anonymous read, read, follow and unfollow;
  - six concurrent follows and six concurrent unfollows of one pair, three rounds: all 200, one row, then none;
  - **security pipeline guard**: every route under `/api/` but not `/api/v1/`, except an explicit list of public ones (`POST /api/users`, `POST /api/users/login`, `GET /api/profiles/{username}`), answers an anonymous request with 401 `token: is missing`. A new endpoint that forgets `RequireAuthenticatedCaller` fails this test.
- They need the PostgreSQL of `dev/up.sh` (or `REALWORLD_TEST_POSTGRES`), as in RW1.

### Left

- As in RW1: the audited read of e-mail; articles, comments, tags, favorites and the feed (which will read `conduit_follows` by follower); the web project.
- No native API for profiles or follows yet (none is asked for); `ProfileService` is ready for one.

## RW3: articles, tags and the feed (2026-11-27)

**State.** `oracle` (all nine files of the stage list: the five of RW3 and the four before): 116 requests pass. `dotnet build` (warnings as errors), `dotnet test` (architecture 6, module 58, host 43) and `--manifests=check` pass. `dev/down.sh` and `dev/up.sh` run twice in a row without error. The host tests need the PostgreSQL of `dev/up.sh` (or `REALWORLD_TEST_POSTGRES`), as before.

### How it is built

- **`Article`** was made with `eolent entity add Article --module Conduit --field title:string:required:200 --field description:string:required:1000 --field body:string:required:4000` (the MCP tool refused every `length`, and the command line refuses more than 4000: see FINDINGS RW3-1). Then by hand: `Slug` and `AuthorId` (a foreign key to `conduit_accounts`, inside the module), `body` widened to 100,000, the native `DELETE`, the use cases. Migration `Articles` (`add_migration`).
- **`ArticleTag`** (written by hand, no native endpoint, like `Follow`): one row per (tenant, article, tag) with a `Position`, unique index `ux_conduit_article_tags_pair`, an index by tag, cascade from the article. `IVersioned` for the reason of RW2 finding 1.
- **Slugs**: the title in lower-case ASCII words joined by hyphens (accents dropped, at most 120 characters; `article` when nothing is left), a hyphen and the last 8 hex characters of the UUIDv7 id (its random part). Every slug has the suffix, so duplicate titles never need a lookup that a concurrent create could race; the unique index `ux_conduit_articles_slug` is the guard. The slug never changes (decision 8; the specification page says it follows the title, the brief wins).
- **Tags**: trimmed, the first of repeated ones kept (ordinal), the order sent; blank, longer than 100 or more than 20 is `tagList: is invalid`. An update with `tagList` replaces the tags by a diff (rows that stay keep their id and get their new position); without `tagList` they stay; `tagList: null` on an update is 422 (the suite asks it); on a create `null` means none. `GET /api/tags` is every tag in use, most used first, no limit.
- **Ownership** (decision 6), all in `ArticleService`, so both surfaces obey it: create needs `Conduit.Articles.Create` and the author is the caller; update needs `Conduit.Articles.Update` and the author (a moderator may not edit another's article; the table gives moderation for deletes only); delete needs `Conduit.Articles.Delete` and the author, or `Conduit.Articles.Moderate` **and** an operation that allows moderation. Only the native `DELETE` allows it (`allowModeration: true`): the brief says the moderator deletes "through the native Delete operation", so a moderator's `DELETE /api/articles/{slug}` of another's article is 403 too. 401 → 404 → 403 → 422 is the order (the article is loaded before ownership is checked).
- **Concurrency** (decision 9): `PUT /api/articles/{slug}` and `DELETE /api/articles/{slug}` run their use case through `ConflictRetry`. The native `PATCH /api/v1/articles/{articleId}` is declared `.RetriesOnConflict()` and runs through `ConflictRetry` too. An update that changes only tags still sets `UpdatedAt`, so the article row (its version) is where two changes meet; a concurrent insert of the same tag (unique violation of the pair index) is turned into `ConcurrencyConflictException` and retried the same way.
- **The 503 of an exhausted retry** on the surface: the kernel throws `EolentUnavailableException` (503 `Eolent.Unavailable`); the error branch of RW1 answers `503 {"errors":{"server":["is busy, try again"]}}` with `Retry-After: 2`. The native PATCH answers the kernel's problem+json 503, which its description lists.
- **Lists**: `GET /api/articles` (public; `tag`, `author`, `favorited`, `offset`, `limit` default 20, cut to 100) and `GET /api/articles/feed` (authenticated; the authors the caller follows, a subquery of `conduit_follows`) are offset-paged with `articlesCount` = all matches, newest first (`CreatedAt`, then id). A bad `offset`/`limit` is 422 on that parameter. An unknown `author` matches nothing. Items have no `body` (nine properties). The native list stays keyset-paged (`cursor`) and its items have no body either.
- **Views**: an article's author is a `Profile` (username, bio, image, following): there is no place for an e-mail address in any article record. Building a page costs three queries (authors, follows of the caller, tags), whatever its size.
- **Times** on the surface are UTC with milliseconds (`2026-11-27T19:43:09.123Z`): the database keeps microseconds, so a create response with .NET's 100 ns would not equal the same article read back (the suite compares `createdAt` across a PUT).
- **Favorites** (RW4): `favorited` is false and `favoritesCount` 0 everywhere; `?favorited=` matches nothing. `POST` and `DELETE /api/articles/{slug}/favorite` require a caller (401), answer 404 for an unknown slug and, for now, the article unchanged.
- **Native API of Article**: list and get (`Conduit.Articles.Read`, every member), create (`.Create`, idempotent), PATCH (`.Update`, no If-Match, retries), DELETE (`.Delete`, If-Match, moderation). Responses carry `slug`, `tagList` and `authorId`, never an address.

### Deviations

- **The native PATCH of Article has no If-Match** (the generator made it with `RequiresIfMatch`). The brief asks for `.RetriesOnConflict()` where the native update is declared, and the kernel documents `RetriesOnConflict` as "not for an operation with `RequiresIfMatch`": the two contracts exclude each other. So the native update is last-write-wins like the surface's PUT. The native DELETE keeps `If-Match` (428 without it), as the module's rule asks for changing endpoints.
- **The generated FluentValidation validators of Article were replaced** by hand-written rules in `ArticleRules` (as for Account in RW1), so the codes the surface maps (`*.Required` → "can't be blank") are known, and one rule set covers both surfaces.
- **A moderator deletes another's article only natively** (see Ownership): a narrower reading of decision 6 than "moderators delete anywhere".

### Tests of this stage

- `ArticleServiceTests` (module, in memory): the author is the caller; tags in order, repeats dropped; 401 without a caller; blank title/description/body are `Required` and store nothing; duplicate titles get distinct slugs; slug shapes; the slug survives a title change; a member and a moderator are 403 on another's update; tag replace / keep / empty; null `tagList` and null title refused; a member is 403 on another's delete on both surfaces; a moderator is 403 on the surface and deletes natively; list filters, totals and paging, limit cut to 100; the feed; the tag list; no e-mail in a view; the lookup.
- `ArticleTests` (host, real database):
  - no `@` and no `email` in a created article, a read (anonymous and signed-in), lists by author and tag, the feed, the tags, the native get and list; the author has exactly the four profile properties;
  - a member's PUT and DELETE of another's article are 403 `{"errors":{"article":["forbidden"]}}`, the native PATCH and DELETE 403 problem+json, and the body in the database is unchanged;
  - a moderator: 403 on the surface DELETE and on the native PATCH, 428 on the native DELETE without If-Match, 204 with it, and the tag rows are gone;
  - 8 concurrent PUTs of one article (3 rounds) all answer 200 and the result is one writer's body **and** tags; 8 concurrent native PATCHes without If-Match all answer 200;
  - the description lists 503 (and no 428) for the native PATCH and 428 for the DELETE, and no `/api/articles` path;
  - an exhausted retry maps to `503 {"errors":{"server":["is busy, try again"]}}`;
  - bad `limit`/`offset` are 422 on the parameter;
  - a member lists articles natively, without bodies; anonymous is 401 there.
- `ProfileTests`' security guard now lists `GET /api/articles`, `GET /api/articles/{slug}` and `GET /api/tags` as public on purpose; every other new route (feed, create, update, delete, favorite) is checked to refuse an anonymous caller.

### Left

- Favorites (RW4): the table, `favorited`/`favoritesCount` as queries, the `favorited` filter, the two endpoints.
- Comments (later stage), the web project.
- As before: the audited read of e-mail by moderators.

## RW4: comments and favorites (2026-11-27)

**State.** `oracle` with no names: all 13 Hurl files of the pinned commit pass (157 requests), including the four of this stage (`comments`, `errors_comments`, `errors_authorization`, `favorites`: 41 requests). `dotnet build` (warnings as errors), `dotnet test` (architecture 6, module 74, host 50) and `--manifests=check` pass. The host tests need the PostgreSQL of `dev/up.sh` (or `REALWORLD_TEST_POSTGRES`), as before. Note that `oracle` stops the application and its PostgreSQL with `dev/down.sh` when it started them, so run `dev/up.sh` again before `dotnet test`.

### How it is built

- **`Comment`** was made with `eolent entity add Comment --module Conduit --plural Comments --field body:string:required:4000` (the command line, not the MCP tool, because of RW3 finding 1). Then by hand: `ArticleId` and `AuthorId` (foreign keys inside the module, cascading), `Number`, the use cases, the native `DELETE`. Migration `CommentsAndFavorites` (`add_migration`).
- **Comment ids on the surface are integers** (the Hurl files assert `isInteger`). A comment keeps its UUIDv7 `Id` (native API, ETag, audit) and gets a `Number` (`bigint`) that the database draws from the sequence `conduit_comment_numbers` at insert (`HasSequence` + `HasDefaultValueSql("nextval(...)")`, read back by EF Core). Unique index `ux_conduit_comments_number`. The surface shows `Number` as `id` and finds a comment by (article, number). A comment of another article is 404 there. The native response carries both `id` and `number`. The SQL default is PostgreSQL's; the application has no other provider.
- **Native API of Comment**: list and get (`Conduit.Comments.Read`), create (`.Create`, idempotent, body `{articleId, body}`, the author is the caller; an unknown article is 422 on `articleId`), DELETE (`.Delete`, If-Match, moderation). **The generated PATCH and the permission `Conduit.Comments.Update` that the generator appended were removed**: the brief's table has no comment update, and a comment is never changed. The generated FluentValidation validators were replaced by `CommentRules` (as for Article in RW3), so a blank body is a `*.Required` item ("can't be blank").
- **Ownership** (decision 6), in `CommentService`, the same rule as articles:
  - create needs `Conduit.Comments.Create`;
  - delete needs `Conduit.Comments.Delete` and the author, or `Conduit.Comments.Moderate` **and** an operation that allows moderation. Only the native `DELETE` allows it, so a moderator's `DELETE /api/articles/{slug}/comments/{id}` of another's comment is 403, and the native delete with `If-Match` is 204.
- **Surface of comments** (`RealWorldCommentEndpoints`):
  - `GET .../comments` is public on purpose (declares nothing). With a token, each author's `following` is the caller's.
  - `POST` and `DELETE` declare `RequireAuthenticatedCaller()`.
  - The list is newest first (the specification gives no order; decision 8 says newest first). It costs two queries for authors and follows, whatever its length.
  - The delete runs through `ConflictRetry`: a concurrent delete of the same comment is a lost race on the versioned row, and the retry then answers 404 `comment: not found`.
- **Which resource a 404 names.** `/api/articles/{slug}/comments/{id}` must answer `article: not found` for an unknown slug and `comment: not found` for an unknown comment, and the path cannot tell the two apart. So `RealWorldErrors.SetResource(context, name)` lets an endpoint name the resource it is working on (in `HttpContext.Items`). The error branch uses that name, or else the one the path gives (RW1). The comment endpoints name `article` while they look up the slug and `comment` afterwards.
- **`Favorite`** (Domain): a join entity written by hand, like `Follow`. No native endpoint and no permission.
  - One row per (tenant, article, account): unique index `ux_conduit_favorites_pair`, an index by account (the `favorited` filter), foreign keys to the article and the account (cascade).
  - `IVersioned` for the reason of RW2 finding 1.
- **Favorite use cases** are in `ArticleService` (`FavoriteAsync`, `UnfavoriteAsync`).
  - They need a caller (401) and no permission. As with follows, the brief's table has none, and a favorite changes only the caller's own relation.
  - Both are idempotent and run through `ConflictRetry` on the surface.
  - A concurrent second insert of the same pair hits the unique index. The use case turns that `UniqueViolationException` into `ConcurrencyConflictException` (as for tags in RW3). The retry then finds the row and answers 200 with one row.
  - A lost concurrent unfavorite is the kernel's conflict on the versioned row, retried the same way.
- **Counts are queries:** `ViewManyAsync` asks for the favorite counts of the page (one grouped query) and the caller's favorites among them (one query). Nothing is stored on the article. `?favorited=<username>` is a subquery of `conduit_favorites`, and an unknown username matches nothing.
- **Deleting an article** takes its tags, comments and favorites through `ON DELETE CASCADE` in the database (EF Core does not load them). The audit therefore records the article's deletion, not one entry per cascaded comment or favorite. See FINDINGS RW4-5.

### Deviations

- **No native update of Comment** (the generator made one); see above. The brief's permission table has no `Conduit.Comments.Update`, so the operation and the permission are gone.
- **A moderator deletes another's comment only natively**, the same narrower reading of decision 6 as for articles in RW3.

### Tests of this stage

- `CommentServiceTests` (module, in memory, replacing the generated ones):
  - the author is the caller and the comment gets a number;
  - a blank body is `Required` and stores nothing;
  - 401 without a caller, and an unknown article is 422 on `articleId`;
  - a member gets 403 on another's comment, with and without moderation;
  - a moderator gets 403 on the surface and deletes natively;
  - the author deletes, and then the number is 404;
  - the list is newest first, with `following` per caller and no address in an author.
- `ArticleServiceTests` (module), new cases:
  - a favorite is one row per pair, and the count and `favorited` are per caller (anonymous too);
  - unfavorite removes only the caller's row and can be repeated;
  - 401 without a caller;
  - the `favorited` filter, also combined with `author`, and an unknown username.
- `CommentAndFavoriteTests` (host, real database):
  - **a member cannot delete another member's comment**: the surface answers 403 `{"errors":{"comment":["forbidden"]}}` and the native DELETE with If-Match answers 403 problem+json; the row stays;
  - **a moderator's native DELETE of another's comment succeeds**: 428 without If-Match, 204 with it. The surface DELETE is 403 for the moderator;
  - **no e-mail address** in a created comment, the list (anonymous, a follower, the author), the native get and the native list. The author has exactly the four profile properties, and `following` is per caller;
  - **deleting an article takes its comments and favorites**: the rows are counted in the database before and after, and the comments of the deleted article are 404 `article: not found`;
  - **concurrent favorites of one article by one account**: 8 parallel POSTs, 3 rounds. All are 200 with `favorited: true` and `favoritesCount: 1`, and one row is left. Then 8 parallel DELETEs, all 200, and no row is left;
  - counts and `favorited` per caller in a read and in the `favorited` list, and 404 `article: not found` for favoriting an unknown slug;
  - the native comment operations: 401 anonymous, a create that is the caller's and whose `number` is the surface's `id`, and no PATCH (405).
- `ProfileTests`' security guard now lists `GET /api/articles/{slug}/comments` as public on purpose. It checks that `POST .../comments`, `DELETE .../comments/{id}` and both favorite endpoints refuse an anonymous caller.

### Left

- As before: the audited read of e-mail by moderators (RW1).
- The web project (later stages).
- Per-row audit entries for comments and favorites removed by an article's cascade (see FINDINGS RW4-5).

## RW5: the native surface and the admin screens (2026-11-27)

**State.** `oracle` (all 13 files): 157 requests pass. The Eolent conformance suite (`dev/conformance.sh`, against the application of `dev/up.sh`): 46 tests, **42 pass, 0 fail, 4 skipped** (the `concurrency` capability and the three `hostSwitch` tests; see below). `dotnet build` (warnings as errors), `dotnet test` (architecture 6, module 74, host 59) and `--manifests=check` pass. In `web/`: `npm run typecheck`, `npm test` (26 tests) and `npm run build` pass, and `docker build` of `web/` succeeds. `dev/up.sh` twice in a row, `dev/down.sh`, then `oracle` (which runs both) work.

### The conformance suite

- **`dev/conformance.sh`** starts nothing. It checks that the host answers on `:8000` and that `dev/up.sh` built it, gets the callers' tokens from the host and runs `node --test "$EOLENT_CONFORMANCE"/tests/*.test.mjs` with `EOLENT_FIXTURES=dev/conformance/fixtures.json`. The tokens go into the process environment only, never into a file or the output.
- **The tokens come from a host mode, `--dev-principals=<tenant B id>`** (`src/RealWorld.Host/DevelopmentPrincipals.cs`). It signs with the host's own issuer (`JwtAccessTokenIssuer`, which got an `Issue(subject, tenant)` overload). It cannot be used in Production, for three reasons:
  - it refuses (exit 2) unless the environment is Development **and** the configured key is the development key (`StartupChecks.DevelopmentSigningKey`);
  - a Production host refuses to start with that key at all, so a token it prints is never valid there;
  - in Production the startup checks stop the process before the mode is even reached.
  - Tests check the refusal for Production, Staging, another key and no key, and that nothing in the database is touched.
- **The callers of the fixtures:**
  - **tenantA**: the bootstrap moderator of the one tenant.
  - **tenantB**: the moderator `conformance-b` of a second tenant `0193a1b2-…-b0b0` (slug `conformance-b`). The helper creates both once, through `TenantService.CreateAsync` (no administrator) and `AccountService.EnsureModeratorAsync`. **Deviation from decision 2 (single tenant), in development databases only:** the suite's schema requires two tenants, and "another tenant's entity looks like a nonexistent one" cannot be checked with one. Tenant B is invisible to the RealWorld surface: no request without a tenant B token reaches it, and only this helper mints such tokens.
  - **tenantALimited**: a token of tenant A whose `sub` names no account. The grant store gives it nothing, which is "a user of tenant A who holds none of the permissions".
  - **host**: a token without `tenant_id`. It holds nothing (403).
  - **No hostSwitch**: RealWorld has no host operators, and nobody holds the tenant-switching permission. Its three tests are skipped. The fixtures are right here, not the application.
- **The resource is `Article`** (`/api/v1/articles`, `createBody` with title, description and body, `updateBody` the title, sort `createdAt`). The suite adds a `name` property to its create bodies; the native create ignores unknown properties.
- **Capabilities: `idempotency`, `localization` (cs), `audit`, but not `concurrency`.** The suite's concurrency test expects 428 for a PATCH without `If-Match`. Decision 9 makes the update last-write-wins with `.RetriesOnConflict()`, and the kernel documents that as excluding `RequiresIfMatch`. The application is right by the brief, so the fixtures leave the capability out. (`Account`, whose PATCH requires If-Match, cannot be the resource: it has no create.)
- **Application changes the suite showed to be needed:**
  - **Moderators read the audit log.** The audit tests read `/api/v1/audit-logs` as tenant A and tenant B, and nobody held `Audit.AuditLogs.Read`. A host decorator `RealWorldGrantStore` adds it to the moderator set, so the module does not name another module's permission. **Deviation:** this is a permission beyond the brief's table, given to the role that already reads accounts and e-mail addresses.
  - **The native article PATCH evaluates an `If-Match` that is sent** (412 `Eolent.PreconditionFailed` when it is stale) and still needs none. Before, a stale `If-Match` was silently overwritten (FINDINGS RW5-6). The generated admin form sends `If-Match`, so its "changed meanwhile" notice now works. The description lists the 412. A host test checks: no header gives 200, a stale header gives 412 and no change, the current one gives 200.
- The suite writes articles into the RealWorld tenant, authored by the bootstrap moderator; they appear in `GET /api/articles` of the development database. The Hurl suite still passes with them.

### The admin screens (`web/`)

- **Made with** `add_web_project` (`eolent web add`). The kit tarballs are vendored in `web/kit/` and referenced as `file:kit/<tarball>`, not by the absolute path of `$EOLENT_KIT`. The template's `Dockerfile` already expects a `kit/` folder, and an absolute path would tie `package.json` to this machine.
- **Screens:** `eolent entity add --ui` refuses an entity that exists (FINDINGS RW5-1). So I generated the same module and entities, with the same fields and `--ui`, in a throwaway application in the scratchpad (`eolent new RealWorld --web`, `module add Conduit --entity Account ... --ui`, `entity add Article ... --ui`, `entity add Comment ... --ui`) and copied `web/src/modules/conduit/*` and `web/src/modules/index.ts`. `sync_web_client` then typed them against the real host, and the type checker showed where the generated screens assumed operations the native API does not have. The edits:
  - **Account:** no create form, button or "+ Create" entry. Accounts come from registration only, and `Conduit.Accounts.Create` does not exist.
  - **Article:** no body column, because a native list item has no body.
  - **Comment:** the detail is read-only, because there is no comment update. The create form asks for `articleId`, and the list shows the number.
- **Remove action** (`web/src/modules/conduit/remove.tsx`): a button in each row of the article and comment lists, with a `ConfirmDialog`. It sends the native `DELETE` with `If-Match` from the row's version. It is gated by `Conduit.Articles.Moderate` / `Conduit.Comments.Moderate` only, both on the cell and on the button. A member, who holds `Delete`, sees none, not even on its own rows. The backend checks again: a moderator's native delete is the only moderated delete.
- **Sign-in:** `web/src/session.ts` is an `AuthSession` over `POST /api/users/login`, plus `login(email, password)`. `signIn` and `completeSignIn` do nothing, because there is no redirect. The sign-in page of `App.tsx` is a form that calls `login`. Details:
  - The token is kept in `sessionStorage`, as the kit's OIDC session keeps its tokens; the password is never stored.
  - The session does not renew. When the token expires (a day), `hasEnded` shows "Your session has ended", and a 401 of the host invalidates it.
  - `oidc-client-ts`, the `VITE_*` settings, the `/callback` handling, the Dockerfile's build arguments and the identity provider in the Caddyfile's CSP are gone. The CSP is `connect-src 'self'`.
  - The development server proxies to `:8000`, the port of `dev/up.sh`.
- **What a person sees** is the kit's own gating, from `GET /api/v1/me/access` (route and menu permissions of the generated registration): a member sees Articles and Comments, and a moderator also Accounts.
- **Deploy kit:** the `web` profile is on in `deploy/.env.example`, and `compose.yaml` builds `web/` without identity-provider arguments. The image build was checked; the compose stack was not run.
- **No package was added.** `oidc-client-ts` was removed, and the rest is the template's list. The application ships no licence list (none was found), so there was no row to add.

### Tests of this stage

- `web/src/modules/conduit/moderation.test.tsx`:
  - a member sees no remove button on its own article (the list and the detail) or its own comment;
  - a moderator sees exactly one remove button per article and per comment row, whoever wrote it, and the remove sends `DELETE` with the row's `If-Match`;
  - `Delete` without `Moderate` shows none, and `Moderate` shows one;
  - a member has no Account route or menu entry but has the Article and Comment ones; a moderator has the Account screen; a caller without permissions has nothing.
  - A mutation check (gating on `Delete`) made two of these fail.
- `web/src/session.test.ts`: the login request and the stored user (no password stored), a refused login, expiry as an ended session, sign-out not counted as ended, and `invalidate`.
- The generated tests were kept where they still describe the screens. Changed: account create tests removed, the comment create fills in `articleId`, the comment update test became "read-only".
- `NativeSurfaceTests` (host, real database):
  - the description lists the native operations of Account, Article and Comment and no `/api/*` path;
  - the If-Match behaviour of the article PATCH;
  - moderators read the audit log and members do not (members hold no `Moderate` and no `Accounts` permission);
  - the dev helper's refusals; in Development it creates tenant B and its moderator once (run twice).

### Left

- The RealWorld site (Vite, TanStack, the shared stylesheet) and the Playwright suite: later stages.
- No set-moderator action in the Account screen (the native operation exists; the stage did not ask for it).
- As before: the audited read of e-mail by moderators, and per-row audit entries for cascaded deletes.

## RW6: the public site, first half (2026-11-27)

**State.**
- `e2e` with no names (the six files of the stage, run as the harness runs them: `dev/up.sh`, `dev/site-up.sh` for `https://api.realworld.show/api`, `dev/seed.sh`): **81 passed, 0 failed**.
- `oracle` (all 13 Hurl files): 157 requests pass.
- `dotnet build` (warnings as errors), `dotnet test` (architecture 6, module 74, host 61) and `--manifests=check` pass.
- Conformance suite: 46 tests, 42 pass, 0 fail, 4 skipped (as in RW5).
- `web/`: typecheck, 26 tests, build pass.
- `site/`: `npm run typecheck`, `npm test` (53 tests) and `npm run build` pass.

### Deviation: the whole site, not half of it

The stage asks for the layout, auth, home, pagination, routes and error behaviour, and allows placeholders for the article, editor, profile, settings, comments, favorites and follow. But the stage's own e2e files reach those pages:
- `navigation` creates articles in the editor, favorites from the feed, and counts the profile's tabs;
- `error-handling` posts and deletes comments, updates settings and articles, follows and favorites (against mocks).

So every page exists and works. The next stage's files (`articles`, `comments`, `social`, `settings`, `xss-security`, `null-fields`) have not been run.

### How it is built

- **Scaffolding by hand.** Nothing in Eolent makes a frontend that is not the kit's web project (FINDINGS RW6-1). `site/` copies the web project's `tsconfig.json` and tool versions; Tailwind, `@eolent/ui` and `@eolent/shell` are not in it.
- **Kit packages:** `@eolent/core` and `@eolent/api-client` are tarballs vendored in `site/kit/`, as in `web/` (RW5).
- **New packages:** `@tanstack/react-router` and `@tanstack/react-query` (MIT). The application had no licence list, so `site/THIRD-PARTY.md` is one: every package the site ships, with its licence.
- **The typed client.** `site/openapi/openapi.yml` is a copy of the pinned `specs/api/openapi.yml`; `npm run api:generate` (openapi-typescript, as in `web/`) writes `src/generated/schema.d.ts`; `createClientFor<paths, …>` is typed by it, so a wrong path or body is a compile error.
- **The error lines.** `parseError` reads any `{"errors": {...}}` body into the problem the client throws (as `fieldErrors`, see FINDINGS RW6-3). `errorMessages` turns it into lines:
  - a field and its message ("email is invalid"), or the message alone for the key `message` (the mocks of the suite use it);
  - a sentence for a failure without field errors;
  - "Unable to connect to the server…" when `fetch` itself failed (anything that is not the client's `ApiError`).
- **Text is never HTML:**
  - article bodies go through `src/markdown.tsx`, a small renderer that builds React elements (no `dangerouslySetInnerHTML` anywhere);
  - a link is kept only for http(s), mailto, `#…` and site paths;
  - an avatar `src` only for http(s), else the default avatar.
- **The session** (`src/session.ts`) is the kit's `AuthSession` (carried by `@eolent/core/react`'s `AuthProvider`). It adds the four states of the selectors contract. At start it reads `GET /api/user` with the stored token, which goes as `Token <jwt>`; every later call goes through the kit's client as `Bearer`. The answer decides the state:
  - a user: authenticated, and the fresh token of the answer replaces the stored one;
  - a 4xx: the token is dropped, unauthenticated;
  - a 5xx, a network failure, or an answer that is not a user (empty or malformed 200): **unavailable**. The token is kept and the navbar says "Connecting… Retry". The site browses anonymously and tries again every 15 s.
- **When the token is sent.** The client sends it only while the state is `authenticated`. Lists wait while the state is `loading`, so a bad stored token never turns a public read into a 401.
- **A 401 on a change** (settings, comment, editor) shows the error and keeps the form; it does not sign the person out.
- **Routes:** `src/router.tsx` defines them in code with TanStack Router (no file-based plugin):
  - every route of the selectors contract, and a not-found page inside the layout for anything else;
  - `?feed=following` and `?page=N` are validated search parameters (anything else is dropped);
  - pagination links keep `feed` and set `page` (no `page` for page 1);
  - `/?feed=following` and the protected pages (`/editor`, `/editor/:slug`, `/settings`) send a visitor to `/login`.
- **Lists** have 10 articles a page (offset and limit). The page links are a window (first, last, current ±2) once there are more than 7 pages. The feed toggle's active tab is computed from the route, not by TanStack's automatic `active` class: every `Link` whose class is computed passes `activeProps={{}}`.
- **The profile banner** is a `.user-info` only around a loaded profile. On a failure the suite expects exactly one element for `.profile-page, .user-info`.
- **Fonts and icons** come from the CDNs that the specification's `<head>` names: Ionicons 2.0.1 from cdnjs, the fonts from Google Fonts. The stylesheet and the avatar are served from `site/public/`.
- **Serving:** `dev/site-up.sh` builds into `.dev/site-dist` and serves it with `vite preview`, which answers `index.html` for any path, so deep links and refreshes work.
  - The API address comes from `SITE_API_URL` (`VITE_API_URL` at build time; default `http://localhost:8000/api`).
  - It is idempotent: a hash of the sources, the lock file and the address decides whether to rebuild and restart.
  - A build by hand (`npm run build`) goes to `site/dist/`, which the served site never uses.
  - pid and logs are under `.dev/`.
- **CORS** (`src/RealWorld.Host/SiteCors.cs`): a default policy for the origins in `Site:Origins` (`appsettings.Development.json`: `http://localhost:3000`). It allows the methods GET, POST, PUT and DELETE and the headers Authorization, Content-Type, Accept and Accept-Language.
  - It is registered only when the environment is Development; elsewhere the setting is ignored and no response carries a CORS header.
  - `UseCors()` sits right after `UseRouting()`, so a preflight is answered before authentication and the error branch, and a 401 still carries the header the browser needs to read it.
- **`dev/seed.sh`** makes the fixtures through the public API, with curl and jq:
  - `johndoe` (`johndoe@example.com`, a development password, `SEED_PASSWORD` overrides it);
  - two tagged articles and one comment on the older one, each made only while missing.
  - The development database already had a `johndoe` with an unknown password. In that case the seed signs in as the bootstrap moderator (the development credentials) and sets johndoe's e-mail and password with the native `PATCH /api/v1/accounts/{id}` (If-Match). That is still the API, not the database.

### Tests of this stage

- `site/` (vitest, 53):
  - **`session.test.ts`** checks the session:
    - each answer of `GET /user` gives its state; the token is dropped on 400, 401, 403 and 404, and kept on 500, 503, a network failure, malformed JSON, an empty 200 and a non-user 200;
    - the stored token goes as `Token`; the client sends none while the user is unconfirmed;
    - the login stores the token and never the password; a refused login changes nothing;
    - a login during the start wins; sign-out; the debug interface.
  - **`api.test.ts`** checks `parseError` (what it reads and what it declines), the error lines, "Unable to connect" for a network failure, and the token header.
  - **`markdown.test.tsx`**: `<script>` and `<img onerror>` stay text; `javascript:`, `data:` and `//` links are refused; the renderer does not loop on odd input.
  - **`format.test.ts`**: avatars, page windows, page parsing, list offsets, the routes' search, editor tags, dates.
  - **`app.test.tsx`** renders the whole app on a memory history:
    - the navbar links for a visitor and a user;
    - "Connecting" with the token kept and the feed still loading;
    - the not-found page;
    - the list renders its text as text, keeps tag order and paginates (offset 10 on page 2);
    - the feed and the protected pages send a visitor (or a refused token) to `/login`;
    - the sign-in page lists the API's errors.
- `SiteCorsTests` (host, real database):
  - a Production host sends no CORS header, even with `Site:Origins` set;
  - a Development host answers the preflight for `http://localhost:3000` (204, Authorization and Content-Type allowed) and puts the header on a 401 with the RealWorld body;
  - another origin gets nothing.

### Left

- The next stage's pages are built but unchecked against their e2e files.
- The site is not in `deploy/` (no image, no proxy route). A deployment would serve it from the same origin as `/api` and needs no CORS.
- As before: the audited read of e-mail by moderators, and per-row audit entries for cascaded deletes.

## RW7: the public site, second half (2026-11-27)

RW6 had already built every page (see its "Deviation: the whole site"), so this stage was a run of the six new Playwright files and three fixes. First run: 56 of 59 passed.

### What changed

- **The profile's bio is always a paragraph.** A null or empty bio is now an empty `<p>` in `.user-info`, not a missing one. `null-fields` reads `.user-info p` and expects `""`; the specification's template has the `<p>` too.
- **The comment hint's sign-in links come back to the article.** A visitor on an article sees "Sign in or sign up to add comments". The links are now `/login?redirect=/article/<slug>` and `/register?redirect=…`, and the auth pages go back there after success.
  - Why: `comments` asserts `a[href="/login"]` is visible with a strict locator, so an anonymous article page may hold only one link to the bare `/login`, the navbar's. The way back is a small gain for the reader as well.
  - `authSearch` in `src/router.tsx` takes only a path of this site as `redirect`: one leading slash, not `//` or `/\`, no control characters. Anything else is dropped and the page goes to `/` as before, so the parameter is no open redirect.
  - The protected pages still send a visitor to the bare `/login` (the suites check that URL).
- **`window.__conduit_debug__`, favorites, follows, the editor, settings and comments** were already as the selectors contract names them; no change.

### Tests of this stage

- `site/src/pages.test.tsx` (vitest, 7) renders the whole app:
  - the article body's `<script>` and `<img onerror>` stay text, and the tags keep their order;
  - a visitor gets exactly one bare `/login` link (the navbar's), the hint with the way back, no comment form and no delete;
  - the author gets Edit and Delete and no Favorite; another reader gets Follow, Favorite and the comment form, and only the own comment's delete;
  - a comment's markup is text;
  - a null bio is an empty `.user-info p`, with the default avatar, and no `null` or `@` on the profile;
  - `authSearch` refuses `//…`, `/\…`, schemes and control characters; signing in from `?redirect=/article/a-1` lands there.
- The site now has 60 vitest tests. The host, module and architecture tests are unchanged (61, 74, 6) and pass.

### Results

- `e2e` with all 12 files: 140 passed.
- `oracle`, 13 files: all pass.
- `dotnet build`, `dotnet test` and `--manifests=check` pass. In `site/`, the typecheck, tests and build pass. In `web/`, the typecheck and its 26 tests pass after an `npm ci`; the copy of this stage had no `node_modules`.

### Left

- As in RW6: the site is not in `deploy/`; the audited read of e-mail by moderators; per-row audit entries for cascaded deletes.

## RW8: the stack in Compose, and the README (2026-11-27)

### How it is built

- **One public image for two frontends.** `deploy/public/` holds a Dockerfile and a Caddyfile. The Dockerfile builds `site/` (with `VITE_API_URL=/api`) and `web/`, and puts both into one Caddy image.
  - The Caddyfile has two site blocks. `SITE_ADDRESS` serves the Conduit site and `ADMIN_ADDRESS` (default `:8081`) serves the admin.
  - Both proxy `/api/*` and `/openapi/*` to the host and answer 404 for `/health`.
  - So one address serves the site and `/api`: same origin, no CORS (`Site:Origins` stays Development only).
  - The compose service keeps the name `caddy` and the profile `web`, so the template's `restore.sh` (which stops `host caddy`) still works.
  - `web/Dockerfile` and `web/Caddyfile` are kept as the admin-only image, and their header says the stack does not use them.
  - Why: the template's `deploy/` has one public slot (the web project). A path prefix for the admin (`/admin/`) would need a base path in the kit's shell and router. A second address needs nothing in either frontend.
- **The site's CSP** allows what `index.html` loads as the frontend specification does: the Ionicons stylesheet from cdnjs, and the fonts from Google Fonts. It allows images from anywhere (`img-src * data:`), because avatars and article images are URLs that people give. Scripts and `connect-src` are `'self'` only.
- **Migrations at start** come from the template's `migrate` service (the host image with `--migrate`). The host waits for it with `service_completed_successfully`, and Caddy waits for the host's health check.
- **The Eolent packages in the image.** They are not on nuget.org, and the template's answer (a `.nuget-feed` folder plus a `nuget.config` inside the solution) would change every developer's restore. Instead:
  - The host `Dockerfile` has an empty stage `nuget-feed` (`FROM scratch`). It restores with `--source /nuget-feed --source https://api.nuget.org/v3/index.json`.
  - Compose replaces that stage with the named build context `NUGET_FEED` (default `deploy/nuget-feed/`, whose `*.nupkg` files are gitignored).
  - `deploy/check.sh` fills a throwaway folder from `~/.nuget/packages/eolent.*`. The lock-file mode is unchanged.
- **Secrets.** Compose stops at configuration time (`${VAR:?}`) when any of these is missing:
  - `POSTGRES_PASSWORD`, `CONDUIT_SIGNING_KEY`, `CONDUIT_MODERATOR_EMAIL`, `CONDUIT_MODERATOR_PASSWORD`, and `SITE_ADDRESS`.
  - The Production host's `StartupChecks` adds its own checks on the key and the password, as before.
  - `.env.example` has every secret empty.
- **`deploy/check.sh`:**
  - **Project and secrets.** It uses the project `realworld-check`, with `--env-file deploy/.check/check.env`: `.env.example` with throwaway values from `openssl rand`. The folder is mode 700 and is removed at the end.
  - **Ports.** 127.0.0.1:18080 (site and API), 18081 (admin) and 18443.
  - **Steps:**
    1. `config -q`, and a refused `config` for each missing secret;
    2. `down -v`, then `up -d --build --wait`;
    3. probes of the site, a deep link, both APIs, the admin, the hidden `/health`, and the host's `/health/ready`;
    4. `HOST=http://127.0.0.1:18080 oracle --running`, or `hurl` with `HURL_DIR` when there is no harness.
  - **Cleanup.** A trap on EXIT prints the last logs on failure and runs `down -v --remove-orphans`.
  - **Images.** The images tagged `check` are kept as a build cache.
- **Caddy's health check** calls `127.0.0.1:2019`, not `localhost`. busybox `wget` tried `::1` first, where the admin endpoint does not listen, so the template's check stayed unhealthy and `up --wait` failed (FINDINGS RW8 2).
- **`NOTICE`** (root) carries the MIT notice of the two RealWorld assets. The built site ships a copy as `site/public/NOTICE.txt`, next to them. The pinned commit was given without its `LICENSE` file, so the notice names the project and its authors and does not quote a copyright line it cannot show.
- **`README.md`** replaces the template's. `DEPLOYMENT.md` and `AGENTS.md` (the paragraph about this application) are adapted: no identity provider, the moderator bootstrap, the two addresses, and the package folder.

### Tests of this stage

- `deploy/check.sh`: PASS, with all 13 Hurl files green through Caddy against the Production host. It also passed while `dev/up.sh` was running, followed by `oracle --running` against the development host (13 green).
- A forced failure (`CHECK_START_TIMEOUT=1`) exits 1 and leaves no container, volume or `deploy/.check/`.
- `dotnet build`, `dotnet test` (6, 74, 61), `--manifests=check`, and the site's typecheck and 60 tests pass. `oracle` (13 files) is green.

### Left

- The template's backup scripts have not run against this stack.
- The admin on a second port is plain http unless `ADMIN_ADDRESS` is a domain.
- As before: the audited read of e-mail by moderators, and per-row audit entries for cascaded deletes.
