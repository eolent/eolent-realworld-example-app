using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace RealWorld.Integration.Tests;

/// <summary>Decisions 3, 4, 6 and 7 on the running application.</summary>
public sealed class AccountTests
{
    [Fact]
    public async Task No_secret_is_in_a_log_line_an_outbox_row_an_audit_entry_or_an_event()
    {
        var password = "Pw-" + Guid.NewGuid().ToString("N");
        var user = await App.RegisterAsync("sec", password);
        await App.PutAsync("/api/user", new { user = new { password = password + "x" } }, user.Token);
        var hash = (string)(await App.ScalarAsync("select \"PasswordHash\" from conduit_accounts where \"Username\" = @u", null, ("u", user.Username)))!;
        var hashPart = hash.Split('$')[3];
        await Task.Delay(1000);
        foreach (var secret in new[] { password, hashPart, "development-only-signing-key-of-realworld", App.ModeratorPassword })
        {
            Assert.Equal(0L, await App.ScalarAsync("select count(*) from eolent_outbox t where t::text like '%' || @s || '%'", null, ("s", secret)));
            Assert.Equal(0L, await App.ScalarAsync("select count(*) from eolent_audit_entries t where t::text like '%' || @s || '%'", null, ("s", secret)));
        }

        var log = Path.Combine(App.Root, ".dev", "host.log");
        if (File.Exists(log))
        {
            using var stream = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var text = await new StreamReader(stream).ReadToEndAsync();
            Assert.DoesNotContain(password, text, StringComparison.Ordinal);
            Assert.DoesNotContain(hashPart, text, StringComparison.Ordinal);
            Assert.DoesNotContain(App.ModeratorPassword, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_audit_log_records_the_creation_of_an_account_with_the_hash_redacted()
    {
        var trace = Guid.NewGuid().ToString("N");
        var name = App.Unique("aud");
        var r = await App.SendAsync(HttpMethod.Post, "/api/users", new { user = new { username = name, email = name + "@test.local", password = "password123" } }, headers: new System.Collections.Generic.Dictionary<string, string> { ["traceparent"] = $"00-{trace}-00f067aa0ba902b7-01" });
        Assert.Equal(201, r.Status);
        var moderator = await App.ModeratorAsync();
        JsonNode? entry = null;
        for (var i = 0; i < 50 && entry is null; i++)
        {
            var log = await App.GetAsync($"/api/v1/audit-logs?filter[traceId]={trace}", moderator);
            entry = log.Json["items"]!.AsArray().FirstOrDefault(e => e!["kind"]!.GetValue<string>() == "create");
            if (entry is null)
            {
                await Task.Delay(200);
            }
        }

        Assert.NotNull(entry);
        Assert.Equal("Conduit.Account", entry!["resource"]!["type"]!.GetValue<string>());
        var change = entry["changes"]!.AsArray().Single(c => c!["path"]!.GetValue<string>() == "/passwordHash");
        Assert.True(change!["redacted"]!.GetValue<bool>());
        Assert.Null(change["new"]);
        Assert.DoesNotContain("pbkdf2", entry.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_description_names_neither_the_hash_nor_the_flag_and_the_moderator_list_has_the_email_only()
    {
        var description = await App.GetAsync("/openapi/v1.json");
        Assert.Equal(200, description.Status);
        Assert.DoesNotContain("passwordHash", description.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("isModerator", description.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"/api/users", description.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"/api/articles", description.Text, StringComparison.Ordinal);

        var user = await App.RegisterAsync("lst");
        var list = await App.GetAsync("/api/v1/accounts?limit=200", await App.ModeratorAsync());
        Assert.Equal(200, list.Status);
        var item = list.Json["items"]!.AsArray().Single(i => i!["username"]!.GetValue<string>() == user.Username)!.AsObject();
        Assert.Equal(user.Email, item["email"]!.GetValue<string>());
        Assert.DoesNotContain(item, p => p.Key.Contains("hash", StringComparison.OrdinalIgnoreCase) || p.Key.Contains("moderator", StringComparison.OrdinalIgnoreCase) || p.Key.Contains("password", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_members_native_account_list_and_get_are_403()
    {
        var member = await App.RegisterAsync("mem");
        var id = await App.AccountIdAsync(member.Username);
        Assert.Equal(403, (await App.GetAsync("/api/v1/accounts", member.Token)).Status);
        Assert.Equal(403, (await App.GetAsync($"/api/v1/accounts/{id}", member.Token)).Status);
        Assert.Equal(403, (await App.SendAsync(HttpMethod.Get, $"/api/v1/accounts/{id}", token: member.Token, scheme: "Bearer")).Status);
    }

    [Fact]
    public async Task No_api_response_contains_another_persons_email()
    {
        var a = await App.RegisterAsync("ea");
        var b = await App.RegisterAsync("eb");
        var slug = await App.CreateArticleAsync(b.Token, "Mail check", ["mail"]);
        await App.PostAsync($"/api/articles/{slug}/comments", new { comment = new { body = "hi" } }, b.Token);
        await App.PostAsync($"/api/articles/{slug}/favorite", null, b.Token);
        await App.PostAsync($"/api/profiles/{b.Username}/follow", null, a.Token);
        var responses = new[]
        {
            await App.GetAsync($"/api/profiles/{b.Username}", a.Token),
            await App.GetAsync($"/api/articles/{slug}", a.Token),
            await App.GetAsync($"/api/articles?author={b.Username}", a.Token),
            await App.GetAsync($"/api/articles?favorited={b.Username}", a.Token),
            await App.GetAsync("/api/articles/feed", a.Token),
            await App.GetAsync($"/api/articles/{slug}/comments", a.Token),
            await App.GetAsync("/api/tags", a.Token),
            await App.GetAsync("/api/user", a.Token),
            await App.PostAsync($"/api/profiles/{b.Username}/follow", null, a.Token),
            await App.PostAsync($"/api/articles/{slug}/favorite", null, a.Token),
        };
        foreach (var r in responses)
        {
            Assert.Equal(200, r.Status);
            Assert.DoesNotContain(b.Email, r.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"email\"", r.Text.Replace($"\"email\":\"{a.Email}\"", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Put_user_with_isModerator_leaves_the_flag_false()
    {
        var member = await App.RegisterAsync("flag");
        var r = await App.PutAsync("/api/user", "{\"user\":{\"bio\":\"b\",\"isModerator\":true,\"IsModerator\":true,\"is_moderator\":true}}", member.Token);
        Assert.Equal(200, r.Status);
        Assert.Equal(5, r.Json["user"]!.AsObject().Count);
        Assert.Equal(false, await App.ScalarAsync("select \"IsModerator\" from conduit_accounts where \"Username\" = @u", null, ("u", member.Username)));
        await App.GrantsSettleAsync();
        var access = await App.GetAsync("/api/v1/me/access", member.Token);
        Assert.DoesNotContain("Conduit.Accounts.SetModerator", access.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_members_set_moderator_is_403_and_a_moderator_may_promote_and_demote()
    {
        var member = await App.RegisterAsync("pro");
        var other = await App.RegisterAsync("prt");
        var id = await App.AccountIdAsync(other.Username);
        Assert.Equal(403, (await App.PostAsync($"/api/v1/accounts/{id}/actions/set-moderator", new { moderator = true }, member.Token)).Status);
        Assert.Equal(false, await App.ScalarAsync("select \"IsModerator\" from conduit_accounts where \"Id\" = @i", null, ("i", id)));

        var moderator = await App.ModeratorAsync();
        var promoted = await App.PostAsync($"/api/v1/accounts/{id}/actions/set-moderator", new { moderator = true }, moderator);
        Assert.Equal(200, promoted.Status);
        Assert.Equal(true, await App.ScalarAsync("select \"IsModerator\" from conduit_accounts where \"Id\" = @i", null, ("i", id)));
        await App.GrantsSettleAsync();
        Assert.Contains("Conduit.Articles.Moderate", (await App.GetAsync("/api/v1/me/access", other.Token)).Text, StringComparison.Ordinal);

        Assert.Equal(200, (await App.PostAsync($"/api/v1/accounts/{id}/actions/set-moderator", new { moderator = false }, moderator)).Status);
        Assert.Equal(false, await App.ScalarAsync("select \"IsModerator\" from conduit_accounts where \"Id\" = @i", null, ("i", id)));
        await App.GrantsSettleAsync();
        Assert.DoesNotContain("Conduit.Articles.Moderate", (await App.GetAsync("/api/v1/me/access", other.Token)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Set_moderator_is_mapped_nowhere_under_the_surface()
    {
        var moderator = await App.ModeratorAsync();
        var r = await App.PostAsync("/api/accounts/x/actions/set-moderator", new { moderator = true }, moderator);
        Assert.Equal(404, r.Status);
        Assert.Equal("{\"errors\":{\"resource\":[\"not found\"]}}", r.Text);
    }

    [Fact]
    public async Task Both_token_schemes_are_read_and_a_bad_token_is_401_in_the_surface_shape()
    {
        var user = await App.RegisterAsync("sch");
        Assert.Equal(200, (await App.SendAsync(HttpMethod.Get, "/api/user", token: user.Token, scheme: "Token")).Status);
        Assert.Equal(200, (await App.SendAsync(HttpMethod.Get, "/api/user", token: user.Token, scheme: "Bearer")).Status);
        var bad = await App.SendAsync(HttpMethod.Get, "/api/user", token: user.Token + "x");
        Assert.Equal(401, bad.Status);
        Assert.Equal("{\"errors\":{\"token\":[\"is invalid\"]}}", bad.Text);
        var native = await App.GetAsync("/api/v1/me/access");
        Assert.Equal(401, native.Status);
        Assert.Equal("application/problem+json", native.ContentType);
    }
}
