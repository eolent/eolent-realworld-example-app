using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace RealWorld.Integration.Tests;

/// <summary>Decision 7 on a database of its own: the first moderator is made once, concurrent starts end with one, and concurrent demotions never leave none.</summary>
public sealed class BootstrapTests
{
    private static readonly string Key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));

    [Fact]
    public async Task Concurrent_starts_make_one_moderator_and_all_succeed_and_concurrent_demotions_keep_one()
    {
        await using var db = await ScratchDatabase.CreateAsync();
        var password = "Bootstrap-" + Guid.NewGuid().ToString("N");
        var environment = new Dictionary<string, string?>
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Production",
            ["APP_CONNECTION"] = db.Connection,
            ["Jwt__SigningKey"] = Key,
            ["Conduit__Bootstrap__Moderator__Password"] = password,
        };

        // Two instances start at once against a database with no moderator.
        await using var first = HostProcess.Start(environment);
        await using var second = HostProcess.Start(environment);
        var live = await Task.WhenAll(first.WaitUntilLiveAsync(TimeSpan.FromMinutes(2)), second.WaitUntilLiveAsync(TimeSpan.FromMinutes(2)));
        Assert.True(live[0], first.Output);
        Assert.True(live[1], second.Output);
        Assert.Equal(1L, await App.ScalarAsync("select count(*) from conduit_accounts where \"IsModerator\"", db.Connection));

        // A third start finds the moderator and creates nothing.
        await using (var third = HostProcess.Start(environment))
        {
            Assert.True(await third.WaitUntilLiveAsync(TimeSpan.FromMinutes(2)), third.Output);
        }

        Assert.Equal(1L, await App.ScalarAsync("select count(*) from conduit_accounts", db.Connection));

        // Two moderators, both demoted at the same moment: one demotion wins, the other is refused, one moderator is left.
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{first.Port}") };
        var moderator = await TokenAsync(http, "/api/users/login", new { user = new { email = "moderator@conduit.local", password } });
        var other = Guid.NewGuid().ToString("N")[..10];
        await TokenAsync(http, "/api/users", new { user = new { username = other, email = other + "@test.local", password = "password123" } });
        var moderatorId = (Guid)(await App.ScalarAsync("select \"Id\" from conduit_accounts where \"Username\" = 'moderator'", db.Connection))!;
        var otherId = (Guid)(await App.ScalarAsync($"select \"Id\" from conduit_accounts where \"Username\" = '{other}'", db.Connection))!;
        Assert.Equal(200, await SetModeratorAsync(http, moderator, otherId, true));
        Assert.Equal(2L, await App.ScalarAsync("select count(*) from conduit_accounts where \"IsModerator\"", db.Connection));
        var results = await Task.WhenAll(SetModeratorAsync(http, moderator, moderatorId, false), SetModeratorAsync(http, moderator, otherId, false));
        Assert.Equal(1L, await App.ScalarAsync("select count(*) from conduit_accounts where \"IsModerator\"", db.Connection));
        Assert.Contains(200, results);
        Assert.Contains(409, results);
    }

    private static async Task<string> TokenAsync(HttpClient http, string path, object body)
    {
        using var content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(new Uri(path, UriKind.Relative), content);
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        return json["user"]!["token"]!.GetValue<string>();
    }

    private static async Task<int> SetModeratorAsync(HttpClient http, string token, Guid id, bool flag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/accounts/{id}/actions/set-moderator")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { moderator = flag }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request);
        return (int)response.StatusCode;
    }
}
