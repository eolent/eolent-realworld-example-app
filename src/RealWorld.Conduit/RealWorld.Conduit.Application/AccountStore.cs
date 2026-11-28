using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The position after which the next page starts: the last item of the previous page.</summary>
/// <param name="CreatedAt">When the last item was created.</param>
/// <param name="Id">Its identifier, which breaks ties between items of the same instant.</param>
public sealed record AccountPosition(DateTimeOffset CreatedAt, Guid Id);

/// <summary>A page of a list, newest first.</summary>
/// <param name="Items">The items of the page, at most the limit.</param>
/// <param name="HasMore">Whether more items follow the last one.</param>
public sealed record AccountPage(IReadOnlyList<Account> Items, bool HasMore);

/// <summary>The persistence the use cases need. The Infrastructure layer implements it; the application layer knows nothing of the database.</summary>
public interface IAccountStore
{
    /// <summary>One tracked Account of the current tenant, or null.</summary>
    Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The rows with these ids.</summary>
    Task<IReadOnlyList<Account>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The rows whose Username contains the text, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<Account>> SearchAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>A page of the current tenant's rows, newest first, after <paramref name="after"/> when given.</summary>
    Task<AccountPage> ListAsync(int limit, AccountPosition? after, CancellationToken cancellationToken);

    /// <summary>How many rows the current tenant has.</summary>
    Task<int> CountAsync(CancellationToken cancellationToken);

    /// <summary>Starts tracking a new row; the unit of work saves it.</summary>
    void Add(Account entity);

    /// <summary>The tracked account with this username, or null.</summary>
    Task<Account?> FindByUsernameAsync(string username, CancellationToken cancellationToken);

    /// <summary>The tracked account with this (normalized) e-mail address, or null.</summary>
    Task<Account?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>The moderator flag of an account, or null when there is no such account in the current tenant (read by the grant store).</summary>
    Task<bool?> GetModeratorFlagAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>How many moderators the current tenant has.</summary>
    Task<int> CountModeratorsAsync(CancellationToken cancellationToken);

    /// <summary>Runs <paramref name="work"/> in one serializable transaction (the unit of work's commit joins it).</summary>
    Task RunSerializableAsync(Func<Task> work, CancellationToken cancellationToken);

    /// <summary>The follow row of the pair, tracked, or null.</summary>
    Task<Follow?> GetFollowAsync(Guid followerId, Guid followeeId, CancellationToken cancellationToken);

    /// <summary>Starts tracking a new follow row.</summary>
    void AddFollow(Follow follow);

    /// <summary>Marks a follow row for removal.</summary>
    void RemoveFollow(Follow follow);
}
