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

/// <summary>The table of the Comment. Its number comes from a database sequence: the integer id of the RealWorld surface.</summary>
public sealed class CommentModel : IModuleModel
{
    /// <summary>The sequence of the comment numbers.</summary>
    public const string NumberSequence = "conduit_comment_numbers";

    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasSequence<long>(NumberSequence);
        modelBuilder.Entity<Comment>(entity =>
        {
            entity.ToTable("conduit_comments");
            entity.HasKey(static e => e.Id);
            entity.Property(static e => e.Id).ValueGeneratedNever();
            entity.Property(static e => e.Number).HasDefaultValueSql($"nextval('{NumberSequence}')").ValueGeneratedOnAdd();
            entity.Property(static e => e.Body).HasMaxLength(CreateCommentValidator.BodyLength).IsRequired();
            entity.HasOne<Article>().WithMany().HasForeignKey(static e => e.ArticleId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Account>().WithMany().HasForeignKey(static e => e.AuthorId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(static e => e.Number).IsUnique();
            entity.HasIndex(static e => new { e.ArticleId, e.CreatedAt });
            entity.HasIndex(static e => new { e.TenantId, e.CreatedAt });
        });
    }
}

/// <summary>Reads and adds rows through the application's context: the tenant filter of the data layer decides what exists.</summary>
public sealed class EfCommentStore : ICommentStore
{
    private readonly EolentDbContext _context;

    /// <summary>Creates the store; it lives as long as the request.</summary>
    public EfCommentStore(EolentDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public Task<Comment?> GetAsync(Guid id, CancellationToken cancellationToken)
        => _context.Set<Comment>().SingleOrDefaultAsync(e => e.Id == id, cancellationToken);

    /// <inheritdoc />
    public Task<Comment?> GetByNumberAsync(Guid articleId, long number, CancellationToken cancellationToken)
        => _context.Set<Comment>().SingleOrDefaultAsync(e => e.ArticleId == articleId && e.Number == number, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Comment>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var wanted = ids.ToList();
        return await _context.Set<Comment>().AsNoTracking().Where(e => wanted.Contains(e.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Comment>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        return await _context.Set<Comment>().AsNoTracking()
            .Where(e => e.Body.Contains(text))
            .OrderBy(static e => e.CreatedAt).ThenBy(static e => e.Id)
            .Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<CommentPage> ListAsync(int limit, CommentPosition? after, CancellationToken cancellationToken)
    {
        IQueryable<Comment> items = _context.Set<Comment>().AsNoTracking();
        if (after is not null)
        {
            var (at, id) = (after.CreatedAt, after.Id);
            items = items.Where(e => e.CreatedAt < at || (e.CreatedAt == at && e.Id.CompareTo(id) < 0));
        }

        var rows = await items.OrderByDescending(static e => e.CreatedAt).ThenByDescending(static e => e.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new CommentPage(rows.Take(limit).ToList(), rows.Count > limit);
    }

    /// <inheritdoc />
    public Task<int> CountAsync(CancellationToken cancellationToken) => _context.Set<Comment>().CountAsync(cancellationToken);

    /// <inheritdoc />
    public void Add(Comment entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _context.Set<Comment>().Add(entity);
    }

    /// <inheritdoc />
    public void Remove(Comment entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _context.Set<Comment>().Remove(entity);
    }
}
