using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Data;
using Eolent.Kernel.Errors;
using Microsoft.EntityFrameworkCore;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Infrastructure;

/// <summary>The table of the Account and of the follow relation. The application's migrations create them from the combined model (modules ship no migrations).</summary>
public sealed class AccountModel : IModuleModel
{
    /// <inheritdoc />
    public void Configure(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Account>(entity =>
        {
            entity.ToTable("conduit_accounts");
            entity.HasKey(static e => e.Id);
            entity.Property(static e => e.Id).ValueGeneratedNever();
            entity.Property(static e => e.Username).HasMaxLength(UpdateAccountValidator.UsernameLength).IsRequired();
            entity.Property(static e => e.Email).HasMaxLength(UpdateAccountValidator.EmailLength).IsRequired();
            entity.Property(static e => e.Bio).HasMaxLength(UpdateAccountValidator.BioLength);
            entity.Property(static e => e.Image).HasMaxLength(UpdateAccountValidator.ImageLength);
            entity.Property(static e => e.PasswordHash).HasMaxLength(200).IsRequired();
            entity.HasIndex(static e => new { e.TenantId, e.Username }).IsUnique();
            entity.HasIndex(static e => new { e.TenantId, e.Email }).IsUnique();
            entity.HasIndex(static e => new { e.TenantId, e.CreatedAt });
            entity.HasIndex(static e => new { e.TenantId, e.IsModerator });
        });
        modelBuilder.Entity<Follow>(entity =>
        {
            entity.ToTable("conduit_follows");
            entity.HasKey(static e => new { e.FollowerId, e.FolloweeId });
            entity.HasOne<Account>().WithMany().HasForeignKey(static e => e.FollowerId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Account>().WithMany().HasForeignKey(static e => e.FolloweeId).OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(static e => e.FolloweeId);
        });
    }
}

/// <summary>Reads and adds rows through the application's context: the tenant filter of the data layer decides what exists.</summary>
public sealed class EfAccountStore : IAccountStore
{
    private readonly EolentDbContext _context;

    /// <summary>Creates the store; it lives as long as the request.</summary>
    public EfAccountStore(EolentDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken)
        => _context.Set<Account>().SingleOrDefaultAsync(e => e.Id == id, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Account>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var wanted = ids.ToList();
        return await _context.Set<Account>().AsNoTracking().Where(e => wanted.Contains(e.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Account>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        return await _context.Set<Account>().AsNoTracking()
            .Where(e => e.Username.Contains(text))
            .OrderBy(static e => e.Username).ThenBy(static e => e.Id)
            .Take(limit)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AccountPage> ListAsync(int limit, AccountPosition? after, CancellationToken cancellationToken)
    {
        IQueryable<Account> items = _context.Set<Account>().AsNoTracking();
        if (after is not null)
        {
            var (at, id) = (after.CreatedAt, after.Id);
            items = items.Where(e => e.CreatedAt < at || (e.CreatedAt == at && e.Id.CompareTo(id) < 0));
        }

        var rows = await items.OrderByDescending(static e => e.CreatedAt).ThenByDescending(static e => e.Id)
            .Take(limit + 1)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new AccountPage(rows.Take(limit).ToList(), rows.Count > limit);
    }

    /// <inheritdoc />
    public Task<int> CountAsync(CancellationToken cancellationToken) => _context.Set<Account>().CountAsync(cancellationToken);

    /// <inheritdoc />
    public void Add(Account entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _context.Set<Account>().Add(entity);
    }

    /// <inheritdoc />
    public Task<Account?> FindByUsernameAsync(string username, CancellationToken cancellationToken)
        => _context.Set<Account>().SingleOrDefaultAsync(e => e.Username == username, cancellationToken);

    /// <inheritdoc />
    public Task<Account?> FindByEmailAsync(string email, CancellationToken cancellationToken)
        => _context.Set<Account>().SingleOrDefaultAsync(e => e.Email == email, cancellationToken);

    /// <inheritdoc />
    public Task<bool?> GetModeratorFlagAsync(Guid id, CancellationToken cancellationToken)
        => _context.Set<Account>().AsNoTracking().Where(e => e.Id == id).Select(static e => (bool?)e.IsModerator).SingleOrDefaultAsync(cancellationToken);

    /// <inheritdoc />
    public Task<int> CountModeratorsAsync(CancellationToken cancellationToken) => _context.Set<Account>().CountAsync(static e => e.IsModerator, cancellationToken);

    /// <inheritdoc />
    public async Task RunSerializableAsync(Func<Task> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            // One attempt only: a serialization failure goes to the kernel's ConflictRetry, which runs the use case again in a new unit of work.
            var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                try
                {
                    await work().ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (DataErrors.IsSerializationFailure(exception))
                {
                    throw new ConcurrencyConflictException("The serializable transaction lost a race.", exception);
                }
            }
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<Follow?> GetFollowAsync(Guid followerId, Guid followeeId, CancellationToken cancellationToken)
        => _context.Set<Follow>().SingleOrDefaultAsync(e => e.FollowerId == followerId && e.FolloweeId == followeeId, cancellationToken);

    /// <inheritdoc />
    public void AddFollow(Follow follow) => _context.Set<Follow>().Add(follow);

    /// <inheritdoc />
    public void RemoveFollow(Follow follow) => _context.Set<Follow>().Remove(follow);
}
