using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Errors;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Tests;

/// <summary>
/// The use cases of comments (stage RW4) with the stores in memory: the author is the caller, a blank body is refused, only the author deletes a comment on the RealWorld surface, a moderator deletes another's
/// through the native operation only, and a comment's author is a profile without an e-mail address. Both surfaces call these use cases.
/// </summary>
public sealed class CommentServiceTests
{
    private static readonly Guid Tenant = Guid.Parse("0193a1b2-0000-7000-8000-00000000c0de");

    private sealed class MemoryStore : ICommentStore
    {
        private long _next;

        public List<Comment> Rows { get; } = [];

        public Task<Comment?> GetAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Rows.SingleOrDefault(r => r.Id == id));

        public Task<Comment?> FindByNumberAsync(Guid articleId, long number, CancellationToken cancellationToken)
            => Task.FromResult(Rows.SingleOrDefault(r => r.ArticleId == articleId && r.Number == number));

        public Task<IReadOnlyList<Comment>> ForArticleAsync(Guid articleId, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Comment>>([.. Rows.Where(r => r.ArticleId == articleId).OrderByDescending(static r => r.CreatedAt).ThenByDescending(static r => r.Number)]);

        public Task<IReadOnlyList<Comment>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Comment>>([.. Rows.Where(r => ids.Contains(r.Id))]);

        public Task<IReadOnlyList<Comment>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Comment>>([.. Rows.Where(r => r.Body.Contains(text, StringComparison.Ordinal)).Take(limit)]);

        public Task<CommentPage> ListAsync(int limit, CommentPosition? after, CancellationToken cancellationToken)
            => Task.FromResult(new CommentPage([.. Rows.OrderByDescending(static r => r.CreatedAt).Take(limit)], Rows.Count > limit));

        public Task<int> CountAsync(CancellationToken cancellationToken) => Task.FromResult(Rows.Count);

        // The database draws the number from a sequence at insert.
        public void Add(Comment entity)
        {
            entity.Number = Interlocked.Increment(ref _next);
            Rows.Add(entity);
        }

        public void Remove(Comment entity) => Rows.Remove(entity);
    }

    private sealed record Setup(CommentService Service, MemoryStore Comments, ProfileServiceTests.MemoryFollows Follows, Article Article, Account Jake, Account Ann, Account Moderator);

    private static Setup Create()
    {
        var accounts = new AccountServiceTests.MemoryStore();
        var follows = new ProfileServiceTests.MemoryFollows();
        var articles = new ArticleServiceTests.MemoryArticles(new ArticleServiceTests.MemoryTags(), follows, new ArticleServiceTests.MemoryFavorites());
        var comments = new MemoryStore();
        var jake = Account("jake");
        var ann = Account("ann");
        var moderator = Account("mod");
        moderator.IsModerator = true;
        accounts.Add(jake);
        accounts.Add(ann);
        accounts.Add(moderator);
        var article = new Article { Id = Guid.CreateVersion7(), Slug = "a-1", AuthorId = jake.Id, Title = "A", Description = "d", Body = "b" };
        articles.Add(article);
        var permissions = new AccountServiceTests.GrantChecker(new ConduitGrantStore(accounts));
        var service = new CommentService(comments, articles, accounts, follows, new ArticleServiceTests.Unit(), new ArticleServiceTests.Ids(), TimeProvider.System, new AmbientCaller(), permissions);
        return new(service, comments, follows, article, jake, ann, moderator);
    }

    private static Account Account(string name)
        => new() { Id = Guid.CreateVersion7(), Username = name, Email = name + "@example.com", PasswordHash = "pbkdf2-sha512$1$x$y", CreatedAt = DateTimeOffset.UnixEpoch };

    private static IDisposable As(Account account) => AmbientCaller.Use(new Caller(PrincipalKind.User, account.Id, Tenant, null));

    private static async Task<CommentView> WriteAsync(Setup s, Account author, string body = "Nice")
    {
        using (As(author))
        {
            return await s.Service.CreateAsync(new CreateComment(s.Article.Id, body), CancellationToken.None);
        }
    }

