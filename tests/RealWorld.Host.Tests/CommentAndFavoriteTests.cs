using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace RealWorld.Host.Tests;

/// <summary>
/// Stage RW4 through HTTP and the real database, beyond the Hurl files: a member cannot delete another's comment through either surface; a moderator's native delete of another's comment succeeds (and only
/// natively); no e-mail address in a comment or its author on either surface; deleting an article takes its comments and favorites; concurrent favorites of one article by one account leave one row and no error;
/// favorite counts are queries.
/// </summary>
public sealed class CommentAndFavoriteTests(HostFixture fixture) : IClassFixture<HostFixture>
{
    private TestHost Host => fixture.Host;

    private static string Unique(string prefix) => prefix + "_" + Guid.NewGuid().ToString("N")[..10];

    private async Task<string> ArticleAsync(string token, string title = "Commented")
    {
        var response = await Host.SendAsync(HttpMethod.Post, "/api/articles", token, new { article = new { title, description = "d", body = "b" } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await TestHost.JsonAsync(response))["article"]!["slug"]!.GetValue<string>();
    }

    private async Task<JsonObject> CommentAsync(string token, string slug, string body = "A comment")
    {
        var response = await Host.SendAsync(HttpMethod.Post, $"/api/articles/{slug}/comments", token, new { comment = new { body } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await TestHost.JsonAsync(response))["comment"]!.AsObject();
    }

    private async Task<long> CountAsync(string sql)
        => long.Parse((await fixture.Database.TextsAsync(sql)).Single(), CultureInfo.InvariantCulture);

    private async Task<string> CommentIdAsync(long number)
        => (await fixture.Database.TextsAsync($"SELECT \"Id\" FROM conduit_comments WHERE \"Number\" = {number}")).Single();

    private async Task<string> ArticleIdAsync(string slug)
        => (await fixture.Database.TextsAsync($"SELECT \"Id\" FROM conduit_articles WHERE \"Slug\" = '{slug}'")).Single();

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
    public async Task A_member_cannot_delete_another_members_comment_through_either_surface()
    {
        var (ownerToken, _) = await Host.RegisterAsync(Unique("owner"));
        var (otherToken, _) = await Host.RegisterAsync(Unique("other"));
        var slug = await ArticleAsync(ownerToken);
        var number = (await CommentAsync(ownerToken, slug, "mine"))["id"]!.GetValue<long>();
        var id = await CommentIdAsync(number);

        var surface = await Host.SendAsync(HttpMethod.Delete, $"/api/articles/{slug}/comments/{number}", otherToken);
        Assert.Equal(HttpStatusCode.Forbidden, surface.StatusCode);
        Assert.Equal("""{"errors":{"comment":["forbidden"]}}""", await surface.Content.ReadAsStringAsync());

        // Natively the member holds Conduit.Comments.Delete, so the endpoint lets it in, and the use case refuses another's comment.
        var get = await NativeAsync(HttpMethod.Get, "/api/v1/comments/" + id, otherToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var native = await NativeAsync(HttpMethod.Delete, "/api/v1/comments/" + id, otherToken, ifMatch: get.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.Forbidden, native.StatusCode);
        Assert.Equal("application/problem+json", native.Content.Headers.ContentType!.MediaType);

        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM conduit_comments WHERE \"Id\" = '{id}'"));
    }

    [Fact]
    public async Task A_moderator_deletes_another_members_comment_through_the_native_delete_and_not_through_the_surface()
    {
        var (ownerToken, _) = await Host.RegisterAsync(Unique("owner"));
        var slug = await ArticleAsync(ownerToken);
        var number = (await CommentAsync(ownerToken, slug, "spam"))["id"]!.GetValue<long>();
        var id = await CommentIdAsync(number);
        var moderator = await fixture.ModeratorTokenAsync();

        var surface = await Host.SendAsync(HttpMethod.Delete, $"/api/articles/{slug}/comments/{number}", moderator);
        Assert.Equal(HttpStatusCode.Forbidden, surface.StatusCode);
        Assert.Equal(1, await CountAsync($"SELECT count(*) FROM conduit_comments WHERE \"Id\" = '{id}'"));

        var withoutVersion = await NativeAsync(HttpMethod.Delete, "/api/v1/comments/" + id, moderator);
        Assert.Equal((HttpStatusCode)428, withoutVersion.StatusCode);
        var get = await NativeAsync(HttpMethod.Get, "/api/v1/comments/" + id, moderator);
        var deleted = await NativeAsync(HttpMethod.Delete, "/api/v1/comments/" + id, moderator, ifMatch: get.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM conduit_comments WHERE \"Id\" = '{id}'"));
        var list = await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, $"/api/articles/{slug}/comments", null));
        Assert.Empty(list["comments"]!.AsArray());
    }

    [Fact]
    public async Task No_e_mail_address_is_in_a_comment_or_its_author_on_either_surface()
    {
        var author = Unique("commenter");
        var (authorToken, _) = await Host.RegisterAsync(author);
        var (readerToken, _) = await Host.RegisterAsync(Unique("reader"));
        await Host.SendAsync(HttpMethod.Post, $"/api/profiles/{author}/follow", readerToken);
        var slug = await ArticleAsync(authorToken);
        var created = await CommentAsync(authorToken, slug, "Hello there");
        var id = await CommentIdAsync(created["id"]!.GetValue<long>());

        var bodies = new List<string> { created.ToJsonString() };
        foreach (var token in new[] { null, readerToken, authorToken })
        {
            var response = await Host.SendAsync(HttpMethod.Get, $"/api/articles/{slug}/comments", token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            bodies.Add(await response.Content.ReadAsStringAsync());
        }

        var moderator = await fixture.ModeratorTokenAsync();
        bodies.Add(await (await NativeAsync(HttpMethod.Get, "/api/v1/comments/" + id, moderator)).Content.ReadAsStringAsync());
        bodies.Add(await (await NativeAsync(HttpMethod.Get, "/api/v1/comments", moderator)).Content.ReadAsStringAsync());
        foreach (var body in bodies)
        {
            Assert.DoesNotContain("@", body, StringComparison.Ordinal);
            Assert.DoesNotContain("email", body, StringComparison.OrdinalIgnoreCase);
        }

        // The author has exactly the four properties of a profile, and following is per caller.
        var seen = (await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, $"/api/articles/{slug}/comments", readerToken)))["comments"]![0]!["author"]!.AsObject();
        Assert.Equal(["bio", "following", "image", "username"], seen.Select(static p => p.Key).Order(StringComparer.Ordinal));
        Assert.True(seen["following"]!.GetValue<bool>());
        var anonymous = (await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, $"/api/articles/{slug}/comments", null)))["comments"]![0]!["author"]!;
        Assert.False(anonymous["following"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Deleting_an_article_takes_its_comments_and_favorites_with_it()
    {
        var (ownerToken, _) = await Host.RegisterAsync(Unique("owner"));
        var (fanToken, _) = await Host.RegisterAsync(Unique("fan"));
        var slug = await ArticleAsync(ownerToken);
        var articleId = await ArticleIdAsync(slug);
        await CommentAsync(ownerToken, slug, "one");
        await CommentAsync(fanToken, slug, "two");
        Assert.Equal(HttpStatusCode.OK, (await Host.SendAsync(HttpMethod.Post, $"/api/articles/{slug}/favorite", fanToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Host.SendAsync(HttpMethod.Post, $"/api/articles/{slug}/favorite", ownerToken)).StatusCode);
        Assert.Equal(2, await CountAsync($"SELECT count(*) FROM conduit_comments WHERE \"ArticleId\" = '{articleId}'"));
        Assert.Equal(2, await CountAsync($"SELECT count(*) FROM conduit_favorites WHERE \"ArticleId\" = '{articleId}'"));

        Assert.Equal(HttpStatusCode.NoContent, (await Host.SendAsync(HttpMethod.Delete, "/api/articles/" + slug, ownerToken)).StatusCode);
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM conduit_comments WHERE \"ArticleId\" = '{articleId}'"));
        Assert.Equal(0, await CountAsync($"SELECT count(*) FROM conduit_favorites WHERE \"ArticleId\" = '{articleId}'"));
        var gone = await Host.SendAsync(HttpMethod.Get, $"/api/articles/{slug}/comments", null);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal("""{"errors":{"article":["not found"]}}""", await gone.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Concurrent_favorites_of_one_article_by_one_account_succeed_with_one_row_and_concurrent_unfavorites_too()
    {
        var (ownerToken, _) = await Host.RegisterAsync(Unique("owner"));
        var (fanToken, _) = await Host.RegisterAsync(Unique("fan"));
        var slug = await ArticleAsync(ownerToken);
        var articleId = await ArticleIdAsync(slug);
        for (var round = 0; round < 3; round++)
        {
            var favorites = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Host.SendAsync(HttpMethod.Post, $"/api/articles/{slug}/favorite", fanToken)));
            foreach (var response in favorites)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var article = (await TestHost.JsonAsync(response))["article"]!;
                Assert.True(article["favorited"]!.GetValue<bool>());
                Assert.Equal(1, article["favoritesCount"]!.GetValue<int>());
            }

            Assert.Equal(1, await CountAsync($"SELECT count(*) FROM conduit_favorites WHERE \"ArticleId\" = '{articleId}'"));

            var unfavorites = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Host.SendAsync(HttpMethod.Delete, $"/api/articles/{slug}/favorite", fanToken)));
            foreach (var response in unfavorites)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var article = (await TestHost.JsonAsync(response))["article"]!;
                Assert.False(article["favorited"]!.GetValue<bool>());
                Assert.Equal(0, article["favoritesCount"]!.GetValue<int>());
            }

            Assert.Equal(0, await CountAsync($"SELECT count(*) FROM conduit_favorites WHERE \"ArticleId\" = '{articleId}'"));
        }
    }

    [Fact]
    public async Task Favorites_are_counted_per_article_and_favorited_is_per_caller_in_reads_and_lists()
    {
        var (ownerToken, _) = await Host.RegisterAsync(Unique("owner"));
        var fan = Unique("fan");
        var (fanToken, _) = await Host.RegisterAsync(fan);
        var (otherToken, _) = await Host.RegisterAsync(Unique("other"));
        var slug = await ArticleAsync(ownerToken, "Liked");
        await ArticleAsync(ownerToken, "Not liked");
        await Host.SendAsync(HttpMethod.Post, $"/api/articles/{slug}/favorite", fanToken);
        await Host.SendAsync(HttpMethod.Post, $"/api/articles/{slug}/favorite", otherToken);

        var byFan = await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, "/api/articles/" + slug, fanToken));
        Assert.True(byFan["article"]!["favorited"]!.GetValue<bool>());
        Assert.Equal(2, byFan["article"]!["favoritesCount"]!.GetValue<int>());
        var byOwner = await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, "/api/articles/" + slug, ownerToken));
        Assert.False(byOwner["article"]!["favorited"]!.GetValue<bool>());
        Assert.Equal(2, byOwner["article"]!["favoritesCount"]!.GetValue<int>());

        var list = await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, "/api/articles?favorited=" + fan, null));
        Assert.Equal(1, list["articlesCount"]!.GetValue<int>());
        Assert.Equal(slug, list["articles"]![0]!["slug"]!.GetValue<string>());
        Assert.Equal(2, list["articles"]![0]!["favoritesCount"]!.GetValue<int>());
        Assert.False(list["articles"]![0]!["favorited"]!.GetValue<bool>());

        var unknown = await Host.SendAsync(HttpMethod.Post, $"/api/articles/no-such-{Guid.NewGuid():N}/favorite", fanToken);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("""{"errors":{"article":["not found"]}}""", await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_native_comment_operations_need_a_caller_and_write_the_callers_comment()
    {
        var (token, _) = await Host.RegisterAsync(Unique("native"));
        var slug = await ArticleAsync(token);
        var articleId = await ArticleIdAsync(slug);

        var anonymous = await Host.Client.GetAsync(new Uri("/api/v1/comments", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/comments") { Content = JsonContent.Create(new { articleId, body = "natively" }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString());
        var created = await Host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var comment = await TestHost.JsonAsync(created);
        Assert.Equal(articleId, comment["articleId"]!.GetValue<string>());
        Assert.True(comment["number"]!.GetValue<long>() > 0);

        var surface = await TestHost.JsonAsync(await Host.SendAsync(HttpMethod.Get, $"/api/articles/{slug}/comments", null));
        Assert.Equal(comment["number"]!.GetValue<long>(), surface["comments"]![0]!["id"]!.GetValue<long>());

        // There is no change of a comment: no PATCH operation.
        var patch = await NativeAsync(HttpMethod.Patch, "/api/v1/comments/" + comment["id"]!.GetValue<string>(), token, new { body = "changed" });
        Assert.Equal(HttpStatusCode.MethodNotAllowed, patch.StatusCode);
    }
}
