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

/// <summary>An article as the use cases show it: the entity, its tags in order, its author as a profile (no e-mail address) and the favorites (queries of the join table, not stored counters).</summary>
/// <param name="Article">The article.</param>
/// <param name="TagList">Its tags, in the order they were sent.</param>
/// <param name="Author">Its author as the caller sees it.</param>
/// <param name="Favorited">Whether the caller favorited it.</param>
/// <param name="FavoritesCount">How many accounts favorited it.</param>
public sealed record ArticleView(Article Article, IReadOnlyList<string> TagList, Profile Author, bool Favorited, int FavoritesCount);

/// <summary>A page of articles and how many match in all.</summary>
/// <param name="Items">The page.</param>
/// <param name="Total">The number of all matching articles.</param>
public sealed record ArticleViewSlice(IReadOnlyList<ArticleView> Items, int Total);

/// <summary>The filters of the RealWorld list: by tag, by the author's username, by the username of an account that favorited it; paged by offset (limit default 20).</summary>
/// <param name="Tag">Only articles with this tag.</param>
/// <param name="Author">Only articles of the account with this username.</param>
/// <param name="Favorited">Only articles that the account with this username favorited.</param>
/// <param name="Offset">How many to skip (at least 0).</param>
/// <param name="Limit">How many to return (at least 1; more than <see cref="ArticleService.MaxLimit"/> is cut to it).</param>
public sealed record ArticleFilter(string? Tag = null, string? Author = null, string? Favorited = null, int? Offset = null, int? Limit = null);

/// <summary>
/// The use cases of Article for both surfaces (the native API under <c>/api/v1</c>, the RealWorld API under <c>/api</c>): every rule and every ownership check lives here once.
/// Create: the author is the caller (<c>Conduit.Articles.Create</c>). Update: own articles only (<c>Conduit.Articles.Update</c>). Delete: own articles (<c>Conduit.Articles.Delete</c>), or another's when the caller
/// also holds <c>Conduit.Articles.Moderate</c> and the operation allows moderation (the native Delete does, the RealWorld surface does not). Reads are public on the surface; the native reads need
/// <c>Conduit.Articles.Read</c>, which the endpoints check.
/// </summary>
public sealed class ArticleService : IArticleLookup
{
    /// <summary>The page size of the RealWorld list when the client gives none.</summary>
    public const int DefaultLimit = 20;

    /// <summary>The largest page of the RealWorld list; a larger limit is cut to it.</summary>
    public const int MaxLimit = 100;

    private readonly IArticleStore _store;
    private readonly IArticleTagStore _tags;
    private readonly IAccountStore _accounts;
    private readonly IFollowStore _follows;
    private readonly IFavoriteStore _favorites;
    private readonly IUnitOfWork _unit;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _time;
    private readonly ICallerAccessor _caller;
    private readonly IPermissionChecker _permissions;

    /// <summary>Creates the service.</summary>
    public ArticleService(IArticleStore store, IArticleTagStore tags, IAccountStore accounts, IFollowStore follows, IFavoriteStore favorites, IUnitOfWork unit, IIdGenerator ids, TimeProvider time, ICallerAccessor caller, IPermissionChecker permissions)
    {
        ArgumentNullException.ThrowIfNull(favorites);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(follows);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(permissions);
        _store = store;
        _tags = tags;
        _accounts = accounts;
        _follows = follows;
        _favorites = favorites;
        _unit = unit;
        _ids = ids;
        _time = time;
        _caller = caller;
        _permissions = permissions;
    }

