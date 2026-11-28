using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The position after which the next page starts: the last item of the previous page.</summary>
/// <param name="CreatedAt">When the last item was created.</param>
/// <param name="Id">Its identifier, which breaks ties between items of the same instant.</param>
public sealed record ArticlePosition(DateTimeOffset CreatedAt, Guid Id);

/// <summary>A page of a list, newest first.</summary>
/// <param name="Items">The items of the page, at most the limit.</param>
/// <param name="HasMore">Whether more items follow the last one.</param>
public sealed record ArticlePage(IReadOnlyList<Article> Items, bool HasMore);

/// <summary>The persistence the use cases of Article need.</summary>
public interface IArticleStore
{
    /// <summary>One tracked Article of the current tenant, or null.</summary>
    Task<Article?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The tracked Article with this slug, or null.</summary>
    Task<Article?> GetBySlugAsync(string slug, CancellationToken cancellationToken);

    /// <summary>Whether a slug is in use.</summary>
    Task<bool> SlugExistsAsync(string slug, CancellationToken cancellationToken);

    /// <summary>The rows with these ids.</summary>
    Task<IReadOnlyList<Article>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The rows whose Title contains the text, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<Article>> SearchAsync(string text, int limit, CancellationToken cancellationToken);

    /// <summary>A page of the current tenant's rows, newest first, after <paramref name="after"/> when given.</summary>
    Task<ArticlePage> ListAsync(int limit, ArticlePosition? after, CancellationToken cancellationToken);

    /// <summary>How many rows the current tenant has.</summary>
    Task<int> CountAsync(CancellationToken cancellationToken);

    /// <summary>Starts tracking a new row.</summary>
    void Add(Article entity);

    /// <summary>Marks a row for removal; its tags, comments and favorites go with it (the database cascades).</summary>
    void Remove(Article entity);

    /// <summary>The tracked tags of an article, in their order.</summary>
    Task<IReadOnlyList<ArticleTag>> GetTagsAsync(Guid articleId, CancellationToken cancellationToken);

    /// <summary>Starts tracking a tag row.</summary>
    void AddTag(ArticleTag tag);

    /// <summary>Marks tag rows for removal.</summary>
    void RemoveTags(IEnumerable<ArticleTag> tags);

    /// <summary>The tracked favorite row of the pair, or null.</summary>
    Task<Favorite?> GetFavoriteAsync(Guid accountId, Guid articleId, CancellationToken cancellationToken);

    /// <summary>Starts tracking a favorite row.</summary>
    void AddFavorite(Favorite favorite);

    /// <summary>Marks a favorite row for removal.</summary>
    void RemoveFavorite(Favorite favorite);
}
