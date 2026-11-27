using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace RealWorld.Host.Tests;

/// <summary>Decisions 3, 6 and 7 through HTTP: who reads accounts and e-mail addresses, and who changes the moderator flag.</summary>
public sealed class AccountAccessTests(HostFixture fixture) : IClassFixture<HostFixture>
{
    private TestHost Host => fixture.Host;

    private static string Unique(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N")[..10];

    private async Task<string> IdOfAsync(string username)
        => (await fixture.Database.TextsAsync($"SELECT \"Id\" FROM conduit_accounts WHERE \"Username\" = '{username}'")).Single();

    private async Task<bool> IsModeratorAsync(string username)
        => (await fixture.Database.TextsAsync($"SELECT \"IsModerator\" FROM conduit_accounts WHERE \"Username\" = '{username}'")).Single() == "True";

    [Fact]
    public async Task The_description_names_neither_the_hash_nor_the_flag_nor_the_RealWorld_surface()
    {
        var description = await Host.Client.GetStringAsync("/openapi/v1.json");
        Assert.DoesNotContain("passwordhash", description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ismoderator", description, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"/api/user", description, StringComparison.Ordinal);
        Assert.Contains("/api/v1/accounts/{accountId}/actions/set-moderator", description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_moderator_lists_and_gets_accounts_with_the_address_and_without_the_hash_or_the_flag()
    {
        var name = Unique("listed");
        await Host.RegisterAsync(name);
        var moderator = await fixture.ModeratorTokenAsync();
        var list = await Host.SendAsync(HttpMethod.Get, "/api/v1/accounts?limit=200", moderator, scheme: "Bearer");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var items = (await TestHost.JsonAsync(list))["items"]!.AsArray();
        var item = items.Single(i => i!["username"]!.GetValue<string>() == name)!.AsObject();
        Assert.Equal(name + "@example.com", item["email"]!.GetValue<string>());
        foreach (var account in items)
        {
            Assert.DoesNotContain(account!.AsObject(), static p => p.Key.Contains("hash", StringComparison.OrdinalIgnoreCase) || p.Key.Contains("moderator", StringComparison.OrdinalIgnoreCase));
        }

        var get = await Host.SendAsync(HttpMethod.Get, "/api/v1/accounts/" + item["id"], moderator);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var body = await get.Content.ReadAsStringAsync();
        Assert.Contains(name + "@example.com", body, StringComparison.Ordinal);
        Assert.DoesNotContain("hash", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("moderator", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_member_may_not_list_or_get_accounts_natively()
    {
        var (token, _) = await Host.RegisterAsync(Unique("member"));
        var other = Unique("other");
        await Host.RegisterAsync(other);
        Assert.Equal(HttpStatusCode.Forbidden, (await Host.SendAsync(HttpMethod.Get, "/api/v1/accounts", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Host.SendAsync(HttpMethod.Get, "/api/v1/accounts/" + await IdOfAsync(other), token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Host.SendAsync(new HttpMethod("PATCH"), "/api/v1/accounts/" + await IdOfAsync(other), token, new { bio = "x" })).StatusCode);
        var access = await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, "/api/v1/me/access", token));
        Assert.DoesNotContain(access["permissions"]!.AsArray(), static p => p!.GetValue<string>().StartsWith("Conduit.Accounts.", StringComparison.Ordinal));
        Assert.Contains(access["permissions"]!.AsArray(), static p => p!.GetValue<string>() == "Conduit.Articles.Create");
    }

    [Fact]
    public async Task No_response_of_the_RealWorld_surface_shows_another_persons_address()
    {
        var first = Unique("first");
        var second = Unique("second");
        await Host.RegisterAsync(first);
        var bodies = new System.Collections.Generic.List<string>();
        var register = await Host.Client.PostAsync("/api/users", System.Net.Http.Json.JsonContent.Create(new { user = new { username = second, email = second + "@example.com", password = "password123" } }));
        bodies.Add(await register.Content.ReadAsStringAsync());
        var token = await Host.LoginAsync(second + "@example.com", "password123");
        bodies.Add(await (await Host.SendAsync(HttpMethod.Get, "/api/user", token)).Content.ReadAsStringAsync());
        bodies.Add(await (await Host.SendAsync(HttpMethod.Put, "/api/user", token, new { user = new { bio = "hello" } })).Content.ReadAsStringAsync());
        bodies.Add(await (await Host.SendAsync(HttpMethod.Put, "/api/user", token, new { user = new { username = first } })).Content.ReadAsStringAsync());
        bodies.Add(await (await Host.SendAsync(HttpMethod.Put, "/api/user", token, new { user = new { email = first + "@example.com" } })).Content.ReadAsStringAsync());
        bodies.Add(await (await Host.Client.PostAsync("/api/users", System.Net.Http.Json.JsonContent.Create(new { user = new { username = first, email = first + "@example.com", password = "password123" } }))).Content.ReadAsStringAsync());
        bodies.Add(await (await Host.Client.PostAsync("/api/users/login", System.Net.Http.Json.JsonContent.Create(new { user = new { email = first + "@example.com", password = "wrong-password" } }))).Content.ReadAsStringAsync());
        foreach (var body in bodies)
        {
            Assert.DoesNotContain(first + "@example.com", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Sending_the_moderator_flag_to_PUT_user_or_the_native_patch_leaves_it_false()
    {
        var name = Unique("sneaky");
        var (token, _) = await Host.RegisterAsync(name);
        var put = await Host.SendAsync(HttpMethod.Put, "/api/user", token, new { user = new { bio = "b", isModerator = true, moderator = true } });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.False(await IsModeratorAsync(name));

        var moderator = await fixture.ModeratorTokenAsync();
        var id = await IdOfAsync(name);
        var current = await Host.SendAsync(HttpMethod.Get, "/api/v1/accounts/" + id, moderator);
        using var patch = new HttpRequestMessage(new HttpMethod("PATCH"), "/api/v1/accounts/" + id) { Content = System.Net.Http.Json.JsonContent.Create(new { bio = "patched", isModerator = true }) };
        patch.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", moderator);
        patch.Headers.TryAddWithoutValidation("If-Match", current.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await Host.Client.SendAsync(patch)).StatusCode);
        Assert.False(await IsModeratorAsync(name));
        Assert.Equal("patched", (await fixture.Database.TextsAsync($"SELECT \"Bio\" FROM conduit_accounts WHERE \"Username\" = '{name}'")).Single());
    }

    [Fact]
    public async Task A_member_may_not_set_the_flag_and_a_moderator_promotes_and_demotes()
    {
        var name = Unique("promoted");
        var (token, _) = await Host.RegisterAsync(name);
        var id = await IdOfAsync(name);
        var refused = await Host.SendAsync(HttpMethod.Post, $"/api/v1/accounts/{id}/actions/set-moderator", token, new { moderator = true });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.False(await IsModeratorAsync(name));

        var moderator = await fixture.ModeratorTokenAsync();
        var promoted = await Host.SendAsync(HttpMethod.Post, $"/api/v1/accounts/{id}/actions/set-moderator", moderator, new { moderator = true });
        Assert.Equal(HttpStatusCode.OK, promoted.StatusCode);
        Assert.True(await IsModeratorAsync(name));
        var demoted = await Host.SendAsync(HttpMethod.Post, $"/api/v1/accounts/{id}/actions/set-moderator", moderator, new { moderator = false });
        Assert.Equal(HttpStatusCode.OK, demoted.StatusCode);
        Assert.False(await IsModeratorAsync(name));
    }

    [Fact]
    public async Task The_set_moderator_action_is_mapped_nowhere_under_the_RealWorld_surface()
    {
        var moderator = await fixture.ModeratorTokenAsync();
        var id = (await fixture.Database.TextsAsync("SELECT \"Id\" FROM conduit_accounts WHERE \"IsModerator\" LIMIT 1")).Single();
        var response = await Host.SendAsync(HttpMethod.Post, $"/api/accounts/{id}/actions/set-moderator", moderator, new { moderator = false });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotNull((await TestHost.JsonAsync(response))["errors"]);
    }

    [Fact]
    public async Task Both_token_schemes_are_read_and_a_missing_token_is_the_RealWorld_401()
    {
        var (token, _) = await Host.RegisterAsync(Unique("schemes"));
        Assert.Equal(HttpStatusCode.OK, (await Host.SendAsync(HttpMethod.Get, "/api/user", token, scheme: "Token")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Host.SendAsync(HttpMethod.Get, "/api/user", token, scheme: "Bearer")).StatusCode);
        var missing = await Host.SendAsync(HttpMethod.Get, "/api/user", null);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        Assert.Equal("is missing", (await TestHost.JsonAsync(missing))["errors"]!["token"]![0]!.GetValue<string>());
        var forged = await Host.SendAsync(HttpMethod.Get, "/api/user", token[..^4] + "AAAA");
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        var native = await Host.SendAsync(HttpMethod.Get, "/api/v1/accounts", null);
        Assert.Equal(HttpStatusCode.Unauthorized, native.StatusCode);
        Assert.Equal("application/problem+json", native.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Every_error_of_the_surface_is_an_object_with_the_one_key_errors()
    {
        var (token, _) = await Host.RegisterAsync(Unique("errors"));
        var responses = new[]
        {
            await Host.SendAsync(HttpMethod.Get, "/api/no-such-thing", null),
            await Host.SendAsync(HttpMethod.Delete, "/api/user", token),
            await Host.SendAsync(HttpMethod.Put, "/api/user", token, new { user = new { email = "nope" } }),
            await Host.SendAsync(HttpMethod.Post, "/api/users", null, new { nothing = true }),
            await Host.Client.PostAsync("/api/users", new StringContent("{not json", System.Text.Encoding.UTF8, "application/json")),
        };
        foreach (var response in responses)
        {
            Assert.True((int)response.StatusCode >= 400);
            var body = (await TestHost.JsonAsync(response)).AsObject();
            Assert.Equal(["errors"], body.Select(static p => p.Key));
        }
    }
}