    /// <summary>Creates an article whose author is the caller: 401 without a caller, 403 without <c>Conduit.Articles.Create</c>, 422 for a blank title, description or body or a bad tag.</summary>
    public async Task<ArticleView> CreateAsync(CreateArticle request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        await _permissions.RequireAsync(caller, ConduitPermissions.ArticlesCreate, cancellationToken).ConfigureAwait(false);
        var items = new List<ValidationItem>();
        ArticleRules.CheckCreate(request, items);
        var tags = ArticleRules.NormalizeTags(request.TagList ?? [], items);
        AccountRules.ThrowIfAny(items);

        var now = _time.GetUtcNow();
        var id = _ids.NewId();
        var entity = new Article
        {
            Id = id,
            Slug = ArticleRules.Slug(request.Title!, id),
            AuthorId = caller.Id,
            Title = request.Title!.Trim(),
            Description = request.Description!,
            Body = request.Body!,
            CreatedAt = now,
            UpdatedAt = now,
        };
        _store.Add(entity);
        for (var i = 0; i < tags.Count; i++)
        {
            _tags.Add(new ArticleTag { Id = _ids.NewId(), ArticleId = id, Tag = tags[i], Position = i });
        }

        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        return await ViewAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>One Article of the current tenant by id; 404 when there is none (an id of another tenant is the same 404).</summary>
    public async Task<Article> GetRequiredAsync(Guid id, CancellationToken cancellationToken)
        => await _store.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    /// <summary>One Article of the current tenant by slug; 404 when there is none.</summary>
    public async Task<Article> GetBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(slug);
        return await _store.FindBySlugAsync(slug, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();
    }

    /// <summary>
    /// Changes an article of the caller: 401 without a caller, 403 without <c>Conduit.Articles.Update</c> or when the caller is not the author (a moderator included), 422 for a bad value. The slug does not change
    /// with the title; a tag list replaces the tags (in its order), an absent one leaves them. A lost race is a <see cref="ConcurrencyConflictException"/>: the caller without a precondition repeats the use case
    /// (<c>ConflictRetry</c>).
    /// </summary>
    public async Task UpdateAsync(Article entity, UpdateArticle change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(change);
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        await _permissions.RequireAsync(caller, ConduitPermissions.ArticlesUpdate, cancellationToken).ConfigureAwait(false);
        if (entity.AuthorId != caller.Id)
        {
            throw EolentException.Forbidden();
        }

        var items = new List<ValidationItem>();
        ArticleRules.CheckUpdate(change, items);
        var tags = change.TagList is null ? null : ArticleRules.NormalizeTags(change.TagList, items);
        AccountRules.ThrowIfAny(items);

        var changed = false;
        if (change.Title is not null && change.Title.Trim() != entity.Title)
        {
            entity.Title = change.Title.Trim();
            changed = true;
        }

        if (change.Description is not null && change.Description != entity.Description)
        {
            entity.Description = change.Description;
            changed = true;
        }

        if (change.Body is not null && change.Body != entity.Body)
        {
            entity.Body = change.Body;
            changed = true;
        }

        if (tags is not null)
        {
            changed |= await ReplaceTagsAsync(entity.Id, tags, cancellationToken).ConfigureAwait(false);
        }

        if (!changed)
        {
            return;
        }

        // The article row changes with every change, its tags included: its version is then the one point where two concurrent changes meet, and the later one loses the race and is repeated.
        entity.UpdatedAt = _time.GetUtcNow();
        try
        {
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (UniqueViolationException exception) when (exception.ConstraintName?.Contains("article_tags", StringComparison.OrdinalIgnoreCase) == true)
        {
            // A concurrent change added the same tag first: the same lost race as on the article's version, repeated the same way.
            throw new ConcurrencyConflictException("A concurrent change of the article's tags won the race.", exception);
        }
    }

    /// <summary>
    /// Deletes an article: 401 without a caller, 403 without <c>Conduit.Articles.Delete</c>. Another's article only when <paramref name="allowModeration"/> (the native Delete) and the caller holds
    /// <c>Conduit.Articles.Moderate</c>; otherwise 403. Its tags, comments and favorites go with it (the foreign keys cascade in the database).
    /// </summary>
    public async Task DeleteAsync(Article entity, bool allowModeration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        await _permissions.RequireAsync(caller, ConduitPermissions.ArticlesDelete, cancellationToken).ConfigureAwait(false);
        if (entity.AuthorId != caller.Id && !(allowModeration && await _permissions.HasAsync(caller, ConduitPermissions.ArticlesModerate, cancellationToken).ConfigureAwait(false)))
        {
            throw EolentException.Forbidden();
        }

        _store.Remove(entity);
        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The RealWorld list: newest first, filtered, paged by offset, with the total. An unknown author or favoriting account matches nothing.</summary>
    public async Task<ArticleViewSlice> ListAsync(ArticleFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var (offset, limit) = Paging(filter.Offset, filter.Limit);
        Guid? authorId = null;
        if (filter.Author is not null)
        {
            var author = await _accounts.FindByUsernameAsync(filter.Author, cancellationToken).ConfigureAwait(false);
            if (author is null)
            {
                return new ArticleViewSlice([], 0);
            }

            authorId = author.Id;
        }

        Guid? favoritedBy = null;
        if (filter.Favorited is not null)
        {
            var account = await _accounts.FindByUsernameAsync(filter.Favorited, cancellationToken).ConfigureAwait(false);
            if (account is null)
            {
                return new ArticleViewSlice([], 0);
            }

            favoritedBy = account.Id;
        }

        var slice = await _store.QueryAsync(new ArticleQuery { Tag = filter.Tag, AuthorId = authorId, FavoritedBy = favoritedBy, Offset = offset, Limit = limit }, cancellationToken).ConfigureAwait(false);
        return new ArticleViewSlice(await ViewManyAsync(slice.Items, cancellationToken).ConfigureAwait(false), slice.Total);
    }

    /// <summary>
    /// The caller favorites the article: 401 without a caller. Repeating it changes nothing (one row per pair). A concurrent favorite of the same pair that commits first makes this one a lost race
    /// (<see cref="ConcurrencyConflictException"/>): the caller repeats the use case (<c>ConflictRetry</c>), and the next attempt finds the row and does nothing. No permission beyond being an account: a favorite
    /// changes only the caller's own relation (as a follow does).
    /// </summary>
    public async Task<ArticleView> FavoriteAsync(Article entity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        if (await _favorites.FindAsync(entity.Id, caller.Id, cancellationToken).ConfigureAwait(false) is null)
        {
            _favorites.Add(new Favorite { Id = _ids.NewId(), ArticleId = entity.Id, AccountId = caller.Id, CreatedAt = _time.GetUtcNow() });
            try
            {
                await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (UniqueViolationException exception) when (exception.ConstraintName?.Contains("favorites", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new ConcurrencyConflictException("A concurrent favorite of the same article by the same account won the race.", exception);
            }
        }

        return await ViewAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The caller no longer favorites the article: 401 without a caller. Repeating it changes nothing; a concurrent unfavorite is a lost race that the caller repeats.</summary>
    public async Task<ArticleView> UnfavoriteAsync(Article entity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        var favorite = await _favorites.FindAsync(entity.Id, caller.Id, cancellationToken).ConfigureAwait(false);
        if (favorite is not null)
        {
            _favorites.Remove(favorite);
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return await ViewAsync(entity, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The feed: the articles of the accounts the caller follows, newest first, paged by offset; 401 without a caller.</summary>
    public async Task<ArticleViewSlice> FeedAsync(int? offset, int? limit, CancellationToken cancellationToken)
    {
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        var (skip, take) = Paging(offset, limit);
        var slice = await _store.QueryAsync(new ArticleQuery { FollowedBy = caller.Id, Offset = skip, Limit = take }, cancellationToken).ConfigureAwait(false);
        return new ArticleViewSlice(await ViewManyAsync(slice.Items, cancellationToken).ConfigureAwait(false), slice.Total);
    }

    /// <summary>Every tag in use, the most used first.</summary>
    public Task<IReadOnlyList<string>> TagsAsync(CancellationToken cancellationToken) => _tags.AllAsync(cancellationToken);

    /// <summary>The view of one article for the caller.</summary>
    public async Task<ArticleView> ViewAsync(Article entity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return (await ViewManyAsync([entity], cancellationToken).ConfigureAwait(false))[0];
    }

    /// <summary>The views of articles for the caller, in the same order, with a fixed number of queries (authors, follows, tags, favorite counts, the caller's favorites).</summary>
    public async Task<IReadOnlyList<ArticleView>> ViewManyAsync(IReadOnlyList<Article> articles, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(articles);
        if (articles.Count == 0)
        {
            return [];
        }

        var authorIds = articles.Select(static a => a.AuthorId).Distinct().ToList();
        var authors = (await _accounts.GetManyAsync(authorIds, cancellationToken).ConfigureAwait(false)).ToDictionary(static a => a.Id);
        var caller = _caller.Current;
        IReadOnlySet<Guid> followed = caller is null
            ? new HashSet<Guid>()
            : await _follows.FollowedAmongAsync(caller.Id, [.. authorIds.Where(id => id != caller.Id)], cancellationToken).ConfigureAwait(false);
        var articleIds = articles.Select(static a => a.Id).ToList();
        var tags = await _tags.TagsOfAsync(articleIds, cancellationToken).ConfigureAwait(false);
        var counts = await _favorites.CountsAsync(articleIds, cancellationToken).ConfigureAwait(false);
        IReadOnlySet<Guid> favorited = caller is null
            ? new HashSet<Guid>()
            : await _favorites.FavoritedAmongAsync(caller.Id, articleIds, cancellationToken).ConfigureAwait(false);
        return
        [
            .. articles.Select(a =>
            {
                var author = authors.TryGetValue(a.AuthorId, out var found) ? found : throw new InvalidOperationException("An article's author does not exist.");
                return new ArticleView(
                    a,
                    tags.TryGetValue(a.Id, out var list) ? list : [],
                    new Profile(author.Id, author.Username, author.Bio, author.Image, followed.Contains(author.Id)),
                    Favorited: favorited.Contains(a.Id),
                    FavoritesCount: counts.TryGetValue(a.Id, out var count) ? count : 0);
            }),
        ];
    }

    /// <summary>How many rows the current tenant has.</summary>
    public Task<int> CountAsync(CancellationToken cancellationToken) => _store.CountAsync(cancellationToken);

    /// <summary>A page of the native list (keyset).</summary>
    public Task<ArticlePage> ListAsync(int limit, ArticlePosition? after, CancellationToken cancellationToken)
        => _store.ListAsync(limit, after, cancellationToken);

    /// <inheritdoc />
    public async Task<ArticleInfo?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _store.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return entity is null ? null : Info(entity);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ArticleInfo>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ids.Count, IArticleLookup.MaxItems);
        var found = await _store.GetManyAsync(ids, cancellationToken).ConfigureAwait(false);
        return [.. found.Select(Info)];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ArticleInfo>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, IArticleLookup.MaxItems);
        var found = await _store.SearchAsync(text, limit, cancellationToken).ConfigureAwait(false);
        return [.. found.Select(Info)];
    }

    private static ArticleInfo Info(Article entity) => new(entity.Id, entity.Title);

    private static (int Offset, int Limit) Paging(int? offset, int? limit)
    {
        var items = new List<ValidationItem>();
        if (offset is < 0)
        {
            items.Add(ValidationItem.InvalidParameter("offset"));
        }

        if (limit is < 1)
        {
            items.Add(ValidationItem.InvalidParameter("limit"));
        }

        AccountRules.ThrowIfAny(items);
        return (offset ?? 0, Math.Min(limit ?? DefaultLimit, MaxLimit));
    }

    // The tags become exactly `tags`, in that order: rows that stay keep their id (their position may change), the others are removed or added. True when anything changed.
    private async Task<bool> ReplaceTagsAsync(Guid articleId, IReadOnlyList<string> tags, CancellationToken cancellationToken)
    {
        var existing = await _tags.ForArticleAsync(articleId, cancellationToken).ConfigureAwait(false);
        var changed = false;
        foreach (var row in existing.Where(r => !tags.Contains(r.Tag, StringComparer.Ordinal)))
        {
            _tags.Remove(row);
            changed = true;
        }

        for (var i = 0; i < tags.Count; i++)
        {
            var row = existing.FirstOrDefault(r => string.Equals(r.Tag, tags[i], StringComparison.Ordinal));
            if (row is null)
            {
                _tags.Add(new ArticleTag { Id = _ids.NewId(), ArticleId = articleId, Tag = tags[i], Position = i });
                changed = true;
            }
            else if (row.Position != i)
            {
                row.Position = i;
                changed = true;
            }
        }

        return changed;
    }
}
