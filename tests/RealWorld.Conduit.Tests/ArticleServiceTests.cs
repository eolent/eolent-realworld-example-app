using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Identifiers;
using Eolent.Kernel.Persistence;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Contracts;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Tests;

/// <summary>
/// The use cases of articles (stage RW3) with the stores in memory: the author is the caller, only the author changes an article, only the author or (natively) a moderator deletes it, slugs, tag order, the
/// list, the feed and the tags. Both surfaces call these use cases, so these rules hold on both.
/// </summary>
public sealed class ArticleServiceTests
{
    private static readonly Guid Tenant = Guid.Parse("0193a1b2-0000-7000-8000-00000000c0de");

    internal sealed class MemoryFavorites : IFavoriteStore
    {
        public List<Favorite> Rows { get; } = [];

        public Task<Favorite?> FindAsync(Guid articleId, Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult(Rows.SingleOrDefault(r => r.ArticleId == articleId && r.AccountId == accountId));

        public Task<IReadOnlyDictionary<Guid, int>> CountsAsync(IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<Guid, int>>(Rows.Where(r => articleIds.Contains(r.ArticleId)).GroupBy(static r => r.ArticleId).ToDictionary(static g => g.Key, static g => g.Count()));

        public Task<IReadOnlySet<Guid>> FavoritedAmongAsync(Guid accountId, IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlySet<Guid>>(Rows.Where(r => r.AccountId == accountId && articleIds.Contains(r.ArticleId)).Select(static r => r.ArticleId).ToHashSet());

        public void Add(Favorite favorite) => Rows.Add(favorite);

        public void Remove(Favorite favorite) => Rows.Remove(favorite);
    }

    internal sealed class MemoryArticles(MemoryTags tags, ProfileServiceTests.MemoryFollows follows, MemoryFavorites favorites) : IArticleStore
    {
        public List<Article> Rows { get; } = [];

        public Task<Article?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Rows.SingleOrDefault(r => r.Id == id));

        public Task<Article?> FindBySlugAsync(string slug, CancellationToken cancellationToken) => Task.FromResult(Rows.SingleOrDefault(r => r.Slug == slug));

        public Task<IReadOnlyList<Article>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Article>>([.. Rows.Where(r => ids.Contains(r.Id))]);

        public Task<IReadOnlyList<Article>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Article>>([.. Rows.Where(r => r.Title.Contains(text, StringComparison.Ordinal)).Take(limit)]);

        public Task<ArticlePage> ListAsync(int limit, ArticlePosition? after, CancellationToken cancellationToken)
            => Task.FromResult(new ArticlePage([.. Rows.OrderByDescending(static r => r.CreatedAt).Take(limit)], Rows.Count > limit));

        public Task<ArticleSlice> QueryAsync(ArticleQuery query, CancellationToken cancellationToken)
        {
            var items = Rows.Where(a => (query.Tag is null || tags.Rows.Any(t => t.ArticleId == a.Id && t.Tag == query.Tag))
                && (query.AuthorId is null || a.AuthorId == query.AuthorId)
                && (query.FollowedBy is null || follows.Rows.Any(f => f.FollowerId == query.FollowedBy && f.FolloweeId == a.AuthorId))
                && (query.FavoritedBy is null || favorites.Rows.Any(f => f.AccountId == query.FavoritedBy && f.ArticleId == a.Id))).ToList();
            return Task.FromResult(new ArticleSlice([.. items.OrderByDescending(static a => a.CreatedAt).ThenByDescending(static a => a.Id).Skip(query.Offset).Take(query.Limit)], items.Count));
        }

        public Task<int> CountAsync(CancellationToken cancellationToken) => Task.FromResult(Rows.Count);

        public void Add(Article entity) => Rows.Add(entity);

        public void Remove(Article entity)
        {
            Rows.Remove(entity);
            tags.Rows.RemoveAll(t => t.ArticleId == entity.Id);
            favorites.Rows.RemoveAll(f => f.ArticleId == entity.Id);
        }
    }

    internal sealed class MemoryTags : IArticleTagStore
    {
        public List<ArticleTag> Rows { get; } = [];

        public Task<IReadOnlyList<ArticleTag>> ForArticleAsync(Guid articleId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<ArticleTag>>([.. Rows.Where(t => t.ArticleId == articleId).OrderBy(static t => t.Position)]);

        public Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> TagsOfAsync(IReadOnlyCollection<Guid> articleIds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyList<string>>>(Rows.Where(t => articleIds.Contains(t.ArticleId)).GroupBy(static t => t.ArticleId)
                .ToDictionary(static g => g.Key, static g => (IReadOnlyList<string>)[.. g.OrderBy(static t => t.Position).Select(static t => t.Tag)]));

        public Task<IReadOnlyList<string>> AllAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<string>>([.. Rows.GroupBy(static t => t.Tag).OrderByDescending(static g => g.Count()).ThenBy(static g => g.Key, StringComparer.Ordinal).Select(static g => g.Key)]);

        public void Add(ArticleTag tag) => Rows.Add(tag);

        public void Remove(ArticleTag tag) => Rows.Remove(tag);
    }

    internal sealed class Unit : IUnitOfWork
    {
        public int Commits { get; private set; }

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            Commits++;
            return Task.CompletedTask;
        }

        public Task<T> ExecuteSerializableAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken) => work(cancellationToken);
    }

    internal sealed class Ids : IIdGenerator
    {
        public Guid NewId() => Guid.CreateVersion7();
    }

    private sealed record Setup(ArticleService Service, MemoryArticles Articles, MemoryTags Tags, ProfileServiceTests.MemoryFollows Follows, MemoryFavorites Favorites, Unit Unit, Account Jake, Account Ann, Account Moderator);

    private static Setup Create()
    {
        var accounts = new AccountServiceTests.MemoryStore();
        var follows = new ProfileServiceTests.MemoryFollows();
        var tags = new MemoryTags();
        var favorites = new MemoryFavorites();
        var articles = new MemoryArticles(tags, follows, favorites);
        var unit = new Unit();
        var jake = Account("jake");
        var ann = Account("ann");
        var moderator = Account("mod");
        moderator.IsModerator = true;
        accounts.Add(jake);
        accounts.Add(ann);
        accounts.Add(moderator);
        var permissions = new AccountServiceTests.GrantChecker(new ConduitGrantStore(accounts));
        var service = new ArticleService(articles, tags, accounts, follows, favorites, unit, new Ids(), TimeProvider.System, new AmbientCaller(), permissions);
        return new(service, articles, tags, follows, favorites, unit, jake, ann, moderator);
    }

    private static Account Account(string name)
        => new() { Id = Guid.CreateVersion7(), Username = name, Email = name + "@example.com", PasswordHash = "pbkdf2-sha512$1$x$y", CreatedAt = DateTimeOffset.UnixEpoch };

    private static IDisposable As(Account account) => AmbientCaller.Use(new Caller(PrincipalKind.User, account.Id, Tenant, null));

    private static CreateArticle Valid(string title = "How to train your dragon", params string[] tags) => new(title, "Ever wonder how?", "You have to believe", tags);

    private static async Task<ArticleView> WriteAsync(Setup s, Account author, string title = "How to train your dragon", params string[] tags)
    {
        using (As(author))
        {
            return await s.Service.CreateAsync(Valid(title, tags), CancellationToken.None);
        }
    }

    [Fact]
    public async Task Create_the_author_is_the_caller_and_the_tags_keep_the_order_they_were_sent()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake, "How to train your dragon", "zeta", "alpha", "zeta", " mid ");
        Assert.Equal(s.Jake.Id, view.Article.AuthorId);
        Assert.Equal(["zeta", "alpha", "mid"], view.TagList);
        Assert.Equal("jake", view.Author.Username);
        Assert.False(view.Author.Following);
        Assert.False(view.Favorited);
        Assert.Equal(0, view.FavoritesCount);
        Assert.Equal(1, s.Unit.Commits);
        Assert.StartsWith("how-to-train-your-dragon-", view.Article.Slug, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_without_a_caller_is_401_and_stores_nothing()
    {
        var s = Create();
        var error = await Assert.ThrowsAsync<EolentException>(() => s.Service.CreateAsync(Valid(), CancellationToken.None));
        Assert.Equal(401, error.Status);
        Assert.Empty(s.Articles.Rows);
    }

    [Theory]
    [InlineData("", "d", "b", "/title")]
    [InlineData("t", " ", "b", "/description")]
    [InlineData("t", "d", null, "/body")]
    public async Task Create_a_blank_title_description_or_body_is_required_and_stores_nothing(string? title, string? description, string? body, string path)
    {
        var s = Create();
        using var caller = As(s.Jake);
        var error = await Assert.ThrowsAsync<EolentValidationException>(() => s.Service.CreateAsync(new CreateArticle(title, description, body), CancellationToken.None));
        var item = Assert.Single(error.Items);
        Assert.Equal(path, item.BodyPath);
        Assert.EndsWith(".Required", item.Code, StringComparison.Ordinal);
        Assert.Empty(s.Articles.Rows);
        Assert.Equal(0, s.Unit.Commits);
    }

    [Fact]
    public async Task Duplicate_titles_are_allowed_and_each_gets_its_own_slug()
    {
        var s = Create();
        var first = await WriteAsync(s, s.Jake, "Same title");
        var second = await WriteAsync(s, s.Jake, "Same title");
        var third = await WriteAsync(s, s.Ann, "Same title");
        Assert.Equal(3, new[] { first.Article.Slug, second.Article.Slug, third.Article.Slug }.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("Hello, World!", "hello-world-")]
    [InlineData("  Čeština a ÜBER  ", "cestina-a-uber-")]
    [InlineData("日本語", "article-")]
    public void A_slug_is_the_kebab_cased_title_and_a_part_of_the_id(string title, string start)
    {
        var id = Guid.CreateVersion7();
        var slug = ArticleRules.Slug(title, id);
        Assert.StartsWith(start, slug, StringComparison.Ordinal);
        Assert.EndsWith(id.ToString("N")[^8..], slug, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_the_slug_does_not_change_when_the_title_does()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake, "Old title");
        var slug = view.Article.Slug;
        using var caller = As(s.Jake);
        await s.Service.UpdateAsync(view.Article, new UpdateArticle { Title = "New title" }, CancellationToken.None);
        Assert.Equal("New title", view.Article.Title);
        Assert.Equal(slug, view.Article.Slug);
    }

    [Fact]
    public async Task Update_another_members_article_is_forbidden_to_a_member_and_to_a_moderator()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake);
        var commits = s.Unit.Commits;
        foreach (var other in new[] { s.Ann, s.Moderator })
        {
            using var caller = As(other);
            var error = await Assert.ThrowsAsync<EolentException>(() => s.Service.UpdateAsync(view.Article, new UpdateArticle { Body = "hijacked" }, CancellationToken.None));
            Assert.Equal(403, error.Status);
        }

        Assert.Equal("You have to believe", view.Article.Body);
        Assert.Equal(commits, s.Unit.Commits);
    }

