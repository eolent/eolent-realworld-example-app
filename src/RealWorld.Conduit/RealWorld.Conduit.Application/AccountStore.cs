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

    /// <summary>How many rows the current tenant has: the total of a list that was asked for it.</summary>
    Task<int> CountAsync(CancellationToken cancellationToken);

    /// <summary>The account with this (normalised) e-mail address, untracked, or null.</summary>
    Task<Account?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>The account with exactly this username, untracked, or null.</summary>
    Task<Account?> FindByUsernameAsync(string username, CancellationToken cancellationToken);

    /// <summary>Whether another account than <paramref name="except"/> has this username.</summary>
    Task<bool> UsernameTakenAsync(string username, Guid? except, CancellationToken cancellationToken);

    /// <summary>Whether another account than <paramref name="except"/> has this (normalised) e-mail address.</summary>
    Task<bool> EmailTakenAsync(string email, Guid? except, CancellationToken cancellationToken);

    /// <summary>How many accounts of the current tenant are moderators.</summary>
    Task<int> CountModeratorsAsync(CancellationToken cancellationToken);

    /// <summary>The moderator flag of an account, or null when the current tenant has no such account.</summary>
    Task<bool?> IsModeratorAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Whether a moderator with exactly this username and (normalised) e-mail address exists.</summary>
    Task<bool> ModeratorExistsAsync(string username, string email, CancellationToken cancellationToken);

    /// <summary>Starts tracking a new row; the unit of work saves it.</summary>
    void Add(Account entity);
}
