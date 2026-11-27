using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Identifiers;
using Eolent.Kernel.Persistence;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Contracts;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Tests;

/// <summary>The use cases of the Account, with the store replaced by a list in memory: the rules are tested without a database (the brief's decisions 4, 6 and 7).</summary>
public sealed class AccountServiceTests
{
    private static readonly Guid Tenant = Guid.Parse("0193a1b2-0000-7000-8000-00000000c0de");

    internal sealed class MemoryStore : IAccountStore
    {
        public List<Account> Rows { get; } = [];

        public Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Rows.SingleOrDefault(r => r.Id == id));

        public Task<IReadOnlyList<Account>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Account>>([.. Rows.Where(r => ids.Contains(r.Id))]);

        public Task<IReadOnlyList<Account>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Account>>([.. Rows.Where(r => r.Username.Contains(text, StringComparison.Ordinal)).Take(limit)]);

        public Task<AccountPage> ListAsync(int limit, AccountPosition? after, CancellationToken cancellationToken)
            => Task.FromResult(new AccountPage([.. Rows.OrderByDescending(static r => r.CreatedAt).Take(limit)], Rows.Count > limit));

        public Task<int> CountAsync(CancellationToken cancellationToken) => Task.FromResult(Rows.Count);

        public Task<Account?> FindByEmailAsync(string email, CancellationToken cancellationToken) => Task.FromResult(Rows.SingleOrDefault(r => r.Email == email));

        public Task<Account?> FindByUsernameAsync(string username, CancellationToken cancellationToken) => Task.FromResult(Rows.SingleOrDefault(r => r.Username == username));

        public Task<bool> UsernameTakenAsync(string username, Guid? except, CancellationToken cancellationToken) => Task.FromResult(Rows.Any(r => r.Username == username && r.Id != except));

        public Task<bool> EmailTakenAsync(string email, Guid? except, CancellationToken cancellationToken) => Task.FromResult(Rows.Any(r => r.Email == email && r.Id != except));

        public Task<int> CountModeratorsAsync(CancellationToken cancellationToken) => Task.FromResult(Rows.Count(static r => r.IsModerator));

