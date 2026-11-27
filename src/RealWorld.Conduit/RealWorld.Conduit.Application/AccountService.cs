using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Identifiers;
using Eolent.Kernel.Persistence;
using RealWorld.Conduit.Contracts;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>What the moderator bootstrap did.</summary>
public enum BootstrapOutcome
{
    /// <summary>A moderator existed already: nothing was done.</summary>
    Existed,

    /// <summary>The configured moderator was created.</summary>
    Created,
}

/// <summary>
/// The use cases of Account, for both surfaces (the native API under <c>/api/v1</c> and the RealWorld API under <c>/api</c>): every rule lives here once. A use case validates, checks who may do it, changes the entity and
/// commits through the unit of work; the Api layer only translates HTTP.
/// </summary>
public sealed class AccountService : IAccountLookup
{
    /// <summary>The error of a username that another account has (409).</summary>
    public const string UsernameTaken = "Conduit.Accounts.UsernameTaken";

    /// <summary>The error of an e-mail address that another account has (409).</summary>
    public const string EmailTaken = "Conduit.Accounts.EmailTaken";

    /// <summary>The error of demoting the last moderator (409).</summary>
    public const string LastModerator = "Conduit.Accounts.LastModerator";

    private readonly IAccountStore _store;
    private readonly IUnitOfWork _unit;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _time;
    private readonly ICallerAccessor _caller;
    private readonly IPermissionChecker _permissions;

