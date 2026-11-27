using System;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Identifiers;
using Eolent.Kernel.Persistence;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The public face of an account: no e-mail address, no flag, nothing secret. <paramref name="Following"/> is whether the caller follows it (false for an anonymous caller).</summary>
/// <param name="AccountId">The account's identifier (for the use cases; the RealWorld surface does not show it).</param>
/// <param name="Username">The username.</param>
/// <param name="Bio">The bio, or null.</param>
/// <param name="Image">The image address, or null.</param>
/// <param name="Following">Whether the caller follows the account.</param>
public sealed record Profile(Guid AccountId, string Username, string? Bio, string? Image, bool Following);

/// <summary>
/// The use cases of profiles and follows, for both surfaces. Reading a profile is public; following and unfollowing need a caller (an account) and change only the caller's own follows.
/// A follow of oneself is refused (422 on the field <c>profile</c>), an unknown username is 404. Following twice and unfollowing what one does not follow both succeed: the result is the state asked for.
/// </summary>
public sealed class ProfileService
{
    private readonly IAccountStore _accounts;
    private readonly IFollowStore _follows;
    private readonly IUnitOfWork _unit;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _time;
    private readonly ICallerAccessor _caller;

    /// <summary>Creates the service.</summary>
    public ProfileService(IAccountStore accounts, IFollowStore follows, IUnitOfWork unit, IIdGenerator ids, TimeProvider time, ICallerAccessor caller)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(follows);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(caller);
        _accounts = accounts;
        _follows = follows;
        _unit = unit;
        _ids = ids;
        _time = time;
        _caller = caller;
    }

    /// <summary>The profile of <paramref name="username"/> as the caller sees it (anonymous: never following); 404 when there is no such account.</summary>
    public async Task<Profile> GetAsync(string username, CancellationToken cancellationToken)
    {
        var account = await FindRequiredAsync(username, cancellationToken).ConfigureAwait(false);
        var caller = _caller.Current;
        var following = caller is not null && caller.Id != account.Id && await _follows.ExistsAsync(caller.Id, account.Id, cancellationToken).ConfigureAwait(false);
        return Show(account, following);
    }

    /// <summary>The caller follows <paramref name="username"/>: 401 without a caller, 404 for an unknown account, 422 for oneself. Repeating it changes nothing.</summary>
    public async Task<Profile> FollowAsync(string username, CancellationToken cancellationToken)
    {
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        var account = await FindRequiredAsync(username, cancellationToken).ConfigureAwait(false);
        RefuseSelf(caller.Id, account.Id);
        if (!await _follows.ExistsAsync(caller.Id, account.Id, cancellationToken).ConfigureAwait(false))
        {
            _follows.Add(new Follow { Id = _ids.NewId(), FollowerId = caller.Id, FolloweeId = account.Id, CreatedAt = _time.GetUtcNow() });
            try
            {
                await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (UniqueViolationException)
            {
                // A concurrent request made the same follow first: the state asked for exists.
            }
        }

        return Show(account, following: true);
    }

    /// <summary>The caller stops following <paramref name="username"/>: 401 without a caller, 404 for an unknown account, 422 for oneself. Repeating it changes nothing.</summary>
    public async Task<Profile> UnfollowAsync(string username, CancellationToken cancellationToken)
    {
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        var account = await FindRequiredAsync(username, cancellationToken).ConfigureAwait(false);
        RefuseSelf(caller.Id, account.Id);
        var follow = await _follows.FindAsync(caller.Id, account.Id, cancellationToken).ConfigureAwait(false);
        if (follow is not null)
        {
            // A concurrent unfollow of the same pair makes this delete a lost race (ConcurrencyConflictException): the surface runs the use case through ConflictRetry, and the next attempt finds nothing to do.
            _follows.Remove(follow);
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return Show(account, following: false);
    }

    private static Profile Show(Account account, bool following) => new(account.Id, account.Username, account.Bio, account.Image, following);

    private static void RefuseSelf(Guid callerId, Guid accountId)
    {
        if (callerId == accountId)
        {
            throw new EolentValidationException([ValidationItem.Invalid("/profile")]);
        }
    }

    private async Task<Account> FindRequiredAsync(string username, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(username);
        return await _accounts.FindByUsernameAsync(username, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();
    }
}
