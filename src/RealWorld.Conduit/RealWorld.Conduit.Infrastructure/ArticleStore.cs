using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Data;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;
using Microsoft.EntityFrameworkCore;

namespace RealWorld.Conduit.Infrastructure;

/// <summary>The table of the Article. The application's migrations create it from the combined model (modules ship no migrations).</summary>
public sealed class ArticleModel : IModuleModel
{
    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Article>(entity =>
        {
            entity.ToTable("conduit_articles");
            entity.HasKey(static e => e.Id);
            entity.Property(static e => e.Id).ValueGeneratedNever();
            entity.Property(static e => e.Slug).HasMaxLength(ArticleRules.SlugLength).IsRequired();
            entity.Property(static e => e.Title).HasMaxLength(ArticleRules.TitleLength).IsRequired();
            entity.Property(static e => e.Description).HasMaxLength(ArticleRules.DescriptionLength).IsRequired();
            entity.Property(static e => e.Body).HasMaxLength(ArticleRules.BodyLength).IsRequired();
            entity.HasIndex(static e => new { e.TenantId, e.Slug }).IsUnique().HasDatabaseName("ux_conduit_articles_slug");
            entity.HasIndex(static e => new { e.TenantId, e.CreatedAt });

            // The list by author and the feed (authors the caller follows) read by author, newest first.
            entity.HasIndex(static e => new { e.TenantId, e.AuthorId, e.CreatedAt });
            entity.HasOne<Account>().WithMany().HasForeignKey(static e => e.AuthorId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>The join table of the tags of articles: one row per (tenant, article, tag) with its position; the rows go with their article.</summary>
public sealed class ArticleTagModel : IModuleModel
{
    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<ArticleTag>(entity =>
        {
            entity.ToTable("conduit_article_tags");
            entity.HasKey(static e => e.Id);
            entity.Property(static e => e.Id).ValueGeneratedNever();
            entity.Property(static e => e.Tag).HasMaxLength(ArticleRules.TagLength).IsRequired();
            entity.HasIndex(static e => new { e.TenantId, e.ArticleId, e.Tag }).IsUnique().HasDatabaseName("ux_conduit_article_tags_pair");

            // The list by tag and the list of tags read by tag.
            entity.HasIndex(static e => new { e.TenantId, e.Tag });
            entity.HasOne<Article>().WithMany().HasForeignKey(static e => e.ArticleId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Reads and writes articles through the application's context: the tenant filter of the data layer decides what exists (in the subqueries of tags and follows too).</summary>
public sealed class EfArticleStore : IArticleStore
{
    private readonly EolentDbContext _context;

    /// <summary>Creates the store; it lives as long as the request.</summary>
    public EfArticleStore(EolentDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public Task<Article?> GetAsync(Guid id, CancellationToken cancellationToken)
        => _context.Set<Article>().SingleOrDefaultAsync(e => e.Id == id, cancellationToken);

    /// <inheritdoc />
    public Task<Article?> FindBySlugAsync(string slug, CancellationToken cancellationToken)
        => _context.Set<Article>().SingleOrDefaultAsync(e => e.Slug == slug, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Article>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var wanted = ids.ToList();
        return await _context.Set<Article>().AsNoTracking().Where(e => wanted.Contains(e.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Article>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        return await _context.Set<Article>().AsNoTracking()
            .Where(e => e.Title.Contains(text))
            .OrderBy(static e => e.Title).ThenBy(static e => e.Id)
            .Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ArticlePage> ListAsync(int limit, ArticlePosition? after, CancellationToken cancellationToken)
    {
        // Keyset paging: stable under inserts, no offset to skip. The id breaks ties between items of the same instant.
        IQueryable<Article> items = _context.Set<Article>().AsNoTracking();
        if (after is not null)
        {
            var (at, id) = (after.CreatedAt, after.Id);
            items = items.Where(e => e.CreatedAt < at || (e.CreatedAt == at && e.Id.CompareTo(id) < 0));
        }

        var rows = await items.OrderByDescending(static e => e.CreatedAt).ThenByDescending(static e => e.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new ArticlePage(rows.Take(limit).ToList(), rows.Count > limit);
    }

    /// <inheritdoc />
    public async Task<ArticleSlice> QueryAsync(ArticleQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        IQueryable<Article> items = _context.Set<Article>().AsNoTracking();
        if (query.Tag is { } tag)
        {
            items = items.Where(a => _context.Set<ArticleTag>().Any(t => t.ArticleId == a.Id && t.Tag == tag));
        }

        if (query.AuthorId is { } author)
        {
            items = items.Where(a => a.AuthorId == author);
        }

        if (query.FollowedBy is { } follower)
        {
            items = items.Where(a => _context.Set<Follow>().Any(f => f.FollowerId == follower && f.FolloweeId == a.AuthorId));
        }

        if (query.FavoritedBy is { } account)
        {
            items = items.Where(a => _context.Set<Favorite>().Any(f => f.AccountId == account && f.ArticleId == a.Id));
        }

        var total = await items.CountAsync(cancellationToken).ConfigureAwait(false);
        var rows = total <= query.Offset
            ? []
            : await items.OrderByDescending(static e => e.CreatedAt).ThenByDescending(static e => e.Id)
                .Skip(query.Offset).Take(query.Limit)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new ArticleSlice(rows, total);
    }

    /// <inheritdoc />
    public Task<int> CountAsync(CancellationToken cancellationToken) => _context.Set<Article>().CountAsync(cancellationToken);

    /// <inheritdoc />
    public void Add(Article entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _context.Set<Article>().Add(entity);
    }

    /// <inheritdoc />
    public void Remove(Article entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _context.Set<Article>().Remove(entity);
    }
}

/// <summary>Reads and writes the tags of articles through the application's context.</summary>
public sealed class EfArticleTagStore : IArticleTagStore
{
    private readonly EolentDbContext _context;

    /// <summary>Creates the store; it lives as long as the request.</summary>
    public EfArticleTagStore(EolentDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ArticleTag>> ForArticleAsync(Guid articleId, CancellationToken cancellationToken)
        => await _context.Set<ArticleTag>().Where(t => t.ArticleId == articleId).OrderBy(static t => t.Position).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> TagsOfAsync(IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(articleIds);
        var wanted = articleIds.ToList();
        var rows = await _context.Set<ArticleTag>().AsNoTracking()
            .Where(t => wanted.Contains(t.ArticleId))
            .OrderBy(static t => t.ArticleId).ThenBy(static t => t.Position)
            .Select(static t => new { t.ArticleId, t.Tag })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.GroupBy(static r => r.ArticleId).ToDictionary(static g => g.Key, static g => (IReadOnlyList<string>)[.. g.Select(static r => r.Tag)]);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> AllAsync(CancellationToken cancellationToken)
        => await _context.Set<ArticleTag>().AsNoTracking()
            .GroupBy(static t => t.Tag)
            .OrderByDescending(static g => g.Count()).ThenBy(static g => g.Key)
            .Select(static g => g.Key)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public void Add(ArticleTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        _context.Set<ArticleTag>().Add(tag);
    }

    /// <inheritdoc />
    public void Remove(ArticleTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        _context.Set<ArticleTag>().Remove(tag);
    }
}
