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

/// <summary>The join table of favorites: one row per (tenant, article, account); the rows go with their article or account (foreign keys inside the module).</summary>
public sealed class FavoriteModel : IModuleModel
{
    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Favorite>(entity =>
        {
            entity.ToTable("conduit_favorites");
            entity.HasKey(static e => e.Id);
            entity.Property(static e => e.Id).ValueGeneratedNever();

            // The pair is unique (a concurrent second favorite fails here); the count of an article reads by article, which this index leads with.
            entity.HasIndex(static e => new { e.TenantId, e.ArticleId, e.AccountId }).IsUnique().HasDatabaseName("ux_conduit_favorites_pair");

            // The list filtered by the account that favorited.
            entity.HasIndex(static e => new { e.TenantId, e.AccountId });
            entity.HasOne<Article>().WithMany().HasForeignKey(static e => e.ArticleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Account>().WithMany().HasForeignKey(static e => e.AccountId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Reads and writes favorites through the application's context; the tenant filter decides what exists.</summary>
public sealed class EfFavoriteStore : IFavoriteStore
{
    private readonly EolentDbContext _context;

    /// <summary>Creates the store; it lives as long as the request.</summary>
    public EfFavoriteStore(EolentDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public Task<Favorite?> FindAsync(Guid articleId, Guid accountId, CancellationToken cancellationToken)
        => _context.Set<Favorite>().SingleOrDefaultAsync(e => e.ArticleId == articleId && e.AccountId == accountId, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, int>> CountsAsync(IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(articleIds);
        if (articleIds.Count == 0)
        {
            return new Dictionary<Guid, int>();
        }

        var wanted = articleIds.ToList();
        var rows = await _context.Set<Favorite>().AsNoTracking()
            .Where(e => wanted.Contains(e.ArticleId))
            .GroupBy(static e => e.ArticleId)
            .Select(static g => new { ArticleId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.ToDictionary(static r => r.ArticleId, static r => r.Count);
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<Guid>> FavoritedAmongAsync(Guid accountId, IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(articleIds);
        if (articleIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var wanted = articleIds.ToList();
        var found = await _context.Set<Favorite>().AsNoTracking()
            .Where(e => e.AccountId == accountId && wanted.Contains(e.ArticleId))
            .Select(static e => e.ArticleId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return found.ToHashSet();
    }

    /// <inheritdoc />
    public void Add(Favorite favorite)
    {
        ArgumentNullException.ThrowIfNull(favorite);
        _context.Set<Favorite>().Add(favorite);
    }

    /// <inheritdoc />
    public void Remove(Favorite favorite)
    {
        ArgumentNullException.ThrowIfNull(favorite);
        _context.Set<Favorite>().Remove(favorite);
    }
}
