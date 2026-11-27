using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The position after which the next page of the native list starts: the last item of the previous page.</summary>
/// <param name="CreatedAt">When the last item was created.</param>
/// <param name="Id">Its identifier, which breaks ties between items of the same instant.</param>
public sealed record ArticlePosition(DateTimeOffset CreatedAt, Guid Id);

/// <summary>A page of the native list, newest first.</summary>
/// <param name="Items">The items of the page, at most the limit.</param>
/// <param name="HasMore">Whether more items follow the last one.</param>
public sealed record ArticlePage(IReadOnlyList<Article> Items, bool HasMore);

/// <summary>The filters of the RealWorld list and feed; all that are given apply. Newest first, paged by offset.</summary>
public sealed record ArticleQuery
{
    /// <summary>Only articles with this tag.</summary>
    public string? Tag { get; init; }

    /// <summary>Only articles of this author.</summary>
    public Guid? AuthorId { get; init; }

    /// <summary>Only articles of the accounts this account follows (the feed).</summary>
    public Guid? FollowedBy { get; init; }

    /// <summary>Only articles this account favorited.</summary>
    public Guid? FavoritedBy { get; init; }

    /// <summary>How many to skip.</summary>
    public int Offset { get; init; }

    /// <summary>How many to return.</summary>
    public int Limit { get; init; } = ArticleService.DefaultLimit;
}

/// <summary>The articles of a query, and how many match it in all.</summary>
/// <param name="Items">The page.</param>
/// <param name="Total">The number of all matching articles.</param>
public sealed record ArticleSlice(IReadOnlyList<Article> Items, int Total);

/// <summary>The persistence the use cases need. The Infrastructure layer implements it; the application layer knows nothing of the database.</summary>
public interface IArticleStore
{
    /// <summary>One tracked Article of the current tenant, or null.</summary>
    Task<Article?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The tracked Article with this slug in the current tenant, or null.</summary>
    Task<Article?> FindBySlugAsync(string slug, CancellationToken cancellationToken);

    /// <summary>The rows with these ids.</summary>
    Task<IReadOnlyList<Article>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The rows whose Title contains the text, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<Article>> SearchAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>A page of the current tenant's rows, newest first, after <paramref name="after"/> when given (keyset paging of the native list).</summary>
    Task<ArticlePage> ListAsync(int limit, ArticlePosition? after, CancellationToken cancellationToken);

    /// <summary>The articles of a query, newest first, and their total (offset paging of the RealWorld list and feed).</summary>
    Task<ArticleSlice> QueryAsync(ArticleQuery query, CancellationToken cancellationToken);

    /// <summary>How many rows the current tenant has: the total of a list that was asked for it.</summary>
    Task<int> CountAsync(CancellationToken cancellationToken);

    /// <summary>Starts tracking a new row; the unit of work saves it.</summary>
    void Add(Article entity);

    /// <summary>Marks a tracked row for removal; the unit of work deletes it (its tags, comments and favorites go with it: the foreign keys cascade).</summary>
    void Remove(Article entity);
}

/// <summary>The persistence of the tags of articles. The Infrastructure layer implements it.</summary>
public interface IArticleTagStore
{
    /// <summary>The tracked tag rows of an article, in their order.</summary>
    Task<IReadOnlyList<ArticleTag>> ForArticleAsync(Guid articleId, CancellationToken cancellationToken);

    /// <summary>The tags of these articles, each list in its order; an article without tags has an empty list or none.</summary>
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> TagsOfAsync(IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken);

    /// <summary>Every tag that some article of the current tenant has, the most used first.</summary>
    Task<IReadOnlyList<string>> AllAsync(CancellationToken cancellationToken);

    /// <summary>Starts tracking a new row.</summary>
    void Add(ArticleTag tag);

    /// <summary>Marks a tracked row for removal.</summary>
    void Remove(ArticleTag tag);
}
