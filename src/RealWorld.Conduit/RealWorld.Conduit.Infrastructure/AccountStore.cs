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

/// <summary>The table of the Account. The application's migrations create it from the combined model (modules ship no migrations).</summary>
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
            entity.Property(static e => e.Username).HasMaxLength(AccountRules.UsernameLength).IsRequired();
            entity.Property(static e => e.Email).HasMaxLength(AccountRules.EmailLength).IsRequired();
            entity.Property(static e => e.Bio).HasMaxLength(AccountRules.BioLength);
            entity.Property(static e => e.Image).HasMaxLength(AccountRules.ImageLength);
            entity.Property(static e => e.PasswordHash).HasMaxLength(200).IsRequired();
            entity.Property(static e => e.IsModerator).IsRequired();

            // One username and one address per tenant; the names say which rule a refused save broke.
            entity.HasIndex(static e => new { e.TenantId, e.Username }).IsUnique().HasDatabaseName("ux_conduit_accounts_username");
            entity.HasIndex(static e => new { e.TenantId, e.Email }).IsUnique().HasDatabaseName("ux_conduit_accounts_email");
            entity.HasIndex(static e => new { e.TenantId, e.CreatedAt });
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
        // Keyset paging: stable under inserts, no offset to skip. The id breaks ties between items of the same instant.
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
    public Task<Account?> FindByEmailAsync(string email, CancellationToken cancellationToken)
        => _context.Set<Account>().AsNoTracking().SingleOrDefaultAsync(e => e.Email == email, cancellationToken);

    /// <inheritdoc />
    public Task<Account?> FindByUsernameAsync(string username, CancellationToken cancellationToken)
        => _context.Set<Account>().AsNoTracking().SingleOrDefaultAsync(e => e.Username == username, cancellationToken);

    /// <inheritdoc />
    public Task<bool> UsernameTakenAsync(string username, Guid? except, CancellationToken cancellationToken)
        => _context.Set<Account>().AnyAsync(e => e.Username == username && (except == null || e.Id != except), cancellationToken);

    /// <inheritdoc />
    public Task<bool> EmailTakenAsync(string email, Guid? except, CancellationToken cancellationToken)
        => _context.Set<Account>().AnyAsync(e => e.Email == email && (except == null || e.Id != except), cancellationToken);

    /// <inheritdoc />
    public Task<int> CountModeratorsAsync(CancellationToken cancellationToken) => _context.Set<Account>().CountAsync(static e => e.IsModerator, cancellationToken);

    /// <inheritdoc />
    public async Task<bool?> IsModeratorAsync(Guid id, CancellationToken cancellationToken)
    {
        var flags = await _context.Set<Account>().AsNoTracking().Where(e => e.Id == id).Select(static e => e.IsModerator).Take(1).ToListAsync(cancellationToken).ConfigureAwait(false);
        return flags.Count == 0 ? null : flags[0];
    }

    /// <inheritdoc />
    public Task<bool> ModeratorExistsAsync(string username, string email, CancellationToken cancellationToken)
        => _context.Set<Account>().AsNoTracking().AnyAsync(e => e.IsModerator && e.Username == username && e.Email == email, cancellationToken);

    /// <inheritdoc />
    public void Add(Account entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _context.Set<Account>().Add(entity);
    }
}
