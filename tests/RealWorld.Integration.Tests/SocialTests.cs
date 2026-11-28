using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace RealWorld.Integration.Tests;

/// <summary>Profiles and follows (RW2), articles (RW3), comments and favorites (RW4): the rules the Hurl files do not reach.</summary>
public sealed class SocialTests
{
    [Fact]
    public async Task Following_oneself_is_422_an_unknown_account_404_and_following_is_per_caller()
    {
        var a = await App.RegisterAsync("fa");
        var b = await App.RegisterAsync("fb");
        var c = await App.RegisterAsync("fc");
        var self = await App.PostAsync($"/api/profiles/{a.Username}/follow", null, a.Token);
        Assert.Equal(422, self.Status);
        Assert.Equal("{\"errors\":{\"username\":[\"is invalid\"]}}", self.Text);
        Assert.Equal(404, (await App.PostAsync("/api/profiles/nobody-" + Guid.NewGuid().ToString("N") + "/follow", null, a.Token)).Status);

        Assert.True((await App.PostAsync($"/api/profiles/{b.Username}/follow", null, a.Token)).Json["profile"]!["following"]!.GetValue<bool>());
        Assert.True((await App.PostAsync($"/api/profiles/{b.Username}/follow", null, a.Token)).Json["profile"]!["following"]!.GetValue<bool>());
        Assert.Equal(1L, await App.ScalarAsync("select count(*) from conduit_follows f join conduit_accounts x on x.\"Id\" = f.\"FollowerId\" where x.\"Username\" = @u", null, ("u", a.Username)));
        Assert.True((await App.GetAsync($"/api/profiles/{b.Username}", a.Token)).Json["profile"]!["following"]!.GetValue<bool>());
        Assert.False((await App.GetAsync($"/api/profiles/{b.Username}", c.Token)).Json["profile"]!["following"]!.GetValue<bool>());
        var anonymous = await App.GetAsync($"/api/profiles/{b.Username}");
        Assert.Equal(200, anonymous.Status);
        Assert.False(anonymous.Json["profile"]!["following"]!.GetValue<bool>());
        Assert.Equal(4, anonymous.Json["profile"]!.AsObject().Count);
    }

    [Fact]
    public async Task A_member_cannot_change_or_delete_anothers_article_through_either_surface()
    {
        var owner = await App.RegisterAsync("ow");
        var other = await App.RegisterAsync("ot");
        var slug = await App.CreateArticleAsync(owner.Token, "Owned");
        var id = await App.ArticleIdAsync(slug);
        Assert.Equal(403, (await App.PutAsync($"/api/articles/{slug}", new { article = new { body = "x" } }, other.Token)).Status);
        Assert.Equal(403, (await App.DeleteAsync($"/api/articles/{slug}", other.Token)).Status);
        var current = await App.GetAsync($"/api/v1/articles/{id}", other.Token);
        Assert.Equal(200, current.Status);
        var patch = await App.SendAsync(HttpMethod.Patch, $"/api/v1/articles/{id}", new { body = "x" }, other.Token, headers: new System.Collections.Generic.Dictionary<string, string> { ["If-Match"] = current.ETag! }, contentType: "application/merge-patch+json");
        Assert.Equal(403, patch.Status);
        Assert.Equal(403, (await App.DeleteAsync($"/api/v1/articles/{id}", other.Token)).Status);
        Assert.Equal("b", (await App.GetAsync($"/api/articles/{slug}")).Json["article"]!["body"]!.GetValue<string>());

        // The owner may, through both.
        var mine = await App.SendAsync(HttpMethod.Patch, $"/api/v1/articles/{id}", new { title = "Owned, renamed" }, owner.Token, headers: new System.Collections.Generic.Dictionary<string, string> { ["If-Match"] = current.ETag! }, contentType: "application/merge-patch+json");
        Assert.Equal(200, mine.Status);
        Assert.Equal(slug, mine.Json["slug"]!.GetValue<string>());
        Assert.Equal(204, (await App.DeleteAsync($"/api/articles/{slug}", owner.Token)).Status);
    }