    /// <summary>Creates the service.</summary>
    public AccountService(IAccountStore store, IUnitOfWork unit, IIdGenerator ids, TimeProvider time, ICallerAccessor caller, IPermissionChecker permissions)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(permissions);
        _store = store;
        _unit = unit;
        _ids = ids;
        _time = time;
        _caller = caller;
        _permissions = permissions;
    }

    /// <summary>Registers an account: the only way one is made. It is a member, never a moderator.</summary>
    public async Task<Account> RegisterAsync(Registration request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var items = new List<ValidationItem>();
        AccountRules.CheckRequired(items, "username", request.Username, AccountRules.UsernameLength);
        AccountRules.CheckRequired(items, "email", request.Email, AccountRules.EmailLength, AccountRules.IsEmail);
        AccountRules.CheckPassword(items, request.Password);
        AccountRules.ThrowIfAny(items);

        var username = request.Username!.Trim();
        var email = AccountRules.NormalizeEmail(request.Email!);
        await CheckFreeAsync(username, email, null, cancellationToken).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        var entity = new Account
        {
            Id = _ids.NewId(),
            Username = username,
            Email = email,
            PasswordHash = PasswordHasher.Hash(request.Password!),
            IsModerator = false,
            CreatedAt = now,
            UpdatedAt = now,
        };
        _store.Add(entity);
        await CommitAsync(username, email, cancellationToken).ConfigureAwait(false);
        return entity;
    }

    /// <summary>The account that the credentials sign in, or null when they do not match one (an unknown address and a wrong password are the same answer).</summary>
    public async Task<Account?> AuthenticateAsync(Credentials request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var items = new List<ValidationItem>();
        AccountRules.CheckRequired(items, "email", request.Email, AccountRules.EmailLength, AccountRules.IsEmail);
        if (string.IsNullOrEmpty(request.Password))
        {
            items.Add(ValidationItem.Required("/password"));
        }

        AccountRules.ThrowIfAny(items);
        var account = request.Password!.Length > AccountRules.PasswordMaxLength ? null : await _store.FindByEmailAsync(AccountRules.NormalizeEmail(request.Email!), cancellationToken).ConfigureAwait(false);
        return PasswordHasher.Verify(request.Password, account?.PasswordHash) ? account : null;
    }

    /// <summary>One Account of the current tenant; <see cref="EolentException.NotFound"/> when there is none (an id of another tenant is the same 404).</summary>
    public async Task<Account> GetRequiredAsync(Guid id, CancellationToken cancellationToken)
        => await _store.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    /// <summary>The caller's own account: 401 without a caller, 404 when its account does not exist (any more).</summary>
    public Task<Account> GetOwnAsync(CancellationToken cancellationToken)
    {
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        return GetRequiredAsync(caller.Id, cancellationToken);
    }

    /// <summary>
    /// Applies a change to a loaded Account and saves it. The caller changes its own account, or holds <c>Conduit.Accounts.Update</c>. The moderator flag cannot be changed here.
    /// The precondition of the version (If-Match on the native API) has been checked by the caller where the operation has one.
    /// </summary>
    public async Task UpdateAsync(Account entity, UpdateAccount change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(change);
        await RequireSelfOrAsync(entity.Id, ConduitPermissions.AccountsUpdate, cancellationToken).ConfigureAwait(false);

        var items = new List<ValidationItem>();
        foreach (var required in new[] { "username", "email", "password" })
        {
            if (change.Cleared.Contains(required))
            {
                items.Add(ValidationItem.Required("/" + required));
            }
        }

        if (change.Username is not null)
        {
            AccountRules.CheckRequired(items, "username", change.Username, AccountRules.UsernameLength);
        }

        if (change.Email is not null)
        {
            AccountRules.CheckRequired(items, "email", change.Email, AccountRules.EmailLength, AccountRules.IsEmail);
        }

        if (change.Password is not null)
        {
            AccountRules.CheckPassword(items, change.Password);
        }

        if (change.Bio is { Length: > AccountRules.BioLength })
        {
            items.Add(ValidationItem.Invalid("/bio"));
        }

        if (change.Image is { Length: > AccountRules.ImageLength })
        {
            items.Add(ValidationItem.Invalid("/image"));
        }

        AccountRules.ThrowIfAny(items);

        var username = change.Username?.Trim();
        var email = change.Email is null ? null : AccountRules.NormalizeEmail(change.Email);
        await CheckFreeAsync(username == entity.Username ? null : username, email == entity.Email ? null : email, entity.Id, cancellationToken).ConfigureAwait(false);

        var changed = false;
        if (username is not null && username != entity.Username)
        {
            entity.Username = username;
            changed = true;
        }

        if (email is not null && email != entity.Email)
        {
            entity.Email = email;
            changed = true;
        }

        if (change.Bio is not null || change.Cleared.Contains("bio"))
        {
            // An empty bio is no bio: the API shows null, as for one that was never set.
            var bio = string.IsNullOrEmpty(change.Bio) ? null : change.Bio;
            changed |= bio != entity.Bio;
            entity.Bio = bio;
        }

        if (change.Image is not null || change.Cleared.Contains("image"))
        {
            var image = string.IsNullOrEmpty(change.Image) ? null : change.Image;
            changed |= image != entity.Image;
            entity.Image = image;
        }

        if (change.Password is not null)
        {
            entity.PasswordHash = PasswordHasher.Hash(change.Password);
            changed = true;
        }

        if (changed)
        {
            entity.UpdatedAt = _time.GetUtcNow();
        }

        await CommitAsync(username, email, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Promotes or demotes a moderator (permission <c>Conduit.Accounts.SetModerator</c>). The last moderator cannot be demoted: the count and the change run in one serialisable transaction, so two concurrent
    /// demotions of the only two moderators end with one of them refused.
    /// </summary>
    public async Task<Account> SetModeratorAsync(Guid id, bool isModerator, CancellationToken cancellationToken)
    {
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        await _permissions.RequireAsync(caller, ConduitPermissions.AccountsSetModerator, cancellationToken).ConfigureAwait(false);
        return await _unit.ExecuteSerializableAsync(
            async token =>
            {
                var entity = await GetRequiredAsync(id, token).ConfigureAwait(false);
                if (entity.IsModerator == isModerator)
                {
                    return entity;
                }

                if (!isModerator && await _store.CountModeratorsAsync(token).ConfigureAwait(false) <= 1)
                {
                    throw EolentException.Of(LastModerator, 409);
                }

                entity.IsModerator = isModerator;
                entity.UpdatedAt = _time.GetUtcNow();
                await _unit.CommitAsync(token).ConfigureAwait(false);
                return entity;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates the first moderator (the startup bootstrap) while the tenant has none. With several instances starting at once the insert that commits first wins; the others succeed only when the moderator that now
    /// exists is the configured one, and fail otherwise (the configured username or address belongs to an ordinary account).
    /// </summary>
    public async Task<BootstrapOutcome> EnsureModeratorAsync(string username, string email, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(password);
        if (await _store.CountModeratorsAsync(cancellationToken).ConfigureAwait(false) > 0)
        {
            return BootstrapOutcome.Existed;
        }

        var items = new List<ValidationItem>();
        AccountRules.CheckRequired(items, "username", username, AccountRules.UsernameLength);
        AccountRules.CheckRequired(items, "email", email, AccountRules.EmailLength, AccountRules.IsEmail);
        AccountRules.CheckPassword(items, password);
        AccountRules.ThrowIfAny(items);

        var name = username.Trim();
        var address = AccountRules.NormalizeEmail(email);
        var now = _time.GetUtcNow();
        _store.Add(new Account { Id = _ids.NewId(), Username = name, Email = address, PasswordHash = PasswordHasher.Hash(password), IsModerator = true, CreatedAt = now, UpdatedAt = now });
        try
        {
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
            return BootstrapOutcome.Created;
        }
        catch (UniqueViolationException)
        {
            if (await _store.ModeratorExistsAsync(name, address, cancellationToken).ConfigureAwait(false))
            {
                return BootstrapOutcome.Existed;
            }

            throw new InvalidOperationException("The moderator of Conduit:Bootstrap:Moderator could not be created: its username or e-mail address belongs to another account, and that account is not a moderator.");
        }
    }

    /// <summary>How many rows the current tenant has.</summary>
    public Task<int> CountAsync(CancellationToken cancellationToken) => _store.CountAsync(cancellationToken);

    /// <summary>A page of the list.</summary>
    public Task<AccountPage> ListAsync(int limit, AccountPosition? after, CancellationToken cancellationToken)
        => _store.ListAsync(limit, after, cancellationToken);

    /// <inheritdoc />
    public async Task<AccountInfo?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _store.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return entity is null ? null : Info(entity);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AccountInfo>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ids.Count, IAccountLookup.MaxItems);
        var found = await _store.GetManyAsync(ids, cancellationToken).ConfigureAwait(false);
        return [.. found.Select(Info)];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AccountInfo>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, IAccountLookup.MaxItems);
        var found = await _store.SearchAsync(text, limit, cancellationToken).ConfigureAwait(false);
        return [.. found.Select(Info)];
    }

    private static AccountInfo Info(Account entity) => new(entity.Id, entity.Username);

    private async Task RequireSelfOrAsync(Guid accountId, string permission, CancellationToken cancellationToken)
    {
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        if (caller.Id != accountId)
        {
            await _permissions.RequireAsync(caller, permission, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task CheckFreeAsync(string? username, string? email, Guid? except, CancellationToken cancellationToken)
    {
        if (username is not null && await _store.UsernameTakenAsync(username, except, cancellationToken).ConfigureAwait(false))
        {
            throw EolentException.Of(UsernameTaken, 409);
        }

        if (email is not null && await _store.EmailTakenAsync(email, except, cancellationToken).ConfigureAwait(false))
        {
            throw EolentException.Of(EmailTaken, 409);
        }
    }

    // The checks before the save answer almost every collision; a request that raced another to the same name is caught by the unique index and answered the same way.
    private async Task CommitAsync(string? username, string? email, CancellationToken cancellationToken)
    {
        try
        {
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (UniqueViolationException exception)
        {
            var constraint = exception.ConstraintName ?? string.Empty;
            if (constraint.Contains("email", StringComparison.OrdinalIgnoreCase) || (username is null && email is not null))
            {
                throw EolentException.Of(EmailTaken, 409);
            }

            if (constraint.Contains("username", StringComparison.OrdinalIgnoreCase) || username is not null)
            {
                throw EolentException.Of(UsernameTaken, 409);
            }

            throw;
        }
    }
}
