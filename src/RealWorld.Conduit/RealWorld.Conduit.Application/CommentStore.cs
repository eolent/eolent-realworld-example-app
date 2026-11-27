using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The position after which the next page starts: the last item of the previous page.</summary>
/// <param name="CreatedAt">When the last item was created.</param>
/// <param name="Id">Its identifier, which breaks ties between items of the same instant.</param>
public sealed record CommentPosition(DateTimeOffset CreatedAt, Guid Id);

/// <summary>A page of a list, newest first.</summary>
/// <param name="Items">The items of the page, at most the limit.</param>
/// <param name="HasMore">Whether more items follow the last one.</param>
public sealed record CommentPage(IReadOnlyList<Comment> Items, bool HasMore);

/// <summary>The persistence the use cases need. The Infrastructure layer implements it; the application layer knows nothing of the database.</summary>
public interface ICommentStore
{
    /// <summary>One tracked Comment of the current tenant, or null.</summary>
    Task<Comment?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The tracked comment with this number on this article in the current tenant, or null.</summary>
    Task<Comment?> FindByNumberAsync(Guid articleId, long number, CancellationToken cancellationToken);

    /// <summary>The comments of an article, newest first.</summary>
    Task<IReadOnlyList<Comment>> ForArticleAsync(Guid articleId, CancellationToken cancellationToken);

    /// <summary>The rows with these ids.</summary>
    Task<IReadOnlyList<Comment>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The rows whose Body contains the text, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<Comment>> SearchAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>A page of the current tenant's rows, newest first, after <paramref name="after"/> when given.</summary>
    Task<CommentPage> ListAsync(int limit, CommentPosition? after, CancellationToken cancellationToken);

    /// <summary>How many rows the current tenant has: the total of a list that was asked for it.</summary>
    Task<int> CountAsync(CancellationToken cancellationToken);

    /// <summary>Starts tracking a new row; the unit of work saves it.</summary>
    void Add(Comment entity);

    /// <summary>Marks a tracked row for removal; the unit of work deletes it.</summary>
    void Remove(Comment entity);
}