    [Fact]
    public async Task A_moderators_native_delete_of_anothers_article_succeeds_and_takes_its_comments_and_favorites()
    {
        var owner = await App.RegisterAsync("mo");
        var fan = await App.RegisterAsync("mf");
        var slug = await App.CreateArticleAsync(owner.Token, "To moderate", ["x", "y"]);
        var id = await App.ArticleIdAsync(slug);
        Assert.Equal(201, (await App.PostAsync($"/api/articles/{slug}/comments", new { comment = new { body = "c" } }, fan.Token)).Status);
        Assert.Equal(200, (await App.PostAsync($"/api/articles/{slug}/favorite", null, fan.Token)).Status);
        var moderator = await App.ModeratorAsync();

        // On the RealWorld surface a moderator deletes only its own article: moderation is a native operation.
        Assert.Equal(403, (await App.DeleteAsync($"/api/articles/{slug}", moderator)).Status);
        Assert.Equal(204, (await App.DeleteAsync($"/api/v1/articles/{id}", moderator)).Status);
        Assert.Equal(404, (await App.GetAsync($"/api/articles/{slug}")).Status);
        foreach (var table in new[] { "conduit_comments", "conduit_favorites", "conduit_article_tags" })
        {
            Assert.Equal(0L, await App.ScalarAsync($"select count(*) from {table} where \"ArticleId\" = @a", null, ("a", id)));
        }
    }

    [Fact]
    public async Task Concurrent_puts_of_the_same_article_all_succeed()
    {
        var owner = await App.RegisterAsync("cp");
        var slug = await App.CreateArticleAsync(owner.Token, "Raced", ["t"]);
        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(i => App.PutAsync($"/api/articles/{slug}", new { article = new { body = $"body {i}", tagList = new[] { $"t{i}", "same" } } }, owner.Token)));
        Assert.All(results, r => Assert.Equal(200, r.Status));
        var final = await App.GetAsync($"/api/articles/{slug}");
        Assert.Equal(2, final.Json["article"]!["tagList"]!.AsArray().Count);
    }

    [Fact]
    public async Task Concurrent_users_updates_all_succeed()
    {
        var user = await App.RegisterAsync("cu");
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => App.PutAsync("/api/user", new { user = new { bio = $"bio {i}" } }, user.Token)));
        Assert.All(results, r => Assert.Equal(200, r.Status));
    }

    [Fact]
    public async Task A_member_cannot_delete_anothers_comment_and_a_moderator_can_through_the_native_api()
    {
        var owner = await App.RegisterAsync("co");
        var writer = await App.RegisterAsync("cw");
        var other = await App.RegisterAsync("cx");
        var slug = await App.CreateArticleAsync(owner.Token, "Commented");
        var created = await App.PostAsync($"/api/articles/{slug}/comments", new { comment = new { body = "mine" } }, writer.Token);
        var number = created.Json["comment"]!["id"]!.GetValue<long>();
        Assert.DoesNotContain(writer.Email, created.Text, StringComparison.Ordinal);
        var id = (Guid)(await App.ScalarAsync("select \"Id\" from conduit_comments where \"Number\" = @n", null, ("n", number)))!;
        Assert.Equal(403, (await App.DeleteAsync($"/api/articles/{slug}/comments/{number}", other.Token)).Status);
        Assert.Equal(403, (await App.DeleteAsync($"/api/articles/{slug}/comments/{number}", owner.Token)).Status);
        Assert.Equal(403, (await App.DeleteAsync($"/api/v1/comments/{id}", other.Token)).Status);
        var moderator = await App.ModeratorAsync();
        Assert.Equal(403, (await App.DeleteAsync($"/api/articles/{slug}/comments/{number}", moderator)).Status);
        Assert.Equal(204, (await App.DeleteAsync($"/api/v1/comments/{id}", moderator)).Status);
        Assert.Empty((await App.GetAsync($"/api/articles/{slug}/comments")).Json["comments"]!.AsArray());
    }

    [Fact]
    public async Task A_concurrent_favorite_of_the_same_article_by_the_same_account_leaves_one_row()
    {
        var owner = await App.RegisterAsync("fo");
        var fan = await App.RegisterAsync("ff");
        var slug = await App.CreateArticleAsync(owner.Token, "Liked");
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => App.PostAsync($"/api/articles/{slug}/favorite", null, fan.Token)));
        Assert.All(results, r => Assert.Equal(200, r.Status));
        var id = await App.ArticleIdAsync(slug);
        Assert.Equal(1L, await App.ScalarAsync("select count(*) from conduit_favorites where \"ArticleId\" = @a", null, ("a", id)));
        Assert.Equal(1, (await App.GetAsync($"/api/articles/{slug}")).Json["article"]!["favoritesCount"]!.GetValue<int>());
    }
}