    [Fact]
    public async Task Create_the_author_is_the_caller_and_the_comment_has_a_number()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Ann, "Hello");
        Assert.Equal(s.Ann.Id, view.Comment.AuthorId);
        Assert.Equal(s.Article.Id, view.Comment.ArticleId);
        Assert.Equal("ann", view.Author.Username);
        Assert.True(view.Comment.Number > 0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Create_a_blank_body_is_required_and_stores_nothing(string? body)
    {
        var s = Create();
        using (As(s.Ann))
        {
            var error = await Assert.ThrowsAsync<EolentValidationException>(() => s.Service.CreateAsync(new CreateComment(s.Article.Id, body), CancellationToken.None));
            var item = Assert.Single(error.Items);
            Assert.Equal("/body", item.BodyPath);
            Assert.EndsWith(".Required", item.Code, StringComparison.Ordinal);
        }

        Assert.Empty(s.Comments.Rows);
    }

    [Fact]
    public async Task Create_needs_a_caller_and_an_existing_article()
    {
        var s = Create();
        Assert.Equal(401, (await Assert.ThrowsAsync<EolentException>(() => s.Service.CreateAsync(new CreateComment(s.Article.Id, "x"), CancellationToken.None))).Status);
        using (As(s.Ann))
        {
            var error = await Assert.ThrowsAsync<EolentValidationException>(() => s.Service.CreateAsync(new CreateComment(Guid.CreateVersion7(), "x"), CancellationToken.None));
            Assert.Equal("/articleId", Assert.Single(error.Items).BodyPath);
        }

        Assert.Empty(s.Comments.Rows);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Delete_a_member_cannot_delete_another_members_comment_on_either_surface(bool moderation)
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake);
        using (As(s.Ann))
        {
            var error = await Assert.ThrowsAsync<EolentException>(() => s.Service.DeleteAsync(view.Comment, moderation, CancellationToken.None));
            Assert.Equal(403, error.Status);
        }

        Assert.Single(s.Comments.Rows);
    }

    [Fact]
    public async Task Delete_a_moderator_deletes_another_members_comment_through_the_native_operation_only()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Jake);
        using (As(s.Moderator))
        {
            var surface = await Assert.ThrowsAsync<EolentException>(() => s.Service.DeleteAsync(view.Comment, allowModeration: false, CancellationToken.None));
            Assert.Equal(403, surface.Status);
            Assert.Single(s.Comments.Rows);
            await s.Service.DeleteAsync(view.Comment, allowModeration: true, CancellationToken.None);
        }

        Assert.Empty(s.Comments.Rows);
    }

    [Fact]
    public async Task Delete_the_author_deletes_its_own_comment_and_an_unknown_number_is_404()
    {
        var s = Create();
        var view = await WriteAsync(s, s.Ann);
        using (As(s.Ann))
        {
            var found = await s.Service.GetOnArticleAsync(s.Article.Id, view.Comment.Number, CancellationToken.None);
            await s.Service.DeleteAsync(found, allowModeration: false, CancellationToken.None);
            Assert.Equal(404, (await Assert.ThrowsAsync<EolentException>(() => s.Service.GetOnArticleAsync(s.Article.Id, view.Comment.Number, CancellationToken.None))).Status);
        }

        Assert.Empty(s.Comments.Rows);
    }

    [Fact]
    public async Task List_newest_first_with_following_per_caller_and_no_email_address_anywhere()
    {
        var s = Create();
        await WriteAsync(s, s.Jake, "first");
        await Task.Delay(5);
        await WriteAsync(s, s.Ann, "second");
        s.Follows.Add(new Follow { Id = Guid.CreateVersion7(), FollowerId = s.Ann.Id, FolloweeId = s.Jake.Id });

        var anonymous = await s.Service.ListForArticleAsync(s.Article.Id, CancellationToken.None);
        Assert.Equal(["second", "first"], anonymous.Select(static v => v.Comment.Body));
        Assert.All(anonymous, static v => Assert.False(v.Author.Following));

        using (As(s.Ann))
        {
            var seen = await s.Service.ListForArticleAsync(s.Article.Id, CancellationToken.None);
            Assert.False(seen[0].Author.Following);
            Assert.True(seen[1].Author.Following);
        }

        var json = JsonSerializer.Serialize(anonymous.Select(static v => v.Author));
        Assert.DoesNotContain("@", json, StringComparison.Ordinal);
        Assert.DoesNotContain("mail", json, StringComparison.OrdinalIgnoreCase);
    }
}
