using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Identifiers;
using Eolent.Kernel.Persistence;
using Eolent.Kernel.Validation;
using Microsoft.Extensions.DependencyInjection;
using RealWorld.Conduit.Contracts;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The use cases of Account: registration, sign-in, the current user, profiles and follows, and the moderator flag. Both surfaces call these, so each rule exists once.</summary>
public sealed class AccountService : IAccountLookup
{
    private readonly IAccountStore _store;
    private readonly IUnitOfWork _unit;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _time;
    private readonly CurrentAccount _caller;
    private readonly IConduitReader _reader;
    private readonly IDataErrors _errors;
    private readonly IConflictRetry _retry;

    /// <summary>Creates the service.</summary>
    public AccountService(IAccountStore store, IUnitOfWork unit, IIdGenerator ids, TimeProvider time, CurrentAccount caller, IConduitReader reader, IDataErrors errors, IConflictRetry retry)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(retry);
        _store = store;
        _unit = unit;
        _ids = ids;
        _time = time;
        _caller = caller;
        _reader = reader;
        _errors = errors;
        _retry = retry;
    }

    /// <summary>Registers an account: a member, never a moderator. 422 for a blank or malformed value, 409 for a username or address that is taken.</summary>
    public async Task<Account> RegisterAsync(RegisterAccount request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var username = request.Username?.Trim() ?? string.Empty;
        var email = ConduitRules.NormalizeEmail(request.Email ?? string.Empty);
        var items = new List<ValidationItem>();
        if (username.Length == 0)
        {
            items.Add(ValidationItem.Required("/username"));
        }
        else if (username.Length > UpdateAccountValidator.UsernameLength)
        {
            items.Add(ValidationItem.Invalid("/username"));
        }

        if (email.Length == 0)
        {
            items.Add(ValidationItem.Required("/email"));
        }
        else if (!ConduitRules.IsEmail(email) || email.Length > UpdateAccountValidator.EmailLength)
        {
            items.Add(ValidationItem.Invalid("/email"));
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            items.Add(ValidationItem.Required("/password"));
        }
        else if (request.Password.Length < ConduitRules.PasswordMinLength || request.Password.Length > ConduitRules.PasswordMaxLength)
        {
            items.Add(ValidationItem.Invalid("/password"));
        }

        if (items.Count > 0)
        {
            throw new EolentValidationException(items);
        }

        await CheckFreeAsync(username, email, null, cancellationToken).ConfigureAwait(false);
        var entity = NewAccount(username, email, request.Password!, moderator: false);
        _store.Add(entity);
        try
        {
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (_errors.IsDuplicate(exception))
        {
            // A concurrent registration took the name or the address between the check and the commit.
            throw ConduitErrors.Taken("username");
        }

        return entity;
    }

    /// <summary>The account of the credentials; 422 for a blank or malformed value, 401 when they match no account.</summary>
    public async Task<Account> SignInAsync(SignIn request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var email = ConduitRules.NormalizeEmail(request.Email ?? string.Empty);
        if (email.Length == 0)
        {
            throw ConduitErrors.Required("email");
        }

        if (!ConduitRules.IsEmail(email))
        {
            throw ConduitErrors.Invalid("email");
        }

        if (string.IsNullOrEmpty(request.Password))
        {
            throw ConduitErrors.Required("password");
        }

        var account = await _store.FindByEmailAsync(email, cancellationToken).ConfigureAwait(false);
        return account is not null && PasswordHasher.Verify(request.Password, account.PasswordHash) ? account : throw ConduitErrors.InvalidCredentials();
    }

    /// <summary>The caller's own account; 401 when nobody is signed in or the account is gone.</summary>
    public async Task<Account> GetCurrentAsync(CancellationToken cancellationToken)
        => await _store.GetAsync(_caller.RequireId(), cancellationToken).ConfigureAwait(false) ?? throw EolentException.Unauthenticated();

    /// <summary>Changes the caller's own account (<c>PUT /api/user</c>): no version is sent, so a lost race is run again (<see cref="IConflictRetry"/>).</summary>
    public Task<Account> UpdateCurrentAsync(UpdateAccount change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        var id = _caller.RequireId();
        return _retry.RunAsync(
            async (services, token) =>
            {
                var service = services.GetRequiredService<AccountService>();
                var entity = await service.GetRequiredAsync(id, cancellationToken).ConfigureAwait(false);
                await service.UpdateAsync(entity, change, cancellationToken).ConfigureAwait(false);
                return entity;
            },
            cancellationToken);
    }

    /// <summary>One Account of the current tenant; <see cref="EolentException.NotFound"/> when there is none (an id of another tenant is the same 404).</summary>
    public async Task<Account> GetRequiredAsync(Guid id, CancellationToken cancellationToken)
        => await _store.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    /// <summary>Applies a change to a loaded Account and saves it. The moderator flag is not part of any change.</summary>
    public async Task UpdateAsync(Account entity, UpdateAccount change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(change);
        if (change.Cleared.Contains("username") || change.Username is { Length: 0 })
        {
            throw ConduitErrors.Required("username");
        }

        if (change.Cleared.Contains("email") || change.Email is { Length: 0 })
        {
            throw ConduitErrors.Required("email");
        }

        if (change.Cleared.Contains("password"))
        {
            throw ConduitErrors.Required("password");
        }

        new UpdateAccountValidator().Validate(change).ThrowIfInvalid();
        var username = change.Username?.Trim();
        if (username is { Length: 0 })
        {
            throw ConduitErrors.Required("username");
        }

        var email = change.Email is null ? null : ConduitRules.NormalizeEmail(change.Email);
        if (email is not null && !ConduitRules.IsEmail(email))
        {
            throw ConduitErrors.Invalid("email");
        }

        if (change.Password is not null)
        {
            ConduitRules.CheckPassword(change.Password);
        }

        await CheckFreeAsync(username is not null && username != entity.Username ? username : null, email is not null && email != entity.Email ? email : null, entity.Id, cancellationToken).ConfigureAwait(false);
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
            var bio = string.IsNullOrEmpty(change.Bio) ? null : change.Bio;
            changed |= bio != entity.Bio;
            entity.Bio = bio;
        }

        if (change.Image is not null || change.Cleared.Contains("image"))
        {
            var image = string.IsNullOrWhiteSpace(change.Image) ? null : change.Image.Trim();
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

        try
        {
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (_errors.IsDuplicate(exception))
        {
            throw ConduitErrors.Taken(username is not null ? "username" : "email");
        }
    }

    /// <summary>Promotes or demotes a moderator. The last moderator cannot be demoted: the count and the change are one serializable transaction, and a lost race runs again.</summary>
    public Task<Account> SetModeratorAsync(Guid id, bool isModerator, CancellationToken cancellationToken)
        => _retry.RunAsync((services, token) => services.GetRequiredService<AccountService>().SetModeratorOnceAsync(id, isModerator, cancellationToken), cancellationToken);

    private async Task<Account> SetModeratorOnceAsync(Guid id, bool isModerator, CancellationToken cancellationToken)
    {
        Account? result = null;
        await _store.RunSerializableAsync(
            async () =>
            {
                var entity = await GetRequiredAsync(id, cancellationToken).ConfigureAwait(false);
                result = entity;
                if (entity.IsModerator == isModerator)
                {
                    return;
                }

                if (!isModerator && await _store.CountModeratorsAsync(cancellationToken).ConfigureAwait(false) <= 1)
                {
                    throw ConduitErrors.LastModerator();
                }

                entity.IsModerator = isModerator;
                entity.UpdatedAt = _time.GetUtcNow();
                await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
        return result!;
    }

    /// <summary>
    /// Creates the first moderator from the configuration while the tenant has none. Returns true when this call created it. When another instance inserted first, it succeeds only if the moderator
    /// that now exists is the configured one (call <see cref="IsConfiguredModeratorAsync"/> in a new scope after a failure).
    /// </summary>
    public async Task<bool> BootstrapModeratorAsync(string username, string email, string password, CancellationToken cancellationToken)
    {
        var request = new RegisterAccount(username, email, password);
        if (string.IsNullOrWhiteSpace(username) || !ConduitRules.IsEmail(ConduitRules.NormalizeEmail(email ?? string.Empty)))
        {
            throw new InvalidOperationException("Conduit:Bootstrap:Moderator needs a Username and a valid Email.");
        }

        ConduitRules.CheckPassword(request.Password);
        var done = false;
        await _store.RunSerializableAsync(
            async () =>
            {
                if (await _store.CountModeratorsAsync(cancellationToken).ConfigureAwait(false) > 0)
                {
                    return;
                }

                _store.Add(NewAccount(username.Trim(), ConduitRules.NormalizeEmail(email!), password, moderator: true));
                await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
                done = true;
            },
            cancellationToken).ConfigureAwait(false);
        return done;
    }

    /// <summary>Whether a moderator exists, and whether one of them is the configured account.</summary>
    public async Task<(bool Any, bool Configured)> IsConfiguredModeratorAsync(string username, string email, CancellationToken cancellationToken)
    {
        var any = await _store.CountModeratorsAsync(cancellationToken).ConfigureAwait(false) > 0;
        var account = await _store.FindByUsernameAsync((username ?? string.Empty).Trim(), cancellationToken).ConfigureAwait(false);
        return (any, account is { IsModerator: true } && account.Email == ConduitRules.NormalizeEmail(email ?? string.Empty));
    }

    /// <summary>The profile of a username as the caller sees it; 404 when there is none.</summary>
    public async Task<ProfileView> GetProfileAsync(string username, CancellationToken cancellationToken)
        => await _reader.GetProfileAsync(username ?? string.Empty, _caller.Id, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    /// <summary>The caller follows the account (once; a repeat changes nothing); 404 for an unknown username, 422 for oneself.</summary>
    public async Task<ProfileView> FollowAsync(string username, CancellationToken cancellationToken)
    {
        var me = _caller.RequireId();
        var target = await _store.FindByUsernameAsync(username ?? string.Empty, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();
        if (target.Id == me)
        {
            throw ConduitErrors.Invalid("username");
        }

        if (await _store.GetFollowAsync(me, target.Id, cancellationToken).ConfigureAwait(false) is null)
        {
            _store.AddFollow(new Follow { FollowerId = me, FolloweeId = target.Id, CreatedAt = _time.GetUtcNow() });
            try
            {
                await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (_errors.IsDuplicate(exception))
            {
                // A concurrent request of the same caller made the same row: the outcome is the same.
            }
        }

        return new ProfileView(target.Username, target.Bio, target.Image, true);
    }

    /// <summary>The caller stops following the account; 404 for an unknown username.</summary>
    public async Task<ProfileView> UnfollowAsync(string username, CancellationToken cancellationToken)
    {
        var me = _caller.RequireId();
        var target = await _store.FindByUsernameAsync(username ?? string.Empty, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();
        var row = await _store.GetFollowAsync(me, target.Id, cancellationToken).ConfigureAwait(false);
        if (row is not null)
        {
            _store.RemoveFollow(row);
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return new ProfileView(target.Username, target.Bio, target.Image, false);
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

    private Account NewAccount(string username, string email, string password, bool moderator)
    {
        var now = _time.GetUtcNow();
        return new Account { Id = _ids.NewId(), Username = username, Email = email, PasswordHash = PasswordHasher.Hash(password), IsModerator = moderator, CreatedAt = now, UpdatedAt = now };
    }

    private async Task CheckFreeAsync(string? username, string? email, Guid? except, CancellationToken cancellationToken)
    {
        if (username is not null && await _store.FindByUsernameAsync(username, cancellationToken).ConfigureAwait(false) is { } byName && byName.Id != except)
        {
            throw ConduitErrors.Taken("username");
        }

        if (email is not null && await _store.FindByEmailAsync(email, cancellationToken).ConfigureAwait(false) is { } byEmail && byEmail.Id != except)
        {
            throw ConduitErrors.Taken("email");
        }
    }
}
