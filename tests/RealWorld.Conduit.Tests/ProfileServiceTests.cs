using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Identifiers;
using Eolent.Kernel.Persistence;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Tests;

/// <summary>The use cases of profiles and follows (stage RW2) with the stores in memory: who may follow whom, what a profile shows, and that <c>following</c> depends on the caller.</summary>
public sealed class ProfileServiceTests
{
    private static readonly Guid Tenant = Guid.Parse("0193a1b2-0000-7000-8000-00000000c0de");

    internal sealed class MemoryFollows : IFollowStore
    {
        public List<Follow> Rows { get; } = [];

        public Task<bool> ExistsAsync(Guid followerId, Guid followeeId, CancellationToken cancellationToken)
            => Task.FromResult(Rows.Any(r => r.FollowerId == followerId && r.FolloweeId == followeeId));

        public Task<IReadOnlySet<Guid>> FollowedAmongAsync(Guid followerId, IReadOnlyCollection<Guid> followeeIds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlySet<Guid>>(Rows.Where(r => r.FollowerId == followerId && followeeIds.Contains(r.FolloweeId)).Select(static r => r.FolloweeId).ToHashSet());

        public Task<Follow?> FindAsync(Guid followerId, Guid followeeId, CancellationToken cancellationToken)
            => Task.FromResult(Rows.SingleOrDefault(r => r.FollowerId == followerId && r.FolloweeId == followeeId));

        public void Add(Follow follow) => Rows.Add(follow);

        public void Remove(Follow follow) => Rows.Remove(follow);
    }

    private sealed class Unit : IUnitOfWork
    {
        public int Commits { get; private set; }

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            Commits++;
            return Task.CompletedTask;
        }

        public Task<T> ExecuteSerializableAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) => work(cancellationToken);
    }

    private sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.CreateVersion7();
    }

    private sealed record Setup(ProfileService Service, AccountServiceTests.MemoryStore Accounts, MemoryFollows Follows, Unit Unit, Account Jake, Account Celeb);

    private static Setup Create()
    {
        var accounts = new AccountServiceTests.MemoryStore();
        var follows = new MemoryFollows();
        var unit = new Unit();
        var jake = Account("jake");
        var celeb = Account("celeb");
        celeb.Bio = "I sing";
        accounts.Add(jake);
        accounts.Add(celeb);
        return new(new ProfileService(accounts, follows, unit, new Ids(), TimeProvider.System, new AmbientCaller()), accounts, follows, unit, jake, celeb);
    }

    private static Account Account(string name)
        => new() { Id = Guid.CreateVersion7(), Username = name, Email = name + "@example.com", PasswordHash = "pbkdf2-sha512$1$x$y", CreatedAt = DateTimeOffset.UnixEpoch };

    private static IDisposable As(Account account) => AmbientCaller.Use(new Caller(PrincipalKind.User, account.Id, Tenant, null));

    [Fact]
    public async Task An_anonymous_caller_reads_a_profile_and_never_follows_it()
    {
        var s = Create();
        s.Follows.Add(new Follow { Id = Guid.CreateVersion7(), FollowerId = s.Jake.Id, FolloweeId = s.Celeb.Id });
        var profile = await s.Service.GetAsync("celeb", CancellationToken.None);
        Assert.Equal(new Profile(s.Celeb.Id, "celeb", "I sing", null, false), profile);
    }

    [Fact]
    public async Task A_profile_has_no_email_address_or_secret()
    {
        var properties = typeof(Profile).GetProperties().Select(static p => p.Name).ToList();
        Assert.Equal(["AccountId", "Username", "Bio", "Image", "Following"], properties);
        var s = Create();
        var text = (await s.Service.GetAsync("celeb", CancellationToken.None)).ToString();
        Assert.DoesNotContain("@example.com", text, StringComparison.Ordinal);
        Assert.DoesNotContain("pbkdf2", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Following_is_per_caller()
    {
        var s = Create();
        var other = Account("other");
        s.Accounts.Add(other);
        using (As(s.Jake))
        {
            Assert.True((await s.Service.FollowAsync("celeb", CancellationToken.None)).Following);
            Assert.True((await s.Service.GetAsync("celeb", CancellationToken.None)).Following);
        }

        using (As(other))
        {
            Assert.False((await s.Service.GetAsync("celeb", CancellationToken.None)).Following);
        }

        using (As(s.Celeb))
        {
            // The relation has a direction: celeb does not follow jake because jake follows celeb.
            Assert.False((await s.Service.GetAsync("jake", CancellationToken.None)).Following);
        }
    }

    [Fact]
    public async Task Following_twice_keeps_one_row_and_unfollowing_twice_succeeds()
    {
        var s = Create();
        using var _ = As(s.Jake);
        await s.Service.FollowAsync("celeb", CancellationToken.None);
        await s.Service.FollowAsync("celeb", CancellationToken.None);
        var row = Assert.Single(s.Follows.Rows);
        Assert.Equal((s.Jake.Id, s.Celeb.Id), (row.FollowerId, row.FolloweeId));
        Assert.Equal(1, s.Unit.Commits);

        Assert.False((await s.Service.UnfollowAsync("celeb", CancellationToken.None)).Following);
        Assert.False((await s.Service.UnfollowAsync("celeb", CancellationToken.None)).Following);
        Assert.Empty(s.Follows.Rows);
        Assert.Equal(2, s.Unit.Commits);
    }

    [Fact]
    public async Task Nobody_follows_themselves()
    {
        var s = Create();
        using var _ = As(s.Jake);
        var follow = await Assert.ThrowsAsync<EolentValidationException>(() => s.Service.FollowAsync("jake", CancellationToken.None));
        Assert.Equal("/profile", Assert.Single(follow.Items).BodyPath);
        await Assert.ThrowsAsync<EolentValidationException>(() => s.Service.UnfollowAsync("jake", CancellationToken.None));
        Assert.Empty(s.Follows.Rows);
        Assert.Equal(0, s.Unit.Commits);
    }

    [Fact]
    public async Task An_unknown_account_is_not_found_for_every_use_case()
    {
        var s = Create();
        Assert.Equal(404, (await Assert.ThrowsAsync<EolentException>(() => s.Service.GetAsync("nobody", CancellationToken.None))).Status);
        using var _ = As(s.Jake);
        Assert.Equal(404, (await Assert.ThrowsAsync<EolentException>(() => s.Service.FollowAsync("nobody", CancellationToken.None))).Status);
        Assert.Equal(404, (await Assert.ThrowsAsync<EolentException>(() => s.Service.UnfollowAsync("nobody", CancellationToken.None))).Status);
        Assert.Empty(s.Follows.Rows);
    }

    [Fact]
    public async Task Following_and_unfollowing_need_a_caller()
    {
        var s = Create();
        Assert.Equal(401, (await Assert.ThrowsAsync<EolentException>(() => s.Service.FollowAsync("celeb", CancellationToken.None))).Status);
        Assert.Equal(401, (await Assert.ThrowsAsync<EolentException>(() => s.Service.UnfollowAsync("celeb", CancellationToken.None))).Status);
    }
}
