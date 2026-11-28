using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RealWorld.Conduit.Api;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Tests;

public sealed class RuleTests
{
    [Fact]
    public void The_kernel_check_reports_an_undeclared_endpoint_under_api_v1_and_not_one_under_api()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddEolent(b => b.AddModule(new ConduitModule()));
        builder.Services.AddEolentListQueries();
        builder.Services.AddSingleton<IAccessTokens, NoTokens>();
        using var app = builder.Build();
        app.MapEolentConduit();
        app.MapEolentAccess("conduit");
        app.MapRealWorld();
        app.MapGet("/api/undeclared-surface", () => "x");
        var catalog = app.Services.GetRequiredService<IModuleCatalog>();
        var sources = ((IEndpointRouteBuilder)app).DataSources;

        var problems = OpenApiChecks.Check(sources, catalog);
        Assert.DoesNotContain(problems, p => p.Contains("/api/undeclared-surface", StringComparison.Ordinal) || p.Contains("/api/articles", StringComparison.Ordinal) || p.Contains("/api/users", StringComparison.Ordinal));
        Assert.Empty(problems);

        app.MapGet("/api/v1/undeclared-native", () => "x");
        Assert.Contains(OpenApiChecks.Check(sources, catalog), p => p.Contains("/api/v1/undeclared-native", StringComparison.Ordinal));
    }

    [Fact]
    public void The_surface_branch_covers_api_and_not_api_v1()
    {
        Assert.True(RealWorldErrors.IsSurface(new PathString("/api/users")));
        Assert.True(RealWorldErrors.IsSurface(new PathString("/api/articles/x/comments")));
        Assert.True(RealWorldErrors.IsSurface(new PathString("/api")));
        Assert.False(RealWorldErrors.IsSurface(new PathString("/api/v1/articles")));
        Assert.False(RealWorldErrors.IsSurface(new PathString("/api/v1")));
        Assert.False(RealWorldErrors.IsSurface(new PathString("/health/live")));
        Assert.False(RealWorldErrors.IsSurface(new PathString("/apiv2")));
    }

    [Fact]
    public void A_password_hash_is_pbkdf2_with_a_salt_and_verifies_only_its_password()
    {
        var a = PasswordHasher.Hash("correct horse");
        var b = PasswordHasher.Hash("correct horse");
        Assert.StartsWith("pbkdf2-sha512$210000$", a, StringComparison.Ordinal);
        Assert.NotEqual(a, b);
        Assert.DoesNotContain("correct horse", a, StringComparison.Ordinal);
        Assert.True(PasswordHasher.Verify("correct horse", a));
        Assert.False(PasswordHasher.Verify("correct horsf", a));
        Assert.False(PasswordHasher.Verify("x", "not a hash"));
    }

    [Theory]
    [InlineData("How to train your dragon", "how-to-train-your-dragon")]
    [InlineData("  Žluťoučký kůň!  ", "zlutoucky-kun")]
    [InlineData("<script>", "script")]
    [InlineData("???", "article")]
    public void A_slug_is_made_of_lower_case_letters_digits_and_hyphens(string title, string slug) => Assert.Equal(slug, ConduitRules.Slugify(title));

    [Fact]
    public void Tags_keep_the_order_they_were_sent_without_blanks_and_repeats()
        => Assert.Equal(["b", "a", "c"], ConduitRules.CleanTags(["b", " ", "a", "b", "c", null]));

    [Theory]
    [InlineData("a@b.co", true)]
    [InlineData("a@b", false)]
    [InlineData("a b@c.de", false)]
    [InlineData("ea_dup@", false)]
    public void An_email_address_is_checked(string text, bool valid) => Assert.Equal(valid, ConduitRules.IsEmail(text));

    [Fact]
    public async Task The_grants_are_the_member_set_the_moderator_set_or_nothing()
    {
        var member = Guid.NewGuid();
        var moderator = Guid.NewGuid();
        var store = new ConduitGrantStore(new Flags(new Dictionary<Guid, bool> { [member] = false, [moderator] = true }));
        var tenant = Guid.NewGuid();
        var m = await store.GetGrantsAsync(member, tenant, CancellationToken.None);
        var d = await store.GetGrantsAsync(moderator, tenant, CancellationToken.None);
        Assert.Equal(ConduitPermissions.Member.Order(StringComparer.Ordinal), m.Permissions.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(m.Permissions, p => p.StartsWith("Conduit.Accounts", StringComparison.Ordinal) || p.EndsWith(".Moderate", StringComparison.Ordinal));
        Assert.True(d.Permissions.IsSupersetOf(m.Permissions));
        Assert.Contains(ConduitPermissions.AccountsSetModerator, d.Permissions);
        Assert.Contains(ConduitPermissions.ArticlesModerate, d.Permissions);
        Assert.Empty((await store.GetGrantsAsync(Guid.NewGuid(), tenant, CancellationToken.None)).Permissions);
        Assert.Empty((await store.GetGrantsAsync(moderator, null, CancellationToken.None)).Permissions);
        Assert.False(d.IsTenantAdministrator);
    }

    private sealed class NoTokens : IAccessTokens
    {
        public string Issue(Account account) => throw new NotSupportedException();
    }

    private sealed class Flags(Dictionary<Guid, bool> flags) : IAccountStore
    {
        public Task<bool?> GetModeratorFlagAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(flags.TryGetValue(id, out var f) ? f : (bool?)null);

        public Task<Account?> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<Account>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<Account>> SearchAsync(string text, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<AccountPage> ListAsync(int limit, AccountPosition? after, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> CountAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Add(Account entity) => throw new NotSupportedException();

        public Task<Account?> FindByUsernameAsync(string username, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Account?> FindByEmailAsync(string email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> CountModeratorsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RunSerializableAsync(Func<Task> work, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Follow?> GetFollowAsync(Guid followerId, Guid followeeId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public void AddFollow(Follow follow) => throw new NotSupportedException();

        public void RemoveFollow(Follow follow) => throw new NotSupportedException();
    }
}