    [Fact]
    public async Task Update_a_tag_list_replaces_the_tags_in_its_order_and_an_absent_one_keeps_them()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake, "Tags", "a", "b", "c");
        using var caller = As(s.Jake);
        await s.Service.UpdateAsync(view.Article, new UpdateArticle { Body = "only the body" }, CancellationToken.None);
        Assert.Equal(["a", "b", "c"], (await s.Service.ViewAsync(view.Article, CancellationToken.None)).TagList);
        await s.Service.UpdateAsync(view.Article, new UpdateArticle { TagList = ["c", "d", "a"] }, CancellationToken.None);
        Assert.Equal(["c", "d", "a"], (await s.Service.ViewAsync(view.Article, CancellationToken.None)).TagList);
        await s.Service.UpdateAsync(view.Article, new UpdateArticle { TagList = [] }, CancellationToken.None);
        Assert.Empty((await s.Service.ViewAsync(view.Article, CancellationToken.None)).TagList);
        Assert.Empty(s.Tags.Rows);
    }

    [Fact]
    public async Task Update_a_null_tag_list_or_a_null_title_is_refused()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake, "Tags", "a");
        using var caller = As(s.Jake);
        var tags = await Assert.ThrowsAsync<EolentValidationException>(() => s.Service.UpdateAsync(view.Article, new UpdateArticle { Cleared = new HashSet<string> { "tagList" } }, CancellationToken.None));
        Assert.Equal("/tagList", Assert.Single(tags.Items).BodyPath);
        var title = await Assert.ThrowsAsync<EolentValidationException>(() => s.Service.UpdateAsync(view.Article, new UpdateArticle { Cleared = new HashSet<string> { "title" } }, CancellationToken.None));
        Assert.EndsWith(".Required", Assert.Single(title.Items).Code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_another_members_article_is_forbidden_on_both_surfaces_to_a_member()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake);
        using var caller = As(s.Ann);
        foreach (var moderation in new[] { false, true })
        {
            var error = await Assert.ThrowsAsync<EolentException>(() => s.Service.DeleteAsync(view.Article, moderation, CancellationToken.None));
            Assert.Equal(403, error.Status);
        }

        Assert.Single(s.Articles.Rows);
    }

    [Fact]
    public async Task Delete_a_moderator_deletes_another_members_article_through_the_native_operation_only()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake, "Moderated", "t");
        using var caller = As(s.Moderator);
        var surface = await Assert.ThrowsAsync<EolentException>(() => s.Service.DeleteAsync(view.Article, allowModeration: false, CancellationToken.None));
        Assert.Equal(403, surface.Status);
        Assert.Single(s.Articles.Rows);
        await s.Service.DeleteAsync(view.Article, allowModeration: true, CancellationToken.None);
        Assert.Empty(s.Articles.Rows);
        Assert.Empty(s.Tags.Rows);
    }

    [Fact]
    public async Task Delete_the_author_deletes_its_own_article()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake);
        using var caller = As(s.Jake);
        await s.Service.DeleteAsync(view.Article, allowModeration: false, CancellationToken.None);
        Assert.Empty(s.Articles.Rows);
    }

    [Fact]
    public async Task List_newest_first_filtered_by_tag_and_author_with_the_total_of_all_matches()
    {
        var s = Create();
        var first = await WriteAsync(s, s.Jake, "One", "x");
        await Task.Delay(2);
        var second = await WriteAsync(s, s.Jake, "Two", "x", "y");
        await Task.Delay(2);
        await WriteAsync(s, s.Ann, "Three", "y");

        var all = await s.Service.ListAsync(new ArticleFilter(), CancellationToken.None);
        Assert.Equal(["Three", "Two", "One"], all.Items.Select(static v => v.Article.Title));
        Assert.Equal(3, all.Total);

        var page = await s.Service.ListAsync(new ArticleFilter(Author: "jake", Offset: 1, Limit: 1), CancellationToken.None);
        Assert.Equal(first.Article.Id, Assert.Single(page.Items).Article.Id);
        Assert.Equal(2, page.Total);

        var tagged = await s.Service.ListAsync(new ArticleFilter(Tag: "x"), CancellationToken.None);
        Assert.Equal([second.Article.Id, first.Article.Id], tagged.Items.Select(static v => v.Article.Id));
        Assert.Equal(0, (await s.Service.ListAsync(new ArticleFilter(Author: "nobody"), CancellationToken.None)).Total);
        Assert.Equal(0, (await s.Service.ListAsync(new ArticleFilter(Favorited: "jake"), CancellationToken.None)).Total);
    }

    [Theory]
    [InlineData(-1, null, "offset")]
    [InlineData(null, 0, "limit")]
    public async Task List_a_negative_offset_or_a_limit_below_one_is_invalid(int? offset, int? limit, string parameter)
    {
        var s = Create();
        var error = await Assert.ThrowsAsync<EolentValidationException>(() => s.Service.ListAsync(new ArticleFilter(Offset: offset, Limit: limit), CancellationToken.None));
        Assert.Equal(parameter, Assert.Single(error.Items).Parameter);
    }

    [Fact]
    public async Task List_a_limit_above_the_largest_page_is_cut_to_it()
    {
        var s = Create();
        for (var i = 0; i < ArticleService.MaxLimit + 1; i++)
        {
            s.Articles.Rows.Add(new Article { Id = Guid.CreateVersion7(), Slug = "a" + i, AuthorId = s.Jake.Id, Title = "a", CreatedAt = DateTimeOffset.UnixEpoch.AddSeconds(i) });
        }

        var page = await s.Service.ListAsync(new ArticleFilter(Limit: 1000), CancellationToken.None);
        Assert.Equal(ArticleService.MaxLimit, page.Items.Count);
        Assert.Equal(ArticleService.MaxLimit + 1, page.Total);
        Assert.Equal(ArticleService.DefaultLimit, (await s.Service.ListAsync(new ArticleFilter(), CancellationToken.None)).Items.Count);
    }

    [Fact]
    public async Task Feed_has_the_articles_of_the_followed_accounts_only_and_shows_them_followed()
    {
        var s = Create();
        await WriteAsync(s, s.Jake, "By jake");
        var anns = await WriteAsync(s, s.Ann, "By ann");
        s.Follows.Add(new Follow { Id = Guid.CreateVersion7(), FollowerId = s.Jake.Id, FolloweeId = s.Ann.Id });

        await Assert.ThrowsAsync<EolentException>(() => s.Service.FeedAsync(null, null, CancellationToken.None));
        using var caller = As(s.Jake);
        var feed = await s.Service.FeedAsync(null, null, CancellationToken.None);
        var item = Assert.Single(feed.Items);
        Assert.Equal(anns.Article.Id, item.Article.Id);
        Assert.True(item.Author.Following);
        Assert.Equal(1, feed.Total);
    }

    [Fact]
    public async Task Tags_are_every_tag_in_use_the_most_used_first()
    {
        var s = Create();
        await WriteAsync(s, s.Jake, "One", "rare", "common");
        await WriteAsync(s, s.Ann, "Two", "common");
        Assert.Equal(["common", "rare"], await s.Service.TagsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task The_author_of_a_view_is_a_profile_without_an_e_mail_address()
    {
        // The record itself has no place for an address: the property names are the proof.
        Assert.DoesNotContain(typeof(Profile).GetProperties(), static p => p.Name.Contains("mail", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(ArticleView).GetProperties(), static p => p.Name.Contains("mail", StringComparison.OrdinalIgnoreCase));
        var s = Create();
        var view = await WriteAsync(s, s.Jake);
        Assert.Equal(new Profile(s.Jake.Id, "jake", null, null, false), view.Author);
    }

    [Fact]
    public async Task The_lookup_for_other_modules_finds_by_id_and_by_many_ids()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake, "Lookup");
        Assert.Equal(new ArticleInfo(view.Article.Id, "Lookup"), await s.Service.GetAsync(view.Article.Id, CancellationToken.None));
        Assert.Single(await s.Service.GetManyAsync([view.Article.Id, Guid.NewGuid()], CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => s.Service.GetManyAsync([.. Enumerable.Range(0, IArticleLookup.MaxItems + 1).Select(static _ => Guid.NewGuid())], CancellationToken.None));
    }

    [Fact]
    public async Task Favorite_is_one_row_per_pair_and_the_count_and_favorited_are_queries_per_caller()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake);
        using (As(s.Ann))
        {
            var first = await s.Service.FavoriteAsync(view.Article, CancellationToken.None);
            var again = await s.Service.FavoriteAsync(view.Article, CancellationToken.None);
            Assert.True(first.Favorited);
            Assert.Equal(1, again.FavoritesCount);
        }

        Assert.Single(s.Favorites.Rows);
        using (As(s.Jake))
        {
            var jakes = await s.Service.FavoriteAsync(view.Article, CancellationToken.None);
            Assert.Equal(2, jakes.FavoritesCount);
        }

        using (As(s.Moderator))
        {
            var seen = await s.Service.ViewAsync(view.Article, CancellationToken.None);
            Assert.False(seen.Favorited);
            Assert.Equal(2, seen.FavoritesCount);
        }

        var anonymous = await s.Service.ViewAsync(view.Article, CancellationToken.None);
        Assert.False(anonymous.Favorited);
        Assert.Equal(2, anonymous.FavoritesCount);
    }

    [Fact]
    public async Task Unfavorite_removes_only_the_callers_row_and_repeating_it_changes_nothing()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake);
        using (As(s.Ann))
        {
            await s.Service.FavoriteAsync(view.Article, CancellationToken.None);
        }

        using (As(s.Jake))
        {
            await s.Service.FavoriteAsync(view.Article, CancellationToken.None);
            var gone = await s.Service.UnfavoriteAsync(view.Article, CancellationToken.None);
            var again = await s.Service.UnfavoriteAsync(view.Article, CancellationToken.None);
            Assert.False(gone.Favorited);
            Assert.Equal(1, again.FavoritesCount);
        }

        Assert.Equal(s.Ann.Id, Assert.Single(s.Favorites.Rows).AccountId);
    }

    [Fact]
    public async Task Favorite_and_unfavorite_need_a_caller()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake);
        Assert.Equal(401, (await Assert.ThrowsAsync<EolentException>(() => s.Service.FavoriteAsync(view.Article, CancellationToken.None))).Status);
        Assert.Equal(401, (await Assert.ThrowsAsync<EolentException>(() => s.Service.UnfavoriteAsync(view.Article, CancellationToken.None))).Status);
        Assert.Empty(s.Favorites.Rows);
    }

    [Fact]
    public async Task List_the_favorited_filter_matches_the_articles_that_account_favorited()
    {
        var s = Create();
        var one = await WriteAsync(s, s.Jake, "One");
        await WriteAsync(s, s.Jake, "Two");
        var three = await WriteAsync(s, s.Ann, "Three");
        using (As(s.Ann))
        {
            await s.Service.FavoriteAsync(one.Article, CancellationToken.None);
            await s.Service.FavoriteAsync(three.Article, CancellationToken.None);
        }

        var favorited = await s.Service.ListAsync(new ArticleFilter(Favorited: "ann"), CancellationToken.None);
        Assert.Equal(2, favorited.Total);
        Assert.Equal(["Three", "One"], favorited.Items.Select(static v => v.Article.Title));
        Assert.All(favorited.Items, static v => Assert.Equal(1, v.FavoritesCount));
        Assert.Equal(0, (await s.Service.ListAsync(new ArticleFilter(Favorited: "jake"), CancellationToken.None)).Total);
        Assert.Equal(0, (await s.Service.ListAsync(new ArticleFilter(Favorited: "nobody"), CancellationToken.None)).Total);
        Assert.Equal(1, (await s.Service.ListAsync(new ArticleFilter(Favorited: "ann", Author: "jake"), CancellationToken.None)).Total);
    }
}
