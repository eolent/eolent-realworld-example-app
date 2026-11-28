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

/// <summary>The tables of the Article, its tags and its favorites.</summary>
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
            entity.Property(static e => e.Slug).HasMaxLength(ConduitRules.SlugLength).IsRequired();
            entity.Property(static e => e.Title).HasMaxLength(CreateArticleValidator.TitleLength).IsRequired();
            entity.Property(static e => e.Description).HasMaxLength(CreateArticleValidator.DescriptionLength).IsRequired();
            entity.Property(static e => e.Body).HasMaxLength(CreateArticleValidator.BodyLength).IsRequired();
            entity.HasOne<Account>().WithMany().HasForeignKey(static e => e.AuthorId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(static e => new { e.TenantId, e.Slug }).IsUnique();
            entity.HasIndex(static e => new { e.TenantId, e.CreatedAt });
            entity.HasIndex(static e => new { e.AuthorId, e.CreatedAt });
        });
        modelBuilder.Entity<ArticleTag>(entity =>
        {
            entity.ToTable("conduit_article_tags");
            entity.HasKey(static e => e.Id);
            entity.Property(static e => e.Id).ValueGeneratedNever();
            entity.Property(static e => e.Name).HasMaxLength(ConduitRules.TagLength).IsRequired();
            entity.HasOne<Article>().WithMany().HasForeignKey(static e => e.ArticleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(static e => new { e.ArticleId, e.Position });
            entity.HasIndex(static e => new { e.TenantId, e.Name });
        });
        modelBuilder.Entity<Favorite>(entity =>
        {
            entity.ToTable("conduit_favorites");
            entity.HasKey(static e => new { e.AccountId, e.ArticleId });
            entity.HasOne<Account>().WithMany().HasForeignKey(static e => e.AccountId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Article>().WithMany().HasForeignKey(static e => e.ArticleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(static e => e.ArticleId);
        });
    }
}

/// <summary>Reads and adds rows through the application's context: the tenant filter of the data layer decides what exists.</summary>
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
    public Task<Article?> GetBySlugAsync(string slug, CancellationToken cancellationToken)
        => _context.Set<Article>().SingleOrDefaultAsync(e => e.Slug == slug, cancellationToken);

    /// <inheritdoc />
    public Task<bool> SlugExistsAsync(string slug, CancellationToken cancellationToken)
        => _context.Set<Article>().AnyAsync(e => e.Slug == slug, cancellationToken);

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

    /// <inheritdoc />
    public async Task<IReadOnlyList<ArticleTag>> GetTagsAsync(Guid articleId, CancellationToken cancellationToken)
        => await _context.Set<ArticleTag>().Where(e => e.ArticleId == articleId).OrderBy(static e => e.Position).ToListAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public void AddTag(ArticleTag tag) => _context.Set<ArticleTag>().Add(tag);

    /// <inheritdoc />
    public void RemoveTags(IEnumerable<ArticleTag> tags) => _context.Set<ArticleTag>().RemoveRange(tags);

    /// <inheritdoc />
    public Task<Favorite?> GetFavoriteAsync(Guid accountId, Guid articleId, CancellationToken cancellationToken)
        => _context.Set<Favorite>().SingleOrDefaultAsync(e => e.AccountId == accountId && e.ArticleId == articleId, cancellationToken);

    /// <inheritdoc />
    public void AddFavorite(Favorite favorite) => _context.Set<Favorite>().Add(favorite);

    /// <inheritdoc />
    public void RemoveFavorite(Favorite favorite) => _context.Set<Favorite>().Remove(favorite);
}
