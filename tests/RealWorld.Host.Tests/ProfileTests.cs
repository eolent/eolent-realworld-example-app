using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Routing;

namespace RealWorld.Host.Tests;

/// <summary>Stage RW2 through HTTP and the real database: profiles and follows beyond what the Hurl files check (oneself, unknown accounts, anonymous reads, <c>following</c> per caller, no e-mail, the security pipeline).</summary>
public sealed class ProfileTests(HostFixture fixture) : IClassFixture<HostFixture>
{
    // The endpoints under /api/ (not /api/v1/) that are public on purpose; every other one must refuse an anonymous caller.
    private static readonly HashSet<string> PublicSurface = new(StringComparer.Ordinal)
    {
        "POST /api/users",
        "POST /api/users/login",
        "GET /api/profiles/{username}",
        "GET /api/articles",
        "GET /api/articles/{slug}",
        "GET /api/tags",
        "GET /api/articles/{slug}/comments",
    };

    private TestHost Host => fixture.Host;

    private static string Unique(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N")[..10];

    private static async Task<JsonObject> ProfileAsync(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        var body = (await TestHost.JsonAsync(response)).AsObject();
        Assert.Equal(["profile"], body.Select(static p => p.Key));
        return body["profile"]!.AsObject();
    }

    private async Task<long> FollowRowsAsync(string follower, string followee)
        => long.Parse((await fixture.Database.TextsAsync(
            $"SELECT count(*) FROM conduit_follows f JOIN conduit_accounts a ON a.\"Id\" = f.\"FollowerId\" JOIN conduit_accounts b ON b.\"Id\" = f.\"FolloweeId\" WHERE a.\"Username\" = '{follower}' AND b.\"Username\" = '{followee}'")).Single(), System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public async Task An_anonymous_read_shows_the_profile_without_email_and_not_following()
    {
        var celeb = Unique("celeb");
        var (fanToken, _) = await Host.RegisterAsync(Unique("fan"));
        await Host.RegisterAsync(celeb);
        await Host.SendAsync(HttpMethod.Post, $"/api/profiles/{celeb}/follow", fanToken);

        var response = await Host.SendAsync(HttpMethod.Get, "/api/profiles/" + celeb, token: null);
        var raw = await response.Content.ReadAsStringAsync();
        var profile = await ProfileAsync(response);
        Assert.Equal(["username", "bio", "image", "following"], profile.Select(static p => p.Key));
        Assert.Equal(celeb, profile["username"]!.GetValue<string>());
        Assert.False(profile["following"]!.GetValue<bool>());
        Assert.DoesNotContain("@example.com", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("email", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Following_is_reported_per_caller_and_in_one_direction()
    {
        var celeb = Unique("celeb");
        var (fanToken, _) = await Host.RegisterAsync(Unique("fan"));
        var (otherToken, _) = await Host.RegisterAsync(Unique("other"));
        var (celebToken, celebUser) = await Host.RegisterAsync(celeb);
        _ = celebUser;

        Assert.True((await ProfileAsync(await Host.SendAsync(HttpMethod.Post, $"/api/profiles/{celeb}/follow", fanToken)))["following"]!.GetValue<bool>());
        Assert.True((await ProfileAsync(await Host.SendAsync(HttpMethod.Get, "/api/profiles/" + celeb, fanToken, scheme: "Bearer")))["following"]!.GetValue<bool>());
        Assert.False((await ProfileAsync(await Host.SendAsync(HttpMethod.Get, "/api/profiles/" + celeb, otherToken)))["following"]!.GetValue<bool>());
        Assert.False((await ProfileAsync(await Host.SendAsync(HttpMethod.Get, "/api/profiles/" + celeb, celebToken)))["following"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_follow_of_oneself_is_refused_with_the_RealWorld_shape()
    {
        var name = Unique("self");
        var (token, _) = await Host.RegisterAsync(name);
        foreach (var method in new[] { HttpMethod.Post, HttpMethod.Delete })
        {
            var response = await Host.SendAsync(method, $"/api/profiles/{name}/follow", token);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal("""{"errors":{"profile":["is invalid"]}}""", await response.Content.ReadAsStringAsync());
        }

        Assert.Equal(0, await FollowRowsAsync(name, name));
    }

    [Fact]
    public async Task An_unknown_account_is_404_for_read_follow_and_unfollow()
    {
        var (token, _) = await Host.RegisterAsync(Unique("seeker"));
        var nobody = Unique("nobody");
        foreach (var (method, path, caller) in new[] { (HttpMethod.Get, "/api/profiles/" + nobody, (string?)null), (HttpMethod.Get, "/api/profiles/" + nobody, token), (HttpMethod.Post, $"/api/profiles/{nobody}/follow", token), (HttpMethod.Delete, $"/api/profiles/{nobody}/follow", token) })
        {
            var response = await Host.SendAsync(method, path, caller);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("""{"errors":{"profile":["not found"]}}""", await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Concurrent_follows_of_the_same_pair_all_succeed_with_one_row_and_concurrent_unfollows_too()
    {
        var fan = Unique("fan");
        var celeb = Unique("celeb");
        var (token, _) = await Host.RegisterAsync(fan);
        await Host.RegisterAsync(celeb);
        for (var round = 0; round < 3; round++)
        {
            var follows = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Host.SendAsync(HttpMethod.Post, $"/api/profiles/{celeb}/follow", token)));
            Assert.All(follows, static r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            Assert.Equal(1, await FollowRowsAsync(fan, celeb));

            var unfollows = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Host.SendAsync(HttpMethod.Delete, $"/api/profiles/{celeb}/follow", token)));
            Assert.All(unfollows, static r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            Assert.Equal(0, await FollowRowsAsync(fan, celeb));
        }
    }

    [Fact]
    public async Task Every_surface_endpoint_but_the_public_ones_refuses_an_anonymous_caller()
    {
        var surface = ((IEndpointRouteBuilder)Host.App).DataSources.SelectMany(static d => d.Endpoints).OfType<RouteEndpoint>()
            .Where(static e => e.RoutePattern.RawText is { } raw && raw.StartsWith("/api/", StringComparison.Ordinal) && !raw.StartsWith("/api/v1/", StringComparison.Ordinal))
            .SelectMany(static e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Select(m => (Method: m, Pattern: e.RoutePattern.RawText!)))
            .ToList();
        Assert.Contains(("DELETE", "/api/profiles/{username}/follow"), surface);
        foreach (var (method, pattern) in surface.Where(static s => !PublicSurface.Contains(s.Method + " " + s.Pattern)))
        {
            var path = System.Text.RegularExpressions.Regex.Replace(pattern, "{[^}]+}", "someone");
            var response = await Host.SendAsync(new HttpMethod(method), path, token: null, body: new { });
            Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {pattern} answered {(int)response.StatusCode} to an anonymous caller.");
            Assert.Equal("""{"errors":{"token":["is missing"]}}""", await response.Content.ReadAsStringAsync());
        }
    }
}
