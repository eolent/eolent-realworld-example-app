using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The persistence of favorites. The Infrastructure layer implements it; counts are queries of the join table, never stored.</summary>
public interface IFavoriteStore
{
    /// <summary>The tracked row of the pair, or null.</summary>
    Task<Favorite?> FindAsync(Guid articleId, Guid accountId, CancellationToken cancellationToken);

    /// <summary>How many accounts favorited each of these articles; an article nobody favorited is absent.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountsAsync(IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken);

    /// <summary>Which of these articles <paramref name="accountId"/> favorited.</summary>
    Task<IReadOnlySet<Guid>> FavoritedAmongAsync(Guid accountId, IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken);

    /// <summary>Starts tracking a new row.</summary>
    void Add(Favorite favorite);

    /// <summary>Marks a tracked row for removal.</summary>
    void Remove(Favorite favorite);
}
