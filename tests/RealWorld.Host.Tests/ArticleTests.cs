using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using RealWorld.Conduit.Api;
using Eolent.Kernel.Errors;

namespace RealWorld.Host.Tests;

/// <summary>
/// Stage RW3 through HTTP and the real database, beyond the Hurl files: no e-mail address in an article, an author, a list, the feed or the tags; ownership on both surfaces; the moderator's native delete;
/// concurrent changes without a version that must not fail; the native operations' contract.
/// </summary>
public sealed class ArticleTests(HostFixture fixture) : IClassFixture<HostFixture>
{
    private TestHost Host => fixture.Host;

    private static string Unique(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N")[..10];

    private async Task<JsonObject> WriteAsync(string token, string title, params string[] tags)
    {
        var response = await Host.SendAsync(HttpMethod.Post, "/api/articles", token, new { article = new { title, description = "about " + title, body = "the body of " + title, tagList = tags } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await TestHost.JsonAsync(response))["article"]!.AsObject();
    }

    private async Task<string> IdOfAsync(string slug)
        => (await fixture.Database.TextsAsync($"SELECT \"Id\" FROM conduit_articles WHERE \"Slug\" = '{slug}'")).Single();

    private async Task<string?> BodyInDatabaseAsync(string slug)
        => (await fixture.Database.TextsAsync($"SELECT \"Body\" FROM conduit_articles WHERE \"Slug\" = '{slug}'")).SingleOrDefault();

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
    public async Task No_e_mail_address_is_in_an_article_an_author_a_list_the_feed_or_the_tags()
    {
        var author = Unique("writer");
        var reader = Unique("reader");
        var (authorToken, _) = await Host.RegisterAsync(author);
        var (readerToken, _) = await Host.RegisterAsync(reader);
        await Host.SendAsync(HttpMethod.Post, $"/api/profiles/{author}/follow", readerToken);
        var article = await WriteAsync(authorToken, "Private addresses", "privacy");
        var slug = article["slug"]!.GetValue<string>();

        var bodies = new List<string> { article.ToJsonString() };
        foreach (var (path, token) in new[]
        {
            ("/api/articles/" + slug, (string?)null), ("/api/articles/" + slug, readerToken), ("/api/articles", null), ("/api/articles?author=" + author, readerToken),
            ("/api/articles?tag=privacy", null), ("/api/articles/feed", readerToken), ("/api/tags", null),
        })
        {
            var response = await Host.SendAsync(HttpMethod.Get, path, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            bodies.Add(await response.Content.ReadAsStringAsync());
        }

        var moderator = await fixture.ModeratorTokenAsync();
        var native = await NativeAsync(HttpMethod.Get, "/api/v1/articles/" + await IdOfAsync(slug), moderator);
        Assert.Equal(HttpStatusCode.OK, native.StatusCode);
        bodies.Add(await native.Content.ReadAsStringAsync());
        bodies.Add(await (await NativeAsync(HttpMethod.Get, "/api/v1/articles", moderator)).Content.ReadAsStringAsync());

        foreach (var body in bodies)
        {
            Assert.DoesNotContain("@", body, StringComparison.Ordinal);
            Assert.DoesNotContain("email", body, StringComparison.OrdinalIgnoreCase);
        }

        // The author of an article has exactly the four properties of a profile.
        var shown = (await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, "/api/articles/" + slug, readerToken)))["article"]!["author"]!.AsObject();
        Assert.Equal(["bio", "following", "image", "username"], shown.Select(static p => p.Key).Order(StringComparer.Ordinal));
        Assert.True(shown["following"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_member_cannot_change_or_delete_another_members_article_through_either_surface()
    {
        var (ownerToken, _) = await Host.RegisterAsync(Unique("owner"));
        var (otherToken, _) = await Host.RegisterAsync(Unique("other"));
        var slug = (await WriteAsync(ownerToken, "Owned", "mine"))["slug"]!.GetValue<string>();
        var id = await IdOfAsync(slug);

        var put = await Host.SendAsync(HttpMethod.Put, "/api/articles/" + slug, otherToken, new { article = new { body = "hijacked" } });
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
        Assert.Equal("""{"errors":{"article":["forbidden"]}}""", await put.Content.ReadAsStringAsync());
        var delete = await Host.SendAsync(HttpMethod.Delete, "/api/articles/" + slug, otherToken);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal("""{"errors":{"article":["forbidden"]}}""", await delete.Content.ReadAsStringAsync());

        // The native operations: the member holds Update and Delete, so the endpoint lets it in, and the use case refuses another's article.
        var get = await NativeAsync(HttpMethod.Get, "/api/v1/articles/" + id, otherToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var etag = get.Headers.ETag!.Tag;
        var patch = await NativeAsync(HttpMethod.Patch, "/api/v1/articles/" + id, otherToken, new { body = "hijacked" });
        Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
        Assert.Equal("application/problem+json", patch.Content.Headers.ContentType!.MediaType);
        var nativeDelete = await NativeAsync(HttpMethod.Delete, "/api/v1/articles/" + id, otherToken, ifMatch: etag);
        Assert.Equal(HttpStatusCode.Forbidden, nativeDelete.StatusCode);

        Assert.Equal("the body of Owned", await BodyInDatabaseAsync(slug));
    }

    [Fact]
    public async Task A_moderator_deletes_another_members_article_through_the_native_delete_and_not_through_the_surface()
    {
        var (ownerToken, _) = await Host.RegisterAsync(Unique("owner"));
        var slug = (await WriteAsync(ownerToken, "To be moderated", "spam"))["slug"]!.GetValue<string>();
        var id = await IdOfAsync(slug);
        var moderator = await fixture.ModeratorTokenAsync();

        var surface = await Host.SendAsync(HttpMethod.Delete, "/api/articles/" + slug, moderator);
        Assert.Equal(HttpStatusCode.Forbidden, surface.StatusCode);
        var change = await NativeAsync(HttpMethod.Patch, "/api/v1/articles/" + id, moderator, new { body = "edited by a moderator" });
        Assert.Equal(HttpStatusCode.Forbidden, change.StatusCode);
        Assert.NotNull(await BodyInDatabaseAsync(slug));

        var withoutVersion = await NativeAsync(HttpMethod.Delete, "/api/v1/articles/" + id, moderator);
        Assert.Equal((HttpStatusCode)428, withoutVersion.StatusCode);
        var etag = (await NativeAsync(HttpMethod.Get, "/api/v1/articles/" + id, moderator)).Headers.ETag!.Tag;
        var delete = await NativeAsync(HttpMethod.Delete, "/api/v1/articles/" + id, moderator, ifMatch: etag);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Null(await BodyInDatabaseAsync(slug));
        Assert.Empty(await fixture.Database.TextsAsync($"SELECT \"Tag\" FROM conduit_article_tags WHERE \"ArticleId\" = '{id}'"));
        Assert.Equal(HttpStatusCode.NotFound, (await Host.SendAsync(HttpMethod.Get, "/api/articles/" + slug, null)).StatusCode);
    }

    [Fact]
    public async Task Concurrent_PUTs_of_one_article_without_a_version_all_succeed_and_one_of_them_is_the_result()
    {
        var (token, _) = await Host.RegisterAsync(Unique("racer"));
        var slug = (await WriteAsync(token, "Contended", "start"))["slug"]!.GetValue<string>();
        for (var round = 0; round < 3; round++)
        {
            var bodies = Enumerable.Range(0, 8).Select(i => $"round {round} writer {i}").ToList();
            var responses = await Task.WhenAll(bodies.Select((body, i) => Host.SendAsync(HttpMethod.Put, "/api/articles/" + slug, token, new { article = new { body, tagList = new[] { "shared", "w" + i } } })));
            foreach (var response in responses)
            {
                Assert.True(response.StatusCode == HttpStatusCode.OK, $"A concurrent PUT answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            }

            var final = (await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, "/api/articles/" + slug, null)))["article"]!.AsObject();
            var winner = bodies.IndexOf(final["body"]!.GetValue<string>());
            Assert.True(winner >= 0);

            // The tags are those of the same writer as the body: each change is whole.
            Assert.Equal(["shared", "w" + winner], final["tagList"]!.AsArray().Select(static t => t!.GetValue<string>()));
        }
    }

    [Fact]
    public async Task Concurrent_native_PATCHes_without_If_Match_all_succeed()
    {
        var (token, _) = await Host.RegisterAsync(Unique("patcher"));
        var slug = (await WriteAsync(token, "Patched"))["slug"]!.GetValue<string>();
        var id = await IdOfAsync(slug);
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => NativeAsync(HttpMethod.Patch, "/api/v1/articles/" + id, token, new { description = "patch " + i })));
        Assert.All(responses, static r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.All(responses, static r => Assert.NotNull(r.Headers.ETag));
    }

    [Fact]
    public async Task The_native_update_is_declared_as_retrying_and_the_delete_as_needing_If_Match()
    {
        var description = await TestHost.JsonAsync(await Host.Client.GetAsync("/openapi/v1.json"));
        var item = description["paths"]!["/api/v1/articles/{articleId}"]!;
        Assert.NotNull(item["patch"]!["responses"]!["503"]);
        Assert.Null(item["patch"]!["responses"]!["428"]);
        Assert.NotNull(item["delete"]!["responses"]!["428"]);
        Assert.DoesNotContain("\"/api/articles", description.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void An_exhausted_retry_is_answered_503_in_the_format_of_the_surface()
    {
        var (status, errors) = RealWorldErrors.Map(new EolentUnavailableException(), new PathString("/api/articles/some-slug"));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status);
        Assert.Equal(["is busy, try again"], errors["server"]);
        Assert.Single(errors);
    }

    [Fact]
    public async Task Paging_parameters_that_are_not_whole_numbers_are_invalid_in_the_format_of_the_surface()
    {
        foreach (var (query, field) in new[] { ("limit=abc", "limit"), ("offset=-1", "offset"), ("limit=0", "limit") })
        {
            var response = await Host.SendAsync(HttpMethod.Get, "/api/articles?" + query, null);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal("{\"errors\":{\"" + field + "\":[\"is invalid\"]}}", await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task A_member_reads_articles_natively_and_the_native_list_has_no_body()
    {
        var (token, _) = await Host.RegisterAsync(Unique("native"));
        await WriteAsync(token, "Natively listed", "n");
        var list = await NativeAsync(HttpMethod.Get, "/api/v1/articles?limit=5", token);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var items = (await TestHost.JsonAsync(list))["items"]!.AsArray();
        Assert.NotEmpty(items);
        Assert.All(items, static i => Assert.Null(i!["body"]));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Host.Client.GetAsync("/api/v1/articles")).StatusCode);
    }
}