        public Task<bool?> IsModeratorAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Rows.SingleOrDefault(r => r.Id == id)?.IsModerator);

        public Task<bool> ModeratorExistsAsync(string username, string email, CancellationToken cancellationToken)
            => Task.FromResult(Rows.Any(r => r.IsModerator && r.Username == username && r.Email == email));

        public void Add(Account entity)
        {
            entity.TenantId = Tenant;
            Rows.Add(entity);
        }
    }

    private sealed class CountingUnit : IUnitOfWork
    {
        public int Commits { get; private set; }

        public int Serializable { get; private set; }

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            Commits++;
            return Task.CompletedTask;
        }

        public Task<T> ExecuteSerializableAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
        {
            Serializable++;
            return work(cancellationToken);
        }
    }

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.CreateVersion7();
    }

    // The permission checker over the module's own grant store, as the kernel uses it: the test proves that the store's sets decide.
    internal sealed class GrantChecker(IGrantStore grants) : IPermissionChecker
    {
        public async Task<IReadOnlySet<string>> GetEffectivePermissionsAsync(Caller caller, CancellationToken cancellationToken)
            => (await grants.GetGrantsAsync(caller.Id, caller.TenantId, cancellationToken)).Permissions;

        public async Task<bool> HasAsync(Caller caller, string permission, CancellationToken cancellationToken)
            => (await GetEffectivePermissionsAsync(caller, cancellationToken)).Contains(permission);

        public async Task RequireAsync(Caller caller, string permission, CancellationToken cancellationToken)
        {
            if (!await HasAsync(caller, permission, cancellationToken))
            {
                throw EolentException.Forbidden();
            }
        }
    }

    private static Registration Valid(string name = "jake") => new(name, name + "@example.com", "password123");

    private static (AccountService Service, MemoryStore Store, CountingUnit Unit) Create()
    {
        var store = new MemoryStore();
        var unit = new CountingUnit();
        return (new AccountService(store, unit, new Ids(), TimeProvider.System, new AmbientCaller(), new GrantChecker(new ConduitGrantStore(store))), store, unit);
    }

    private static IDisposable As(Account account) => AmbientCaller.Use(new Caller(PrincipalKind.User, account.Id, Tenant, null));

    [Fact]
    public async Task Registration_stores_a_member_with_a_hash_of_the_password_and_commits_once()
    {
        var (service, store, unit) = Create();
        var created = await service.RegisterAsync(Valid() with { Email = " Jake@Example.COM " }, CancellationToken.None);
        var row = Assert.Single(store.Rows);
        Assert.Equal(created.Id, row.Id);
        Assert.False(row.IsModerator);
        Assert.Equal("jake@example.com", row.Email);
        Assert.DoesNotContain("password123", row.PasswordHash, StringComparison.Ordinal);
        Assert.StartsWith("pbkdf2-sha512$", row.PasswordHash, StringComparison.Ordinal);
        Assert.True(PasswordHasher.Verify("password123", row.PasswordHash));
        Assert.Equal(1, unit.Commits);
    }

    [Theory]
    [InlineData("", "a@b.cd", "password123", "/username", "Eolent.Validation.Required")]
    [InlineData("   ", "a@b.cd", "password123", "/username", "Eolent.Validation.Required")]
    [InlineData("jake", "", "password123", "/email", "Eolent.Validation.Required")]
    [InlineData("jake", "not-an-email", "password123", "/email", "Eolent.Validation.Invalid")]
    [InlineData("jake", "jake@", "password123", "/email", "Eolent.Validation.Invalid")]
    [InlineData("jake", "a@b.cd", "", "/password", "Eolent.Validation.Required")]
    [InlineData("jake", "a@b.cd", "short7c", "/password", "Eolent.Validation.Invalid")]
    public async Task A_registration_that_breaks_a_rule_is_refused_with_the_field_and_nothing_is_stored(string username, string email, string password, string path, string code)
    {
        var (service, store, unit) = Create();
        var error = await Assert.ThrowsAsync<EolentValidationException>(() => service.RegisterAsync(new Registration(username, email, password), CancellationToken.None));
        var item = Assert.Single(error.Items);
        Assert.Equal(path, item.BodyPath);
        Assert.Equal(code, item.Code);
        Assert.Empty(store.Rows);
        Assert.Equal(0, unit.Commits);
    }

    [Fact]
    public async Task A_taken_username_or_address_is_a_conflict_that_names_it()
    {
        var (service, _, _) = Create();
        await service.RegisterAsync(Valid(), CancellationToken.None);
        var username = await Assert.ThrowsAsync<EolentException>(() => service.RegisterAsync(Valid() with { Email = "other@example.com" }, CancellationToken.None));
        Assert.Equal((AccountService.UsernameTaken, 409), (username.Code, username.Status));
        var email = await Assert.ThrowsAsync<EolentException>(() => service.RegisterAsync(Valid("other") with { Email = "JAKE@example.com" }, CancellationToken.None));
        Assert.Equal((AccountService.EmailTaken, 409), (email.Code, email.Status));
    }

    [Fact]
    public async Task Sign_in_finds_the_account_by_address_and_password_and_nothing_else()
    {
        var (service, _, _) = Create();
        var created = await service.RegisterAsync(Valid(), CancellationToken.None);
        Assert.Equal(created.Id, (await service.AuthenticateAsync(new Credentials("JAKE@example.com", "password123"), CancellationToken.None))?.Id);
        Assert.Null(await service.AuthenticateAsync(new Credentials("jake@example.com", "wrongpassword"), CancellationToken.None));
        Assert.Null(await service.AuthenticateAsync(new Credentials("nobody@example.com", "password123"), CancellationToken.None));
        await Assert.ThrowsAsync<EolentValidationException>(() => service.AuthenticateAsync(new Credentials("", "password123"), CancellationToken.None));
        await Assert.ThrowsAsync<EolentValidationException>(() => service.AuthenticateAsync(new Credentials("jake@example.com", ""), CancellationToken.None));
    }

    [Fact]
    public async Task An_account_changes_itself_empty_bio_and_image_are_null_and_a_new_password_is_hashed()
    {
        var (service, _, _) = Create();
        var jake = await service.RegisterAsync(Valid(), CancellationToken.None);
        var oldHash = jake.PasswordHash;
        using (As(jake))
        {
            await service.UpdateAsync(jake, new UpdateAccount { Bio = "I work at statefarm", Image = "https://example.com/a.jpg" }, CancellationToken.None);
            Assert.Equal("I work at statefarm", jake.Bio);
            await service.UpdateAsync(jake, new UpdateAccount { Bio = "", Image = "" }, CancellationToken.None);
            Assert.Null(jake.Bio);
            Assert.Null(jake.Image);
            await service.UpdateAsync(jake, new UpdateAccount { Password = "bonjour1" }, CancellationToken.None);
        }

        Assert.NotEqual(oldHash, jake.PasswordHash);
        Assert.True(PasswordHasher.Verify("bonjour1", jake.PasswordHash));
        Assert.False(jake.IsModerator);
    }

    [Theory]
    [InlineData("username")]
    [InlineData("email")]
    [InlineData("password")]
    public async Task A_required_field_cannot_be_cleared(string field)
    {
        var (service, _, _) = Create();
        var jake = await service.RegisterAsync(Valid(), CancellationToken.None);
        using (As(jake))
        {
            var error = await Assert.ThrowsAsync<EolentValidationException>(() => service.UpdateAsync(jake, new UpdateAccount { Cleared = new HashSet<string> { field } }, CancellationToken.None));
            Assert.Equal("/" + field, Assert.Single(error.Items).BodyPath);
        }
    }

    [Fact]
    public void The_change_and_the_registration_have_no_moderator_flag_so_no_client_can_send_one()
    {
        Assert.DoesNotContain(typeof(UpdateAccount).GetProperties(), static p => p.Name.Contains("Moderator", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(Registration).GetProperties(), static p => p.Name.Contains("Moderator", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_member_cannot_change_another_account_and_a_moderator_can()
    {
        var (service, _, _) = Create();
        var jake = await service.RegisterAsync(Valid(), CancellationToken.None);
        var anna = await service.RegisterAsync(Valid("anna"), CancellationToken.None);
        using (As(jake))
        {
            await Assert.ThrowsAsync<EolentException>(() => service.UpdateAsync(anna, new UpdateAccount { Bio = "hacked" }, CancellationToken.None));
        }

        Assert.Null(anna.Bio);
        jake.IsModerator = true;
        using (As(jake))
        {
            await service.UpdateAsync(anna, new UpdateAccount { Bio = "moderated" }, CancellationToken.None);
        }

        Assert.Equal("moderated", anna.Bio);
        Assert.False(anna.IsModerator);
    }

    [Fact]
    public async Task A_member_cannot_set_the_moderator_flag()
    {
        var (service, _, _) = Create();
        var jake = await service.RegisterAsync(Valid(), CancellationToken.None);
        using (As(jake))
        {
            var error = await Assert.ThrowsAsync<EolentException>(() => service.SetModeratorAsync(jake.Id, true, CancellationToken.None));
            Assert.Equal(403, error.Status);
        }

        Assert.False(jake.IsModerator);
    }

    [Fact]
    public async Task A_moderator_promotes_and_demotes_in_a_serialisable_transaction_but_never_the_last_moderator()
    {
        var (service, _, unit) = Create();
        Assert.Equal(BootstrapOutcome.Created, await service.EnsureModeratorAsync("moderator", "moderator@example.com", "a long password", CancellationToken.None));
        var moderator = Assert.Single((await service.ListAsync(10, null, CancellationToken.None)).Items);
        var jake = await service.RegisterAsync(Valid(), CancellationToken.None);
        using (As(moderator))
        {
            await service.SetModeratorAsync(jake.Id, true, CancellationToken.None);
            Assert.True(jake.IsModerator);
            await service.SetModeratorAsync(jake.Id, false, CancellationToken.None);
            Assert.False(jake.IsModerator);
            var last = await Assert.ThrowsAsync<EolentException>(() => service.SetModeratorAsync(moderator.Id, false, CancellationToken.None));
            Assert.Equal((AccountService.LastModerator, 409), (last.Code, last.Status));
        }

        Assert.True(moderator.IsModerator);
        Assert.Equal(3, unit.Serializable);
    }

    [Fact]
    public async Task The_bootstrap_creates_one_moderator_once()
    {
        var (service, store, _) = Create();
        Assert.Equal(BootstrapOutcome.Created, await service.EnsureModeratorAsync("moderator", "Moderator@Example.com", "a long password", CancellationToken.None));
        Assert.Equal(BootstrapOutcome.Existed, await service.EnsureModeratorAsync("moderator", "moderator@example.com", "a long password", CancellationToken.None));
        Assert.Equal(BootstrapOutcome.Existed, await service.EnsureModeratorAsync("someone-else", "else@example.com", "a long password", CancellationToken.None));
        var row = Assert.Single(store.Rows);
        Assert.True(row.IsModerator);
        Assert.True(PasswordHasher.Verify("a long password", row.PasswordHash));
    }

    [Fact]
    public async Task The_grant_store_gives_every_account_the_member_set_a_moderator_also_the_moderator_set_and_nobody_else_anything()
    {
        var (service, store, _) = Create();
        var jake = await service.RegisterAsync(Valid(), CancellationToken.None);
        var grants = new ConduitGrantStore(store);
        var member = await grants.GetGrantsAsync(jake.Id, Tenant, CancellationToken.None);
        Assert.Equal(ConduitPermissions.Member.Order(), member.Permissions.Order());
        Assert.DoesNotContain(member.Permissions, static p => p.StartsWith("Conduit.Accounts.", StringComparison.Ordinal));
        Assert.False(member.IsTenantAdministrator);

        jake.IsModerator = true;
        var moderator = await grants.GetGrantsAsync(jake.Id, Tenant, CancellationToken.None);
        Assert.True(moderator.Permissions.IsSupersetOf(ConduitPermissions.Member));
        Assert.Contains(ConduitPermissions.AccountsRead, moderator.Permissions);
        Assert.Contains(ConduitPermissions.AccountsSetModerator, moderator.Permissions);
        Assert.Contains(ConduitPermissions.ArticlesModerate, moderator.Permissions);

        Assert.Empty((await grants.GetGrantsAsync(Guid.NewGuid(), Tenant, CancellationToken.None)).Permissions);
        Assert.Empty((await grants.GetGrantsAsync(jake.Id, null, CancellationToken.None)).Permissions);
    }

    [Fact]
    public void A_password_hash_is_salted_and_only_its_password_verifies_it()
    {
        var first = PasswordHasher.Hash("password123");
        var second = PasswordHasher.Hash("password123");
        Assert.NotEqual(first, second);
        Assert.True(PasswordHasher.Verify("password123", first));
        Assert.False(PasswordHasher.Verify("password124", first));
        Assert.False(PasswordHasher.Verify("password123", null));
        Assert.False(PasswordHasher.Verify("password123", "plain"));
    }

    [Fact]
    public async Task The_lookup_for_other_modules_finds_by_id_and_refuses_an_unbounded_request()
    {
        var (service, _, _) = Create();
        var first = await service.RegisterAsync(Valid(), CancellationToken.None);
        Assert.Equal(first.Id, (await service.GetAsync(first.Id, CancellationToken.None))?.Id);
        Assert.Null(await service.GetAsync(Guid.NewGuid(), CancellationToken.None));
        var tooMany = Enumerable.Range(0, IAccountLookup.MaxItems + 1).Select(static _ => Guid.NewGuid()).ToList();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.GetManyAsync(tooMany, CancellationToken.None));
    }
}
