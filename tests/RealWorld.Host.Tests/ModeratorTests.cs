using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace RealWorld.Host.Tests;

/// <summary>Decision 7: the bootstrap of the first moderator and the rule of the last moderator, under concurrency, on a real database.</summary>
public sealed class ModeratorTests
{
    private static async Task<int> ModeratorsAsync(TestDatabase database)
        => int.Parse((await database.TextsAsync("SELECT count(*) FROM conduit_accounts WHERE \"IsModerator\"")).Single(), System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task The_bootstrap_creates_one_moderator_once()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using (var first = await TestHost.StartAsync(database.ConnectionString))
        {
            Assert.Equal(1, await ModeratorsAsync(database));
            Assert.Contains(first.Logs.Lines, static l => l.Contains("Moderator bootstrap: Created", StringComparison.Ordinal));
        }

        await using (var second = await TestHost.StartAsync(database.ConnectionString))
        {
            Assert.Equal(1, await ModeratorsAsync(database));
            Assert.Contains(second.Logs.Lines, static l => l.Contains("Moderator bootstrap: Existed", StringComparison.Ordinal));
            await second.LoginAsync(TestHost.ModeratorEmail, TestHost.ModeratorPassword);
        }
    }

    [Fact]
    public async Task Two_hosts_starting_at_once_both_start_and_end_with_one_moderator()
    {
        await using var database = await TestDatabase.CreateAsync();

        // The schema first (a deployment migrates once, before the instances start), then two instances on the empty tables at the same time.
        var migrator = TestHost.Build(TestHost.Settings(database.ConnectionString));
        Assert.Equal(0, await RealWorldHost.MigrateAsync(migrator));
        await migrator.DisposeAsync();

        var starts = await Task.WhenAll(TestHost.StartAsync(database.ConnectionString, migrate: false), TestHost.StartAsync(database.ConnectionString, migrate: false));
        try
        {
            Assert.Equal(1, await ModeratorsAsync(database));
            foreach (var host in starts)
            {
                Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/health/ready")).StatusCode);
            }
        }
        finally
        {
            foreach (var host in starts)
            {
                await host.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task A_bootstrap_whose_name_belongs_to_a_member_fails_instead_of_promoting_it()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using (var host = await TestHost.StartAsync(database.ConnectionString, new Dictionary<string, string?> { ["Conduit:Bootstrap:Moderator:Username"] = "first-moderator" }))
        {
            await host.RegisterAsync("taken-name");
        }

        await database.TextsAsync("UPDATE conduit_accounts SET \"IsModerator\" = false");
        var error = await Assert.ThrowsAnyAsync<Exception>(() => TestHost.StartAsync(database.ConnectionString, new Dictionary<string, string?> { ["Conduit:Bootstrap:Moderator:Username"] = "taken-name" }));
        Assert.Contains("Conduit:Bootstrap:Moderator", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(0, await ModeratorsAsync(database));
    }

    [Fact]
    public async Task Two_concurrent_demotions_of_the_only_two_moderators_end_with_one_moderator()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var host = await TestHost.StartAsync(database.ConnectionString);
        var moderator = await host.LoginAsync(TestHost.ModeratorEmail, TestHost.ModeratorPassword);
        for (var round = 0; round < 5; round++)
        {
            var name = "second_" + round;
            await host.RegisterAsync(name);
            var ids = await database.TextsAsync("SELECT \"Id\" FROM conduit_accounts WHERE \"IsModerator\" OR \"Username\" = '" + name + "'");
            var secondId = (await database.TextsAsync("SELECT \"Id\" FROM conduit_accounts WHERE \"Username\" = '" + name + "'")).Single();
            Assert.Equal(HttpStatusCode.OK, (await host.SendAsync(HttpMethod.Post, $"/api/v1/accounts/{secondId}/actions/set-moderator", moderator, new { moderator = true })).StatusCode);
            Assert.Equal(2, await ModeratorsAsync(database));

            var both = await database.TextsAsync("SELECT \"Id\" FROM conduit_accounts WHERE \"IsModerator\"");
            var answers = await Task.WhenAll(both.Select(id => host.SendAsync(HttpMethod.Post, $"/api/v1/accounts/{id}/actions/set-moderator", moderator, new { moderator = false })));
            Assert.Equal(1, await ModeratorsAsync(database));
            Assert.Single(answers, static a => a.StatusCode == HttpStatusCode.OK);
            Assert.Single(answers, static a => a.StatusCode == HttpStatusCode.Conflict);
            Assert.NotEmpty(ids);

            // The one that is left signs in for the next round.
            var left = (await database.TextsAsync("SELECT \"Email\" FROM conduit_accounts WHERE \"IsModerator\"")).Single();
            moderator = await host.LoginAsync(left, left == TestHost.ModeratorEmail ? TestHost.ModeratorPassword : "password123");
        }
    }
}
