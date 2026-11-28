using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Data;
using Microsoft.EntityFrameworkCore;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Infrastructure;

/// <summary>The read side of the RealWorld surface over the application's context. Every set is filtered by the current tenant; counts are queries, not stored counters.</summary>
public sealed class ConduitReader : IConduitReader
{
    private readonly EolentDbContext _context;

    /// <summary>Creates the reader.</summary>
    public ConduitReader(EolentDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    private IQueryable<Account> Accounts => _context.Set<Account>().AsNoTracking();

    private IQueryable<Article> Articles => _context.Set<Article>().AsNoTracking();

    /// <inheritdoc />
    public async Task<ProfileView?> GetProfileAsync(string username, Guid? viewer, CancellationToken cancellationToken)
    {
        var account = await Accounts.Where(e => e.Username == username).Select(static e => new { e.Id, e.Username, e.Bio, e.Image }).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return null;
        }

        var following = viewer is { } me && await _context.Set<Follow>().AnyAsync(f => f.FollowerId == me && f.FolloweeId == account.Id, cancellationToken).ConfigureAwait(false);
        return new ProfileView(account.Username, account.Bio, account.Image, following);
    }

    /// <inheritdoc />
    public async Task<ArticleView?> GetArticleAsync(Guid articleId, Guid? viewer, CancellationToken cancellationToken)
    {
        var rows = await Articles.Where(e => e.Id == articleId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var views = await ViewsAsync(rows, viewer, cancellationToken).ConfigureAwait(false);
        return views.Count == 0 ? null : views[0];
    }

    /// <inheritdoc />
    public async Task<ArticleViewPage> ListArticlesAsync(ArticleQuery query, Guid? viewer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var items = Articles;
        if (!string.IsNullOrEmpty(query.Tag))
        {
            var tag = query.Tag;
            items = items.Where(a => _context.Set<ArticleTag>().Any(t => t.ArticleId == a.Id && t.Name == tag));
        }

        if (!string.IsNullOrEmpty(query.Author))
        {
            var author = query.Author;
            items = items.Where(a => Accounts.Any(u => u.Id == a.AuthorId && u.Username == author));
        }

        if (!string.IsNullOrEmpty(query.Favorited))
        {
            var fan = query.Favorited;
            items = items.Where(a => _context.Set<Favorite>().Any(f => f.ArticleId == a.Id && Accounts.Any(u => u.Id == f.AccountId && u.Username == fan)));
        }

        return await PageAsync(items, query.Offset, query.Limit, viewer, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<ArticleViewPage> FeedAsync(Guid viewer, int offset, int limit, CancellationToken cancellationToken)
    {
        var items = Articles.Where(a => _context.Set<Follow>().Any(f => f.FollowerId == viewer && f.FolloweeId == a.AuthorId));
        return PageAsync(items, offset, limit, viewer, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CommentView>> ListCommentsAsync(Guid articleId, Guid? viewer, CancellationToken cancellationToken)
    {
        var rows = await _context.Set<Comment>().AsNoTracking().Where(e => e.ArticleId == articleId)
            .OrderByDescending(static e => e.CreatedAt).ThenByDescending(static e => e.Number)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return await CommentViewsAsync(rows, viewer, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<CommentView?> GetCommentAsync(Guid commentId, Guid? viewer, CancellationToken cancellationToken)
    {
        var rows = await _context.Set<Comment>().AsNoTracking().Where(e => e.Id == commentId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var views = await CommentViewsAsync(rows, viewer, cancellationToken).ConfigureAwait(false);
        return views.Count == 0 ? null : views[0];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> TagsAsync(CancellationToken cancellationToken)
        => await _context.Set<ArticleTag>().AsNoTracking()
            .GroupBy(static t => t.Name)
            .OrderByDescending(static g => g.Count()).ThenBy(static g => g.Key)
            .Select(static g => g.Key)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    private async Task<ArticleViewPage> PageAsync(IQueryable<Article> items, int offset, int limit, Guid? viewer, CancellationToken cancellationToken)
    {
        var total = await items.CountAsync(cancellationToken).ConfigureAwait(false);
        var rows = await items.OrderByDescending(static e => e.CreatedAt).ThenByDescending(static e => e.Id)
            .Skip(offset).Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new ArticleViewPage(await ViewsAsync(rows, viewer, cancellationToken).ConfigureAwait(false), total);
    }

    private async Task<IReadOnlyList<ArticleView>> ViewsAsync(List<Article> rows, Guid? viewer, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(static r => r.Id).ToList();
        var tags = (await _context.Set<ArticleTag>().AsNoTracking().Where(t => ids.Contains(t.ArticleId)).ToListAsync(cancellationToken).ConfigureAwait(false))
            .GroupBy(static t => t.ArticleId)
            .ToDictionary(static g => g.Key, static g => (IReadOnlyList<string>)[.. g.OrderBy(static t => t.Position).Select(static t => t.Name)]);
        var counts = await _context.Set<Favorite>().AsNoTracking().Where(f => ids.Contains(f.ArticleId))
            .GroupBy(static f => f.ArticleId).Select(static g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(static g => g.Key, static g => g.Count, cancellationToken).ConfigureAwait(false);
        var favorited = new HashSet<Guid>();
        if (viewer is { } me)
        {
            favorited = [.. await _context.Set<Favorite>().AsNoTracking().Where(f => f.AccountId == me && ids.Contains(f.ArticleId)).Select(static f => f.ArticleId).ToListAsync(cancellationToken).ConfigureAwait(false)];
        }

        var authors = await ProfilesAsync(rows.Select(static r => r.AuthorId).Distinct().ToList(), viewer, cancellationToken).ConfigureAwait(false);
        return [.. rows.Where(r => authors.ContainsKey(r.AuthorId)).Select(r => new ArticleView(
            r.Id, r.Slug, r.Title, r.Description, r.Body, tags.GetValueOrDefault(r.Id) ?? [], r.CreatedAt, r.UpdatedAt,
            favorited.Contains(r.Id), counts.GetValueOrDefault(r.Id), authors[r.AuthorId]))];
    }

    private async Task<IReadOnlyList<CommentView>> CommentViewsAsync(List<Comment> rows, Guid? viewer, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var authors = await ProfilesAsync(rows.Select(static r => r.AuthorId).Distinct().ToList(), viewer, cancellationToken).ConfigureAwait(false);
        return [.. rows.Where(r => authors.ContainsKey(r.AuthorId)).Select(r => new CommentView(r.Id, r.Number, r.Body, r.CreatedAt, r.UpdatedAt, authors[r.AuthorId]))];
    }

    private async Task<Dictionary<Guid, ProfileView>> ProfilesAsync(List<Guid> ids, Guid? viewer, CancellationToken cancellationToken)
    {
        var accounts = await Accounts.Where(a => ids.Contains(a.Id)).Select(static a => new { a.Id, a.Username, a.Bio, a.Image }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var following = new HashSet<Guid>();
        if (viewer is { } me)
        {
            following = [.. await _context.Set<Follow>().AsNoTracking().Where(f => f.FollowerId == me && ids.Contains(f.FolloweeId)).Select(static f => f.FolloweeId).ToListAsync(cancellationToken).ConfigureAwait(false)];
        }

        return accounts.ToDictionary(static a => a.Id, a => new ProfileView(a.Username, a.Bio, a.Image, following.Contains(a.Id)));
    }
}
