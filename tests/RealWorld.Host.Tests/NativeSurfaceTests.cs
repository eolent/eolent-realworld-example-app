using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;

namespace RealWorld.Host.Tests;

/// <summary>
/// Stage RW5: the native surface as a first-class Eolent API. The description lists the native operations and none of /api/*; the native article PATCH evaluates an If-Match that is sent; moderators read
/// the audit log and members do not; the development helper of the conformance suite refuses to run outside Development or with another key, and prepares tenant B in Development.
/// </summary>
public sealed class NativeSurfaceTests(HostFixture fixture) : IClassFixture<HostFixture>
{
    private TestHost Host => fixture.Host;

    private static string Unique(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N")[..10];

    private async Task<HttpResponseMessage> NativeAsync(HttpMethod method, string path, string token, object? body = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await Host.Client.SendAsync(request);
    }

    [Fact]
    public async Task The_description_lists_the_native_operations_of_Account_Article_and_Comment_and_no_RealWorld_route()
    {
        var description = await TestHost.JsonAsync(await Host.Client.GetAsync("/openapi/v1.json"));
        var operations = description["paths"]!.AsObject()
            .SelectMany(static path => path.Value!.AsObject().Where(static m => m.Value is JsonObject o && o["operationId"] is not null).Select(m => (Path: path.Key, Id: m.Value!["operationId"]!.GetValue<string>())))
            .ToList();
        string[] expected =
        [
            "conduitAccountsList", "conduitAccountsGet", "conduitAccountsUpdate", "conduitAccountsSetModerator",
            "conduitArticlesList", "conduitArticlesGet", "conduitArticlesCreate", "conduitArticlesUpdate", "conduitArticlesDelete",
            "conduitCommentsList", "conduitCommentsGet", "conduitCommentsCreate", "conduitCommentsDelete",
            "conduitMeAccessGet",
        ];
        Assert.All(expected, id => Assert.Contains(operations, o => o.Id == id));
        Assert.DoesNotContain(operations, static o => o.Path.StartsWith("/api/", StringComparison.Ordinal) && !o.Path.StartsWith("/api/v1/", StringComparison.Ordinal));
        // Registration only, and no comment update.
        Assert.DoesNotContain(operations, static o => o.Id is "conduitAccountsCreate" or "conduitAccountsDelete" or "conduitCommentsUpdate");
    }

    [Fact]
    public async Task The_native_article_patch_needs_no_If_Match_but_refuses_a_stale_one()
    {
        var (token, _) = await Host.RegisterAsync(Unique("patcher"));
        var created = await NativeAsync(HttpMethod.Post, "/api/v1/articles", token, new { title = "first", description = "d", body = "b" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await TestHost.JsonAsync(created))["id"]!.GetValue<string>();
        var etag = created.Headers.ETag!.Tag;

        // Without If-Match: last write wins (decision 9).
        var free = await NativeAsync(HttpMethod.Patch, $"/api/v1/articles/{id}", token, new { title = "second" });
        Assert.Equal(HttpStatusCode.OK, free.StatusCode);

        // The If-Match of the first version is stale now: 412, and nothing changes.
        var stale = await NativeAsync(HttpMethod.Patch, $"/api/v1/articles/{id}", token, new { title = "third" }, etag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal("Eolent.PreconditionFailed", (await TestHost.JsonAsync(stale))["code"]!.GetValue<string>());
        Assert.Equal("second", (await TestHost.JsonAsync(await NativeAsync(HttpMethod.Get, $"/api/v1/articles/{id}", token)))["title"]!.GetValue<string>());

        // The current one is accepted.
        var current = await NativeAsync(HttpMethod.Patch, $"/api/v1/articles/{id}", token, new { title = "fourth" }, free.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal("fourth", (await TestHost.JsonAsync(current))["title"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_moderator_reads_the_audit_log_and_a_member_does_not()
    {
        var moderator = await fixture.ModeratorTokenAsync();
        var (member, _) = await Host.RegisterAsync(Unique("member"));
        Assert.Equal(HttpStatusCode.OK, (await NativeAsync(HttpMethod.Get, "/api/v1/audit-logs", moderator)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await NativeAsync(HttpMethod.Get, "/api/v1/audit-logs", member)).StatusCode);

        var memberAccess = (await TestHost.JsonAsync(await NativeAsync(HttpMethod.Get, "/api/v1/me/access", member)))["permissions"]!.AsArray().Select(static p => p!.GetValue<string>()).ToList();
        var moderatorAccess = (await TestHost.JsonAsync(await NativeAsync(HttpMethod.Get, "/api/v1/me/access", moderator)))["permissions"]!.AsArray().Select(static p => p!.GetValue<string>()).ToList();
        Assert.DoesNotContain(RealWorldGrantStore.AuditLogsRead, memberAccess);
        Assert.Contains(RealWorldGrantStore.AuditLogsRead, moderatorAccess);
        // A member holds Delete but neither Moderate permission, and no account permission (what the admin's screens are gated by).
        Assert.Contains("Conduit.Articles.Delete", memberAccess);
        Assert.DoesNotContain(memberAccess, static p => p.EndsWith(".Moderate", StringComparison.Ordinal) || p.StartsWith("Conduit.Accounts.", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Production", StartupChecks.DevelopmentSigningKey)]
    [InlineData("Staging", StartupChecks.DevelopmentSigningKey)]
    [InlineData("Development", TestHost.SigningKey)]
    [InlineData("Development", null)]
    public void The_development_helper_refuses_outside_Development_and_with_another_key(string environment, string? key)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [StartupChecks.SigningKeyKey] = key }).Build();
        Assert.NotNull(DevelopmentPrincipals.Refusal(new Environment(environment), configuration));
    }

    [Fact]
    public async Task A_Production_host_refuses_the_development_helper_before_it_touches_anything()
    {
        await using var database = await TestDatabase.CreateAsync();
        var app = TestHost.Build(TestHost.Settings(database.ConnectionString));
        await using (app)
        {
            Assert.Equal(2, await RealWorldHost.RunAsync(app, ["--dev-principals=0193a1b2-0000-7000-8000-00000000b0b0"]));
        }

        // No table was created: it refused before the database was used.
        Assert.Empty(await database.TextsAsync("SELECT tablename FROM pg_tables WHERE schemaname = 'public'"));
    }

    [Fact]
    public async Task In_Development_the_helper_creates_tenant_B_and_its_moderator_once()
    {
        await using var database = await TestDatabase.CreateAsync();
        // A first start creates the tenant of RealWorld and its first moderator.
        await (await TestHost.StartAsync(database.ConnectionString)).DisposeAsync();
        const string tenantB = "0193a1b2-0000-7000-8000-00000000b0b0";
        for (var run = 0; run < 2; run++)
        {
            var app = TestHost.Build(TestHost.Settings(database.ConnectionString, new Dictionary<string, string?> { [StartupChecks.SigningKeyKey] = StartupChecks.DevelopmentSigningKey }), environment: "Development");
            await using (app)
            {
                Assert.Equal(0, await RealWorldHost.RunAsync(app, [$"--dev-principals={tenantB}"]));
            }
        }

        Assert.Single(await database.TextsAsync($"SELECT \"Id\" FROM tenants_tenants WHERE \"Id\" = '{tenantB}'"));
        Assert.Equal(["conformance-b|True"], await database.TextsAsync($"SELECT \"Username\", \"IsModerator\" FROM conduit_accounts WHERE \"TenantId\" = '{tenantB}'"));
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "RealWorld.Host";

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
