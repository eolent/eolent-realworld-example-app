using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace RealWorld.Host.Tests;

/// <summary>Stage RW6: the public site (site/, http://localhost:3000) calls the API from another origin. The host allows that origin in Development only (Site:Origins).</summary>
public sealed class SiteCorsTests
{
    private const string SiteOrigin = "http://localhost:3000";

    private static async Task<HttpResponseMessage> PreflightAsync(TestHost host, string origin, string path = "/api/user")
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "PUT");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        return await host.Client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> GetAsync(TestHost host, string origin, string path)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Origin", origin);
        return await host.Client.SendAsync(request);
    }

    private static string? AllowedOrigin(HttpResponseMessage response)
        => response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values) ? values.Single() : null;

    [Fact]
    public async Task A_Production_host_allows_no_other_origin()
    {
        await using var database = await TestDatabase.CreateAsync();
        // The development setting is ignored outside Development, even when it is given.
        await using var host = await TestHost.StartAsync(database.ConnectionString, new System.Collections.Generic.Dictionary<string, string?> { ["Site:Origins:0"] = SiteOrigin });

        using var preflight = await PreflightAsync(host, SiteOrigin);
        Assert.Null(AllowedOrigin(preflight));
        Assert.NotEqual(HttpStatusCode.NoContent, preflight.StatusCode);
        using var read = await GetAsync(host, SiteOrigin, "/api/tags");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Null(AllowedOrigin(read));
    }

    [Fact]
    public async Task A_Development_host_allows_the_site_and_nobody_else()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var host = await TestHost.StartAsync(database.ConnectionString, environment: "Development");

        // The preflight of a change with a token is answered before authentication.
        using var preflight = await PreflightAsync(host, SiteOrigin);
        Assert.Equal(HttpStatusCode.NoContent, preflight.StatusCode);
        Assert.Equal(SiteOrigin, AllowedOrigin(preflight));
        var headers = string.Join(",", preflight.Headers.GetValues("Access-Control-Allow-Headers")).ToLowerInvariant();
        Assert.Contains("authorization", headers, System.StringComparison.Ordinal);
        Assert.Contains("content-type", headers, System.StringComparison.Ordinal);

        // A refusal carries the header too, so the site can read the 401 and its RealWorld body.
        using var refused = await GetAsync(host, SiteOrigin, "/api/user");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(SiteOrigin, AllowedOrigin(refused));
        Assert.Equal("{\"errors\":{\"token\":[\"is missing\"]}}", await refused.Content.ReadAsStringAsync());

        // Another origin gets nothing.
        using var other = await PreflightAsync(host, "http://evil.example");
        Assert.Null(AllowedOrigin(other));
        using var otherRead = await GetAsync(host, "http://evil.example", "/api/tags");
        Assert.Null(AllowedOrigin(otherRead));
    }
}
