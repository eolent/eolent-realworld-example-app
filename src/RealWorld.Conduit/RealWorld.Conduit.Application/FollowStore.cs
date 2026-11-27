using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The persistence of the follow relation. The Infrastructure layer implements it.</summary>
public interface IFollowStore
{
    /// <summary>Whether <paramref name="followerId"/> follows <paramref name="followeeId"/> in the current tenant.</summary>
    Task<bool> ExistsAsync(Guid followerId, Guid followeeId, CancellationToken cancellationToken);

    /// <summary>Which of <paramref name="followeeIds"/> <paramref name="followerId"/> follows.</summary>
    Task<IReadOnlySet<Guid>> FollowedAmongAsync(Guid followerId, IReadOnlyCollection<Guid> followeeIds, CancellationToken cancellationToken);

    /// <summary>The tracked row of the pair, or null.</summary>
    Task<Follow?> FindAsync(Guid followerId, Guid followeeId, CancellationToken cancellationToken);

    /// <summary>Starts tracking a new row; the unit of work saves it.</summary>
    void Add(Follow follow);

    /// <summary>Marks a tracked row for removal; the unit of work deletes it.</summary>
    void Remove(Follow follow);
}
