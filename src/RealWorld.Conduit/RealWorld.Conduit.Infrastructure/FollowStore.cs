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

/// <summary>The join table of follows: one row per (tenant, follower, followee), both ends accounts of this module (a foreign key inside the module).</summary>
public sealed class FollowModel : IModuleModel
{
    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Follow>(entity =>
        {
            entity.ToTable("conduit_follows");
            entity.HasKey(static e => e.Id);
            entity.Property(static e => e.Id).ValueGeneratedNever();
            entity.HasIndex(static e => new { e.TenantId, e.FollowerId, e.FolloweeId }).IsUnique().HasDatabaseName("ux_conduit_follows_pair");

            // The feed (a later stage) reads by follower; "who follows this account" reads by followee.
            entity.HasIndex(static e => new { e.TenantId, e.FolloweeId });
            entity.HasOne<Account>().WithMany().HasForeignKey(static e => e.FollowerId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Account>().WithMany().HasForeignKey(static e => e.FolloweeId).OnDelete(DeleteBehavior.Cascade);
            entity.ToTable(static t => t.HasCheckConstraint("ck_conduit_follows_not_self", "\"FollowerId\" <> \"FolloweeId\""));
        });
    }
}

/// <summary>Reads and writes follows through the application's context; the tenant filter decides what exists.</summary>
public sealed class EfFollowStore : IFollowStore
{
    private readonly EolentDbContext _context;

    /// <summary>Creates the store; it lives as long as the request.</summary>
    public EfFollowStore(EolentDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public Task<bool> ExistsAsync(Guid followerId, Guid followeeId, CancellationToken cancellationToken)
        => _context.Set<Follow>().AnyAsync(e => e.FollowerId == followerId && e.FolloweeId == followeeId, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlySet<Guid>> FollowedAmongAsync(Guid followerId, IReadOnlyCollection<Guid> followeeIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(followeeIds);
        if (followeeIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        var wanted = followeeIds.ToList();
        var found = await _context.Set<Follow>().AsNoTracking().Where(e => e.FollowerId == followerId && wanted.Contains(e.FolloweeId)).Select(static e => e.FolloweeId).ToListAsync(cancellationToken).ConfigureAwait(false);
        return found.ToHashSet();
    }

    /// <inheritdoc />
    public Task<Follow?> FindAsync(Guid followerId, Guid followeeId, CancellationToken cancellationToken)
        => _context.Set<Follow>().SingleOrDefaultAsync(e => e.FollowerId == followerId && e.FolloweeId == followeeId, cancellationToken);

    /// <inheritdoc />
    public void Add(Follow follow)
    {
        ArgumentNullException.ThrowIfNull(follow);
        _context.Set<Follow>().Add(follow);
    }

    /// <inheritdoc />
    public void Remove(Follow follow)
    {
        ArgumentNullException.ThrowIfNull(follow);
        _context.Set<Follow>().Remove(follow);
    }
}
