using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Identifiers;
using Eolent.Kernel.Persistence;
using RealWorld.Conduit.Contracts;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>A comment as the use cases show it: the entity and its author as a profile (no e-mail address).</summary>
/// <param name="Comment">The comment.</param>
/// <param name="Author">Its author as the caller sees it (<c>following</c> per caller).</param>
public sealed record CommentView(Comment Comment, Profile Author);

/// <summary>
/// The use cases of Comment for both surfaces; every rule and every ownership check lives here once. Create: <c>Conduit.Comments.Create</c>, the author is the caller. Delete: <c>Conduit.Comments.Delete</c> and the
/// author, or another's when the caller also holds <c>Conduit.Comments.Moderate</c> and the operation allows moderation (the native Delete does, the RealWorld surface does not). The RealWorld list is public; the
/// native reads need <c>Conduit.Comments.Read</c>, which the endpoints check. There is no change of a comment.
/// </summary>
public sealed class CommentService : ICommentLookup
{
    private readonly ICommentStore _store;
    private readonly IArticleStore _articles;
    private readonly IAccountStore _accounts;
    private readonly IFollowStore _follows;
    private readonly IUnitOfWork _unit;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _time;
    private readonly ICallerAccessor _caller;
    private readonly IPermissionChecker _permissions;

    /// <summary>Creates the service.</summary>
    public CommentService(ICommentStore store, IArticleStore articles, IAccountStore accounts, IFollowStore follows, IUnitOfWork unit, IIdGenerator ids, TimeProvider time, ICallerAccessor caller, IPermissionChecker permissions)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(articles);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(follows);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(permissions);
        _store = store;
        _articles = articles;
        _accounts = accounts;
        _follows = follows;
        _unit = unit;
        _ids = ids;
        _time = time;
        _caller = caller;
        _permissions = permissions;
    }

    /// <summary>
    /// Writes a comment whose author is the caller: 401 without a caller, 403 without <c>Conduit.Comments.Create</c>, 422 for a blank body or a missing article id, and 422 on <c>articleId</c> for an article
    /// the current tenant does not have (the RealWorld surface looks the article up by slug first, so it answers 404 there).
    /// </summary>
    public async Task<CommentView> CreateAsync(CreateComment request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        await _permissions.RequireAsync(caller, ConduitPermissions.CommentsCreate, cancellationToken).ConfigureAwait(false);
        var items = new List<ValidationItem>();
        CommentRules.CheckCreate(request, items);
        AccountRules.ThrowIfAny(items);
        if (await _articles.GetAsync(request.ArticleId!.Value, cancellationToken).ConfigureAwait(false) is null)
        {
            throw new EolentValidationException([ValidationItem.Invalid("/articleId")]);
        }

        var now = _time.GetUtcNow();
        var entity = new Comment { Id = _ids.NewId(), ArticleId = request.ArticleId.Value, AuthorId = caller.Id, Body = request.Body!, CreatedAt = now, UpdatedAt = now };
        _store.Add(entity);
        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        return (await ViewManyAsync([entity], cancellationToken).ConfigureAwait(false))[0];
    }

    /// <summary>One Comment of the current tenant by id; 404 when there is none (an id of another tenant is the same 404).</summary>
    public async Task<Comment> GetRequiredAsync(Guid id, CancellationToken cancellationToken)
        => await _store.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    /// <summary>The comment with this number on this article; 404 when the article has none (a comment of another article is the same 404).</summary>
    public async Task<Comment> GetOnArticleAsync(Guid articleId, long number, CancellationToken cancellationToken)
        => await _store.FindByNumberAsync(articleId, number, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    /// <summary>The comments of an article, newest first, each author as the caller sees it (public: an anonymous caller follows nobody).</summary>
    public async Task<IReadOnlyList<CommentView>> ListForArticleAsync(Guid articleId, CancellationToken cancellationToken)
        => await ViewManyAsync(await _store.ForArticleAsync(articleId, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Deletes a comment: 401 without a caller, 403 without <c>Conduit.Comments.Delete</c>. Another's comment only when <paramref name="allowModeration"/> (the native Delete) and the caller holds
    /// <c>Conduit.Comments.Moderate</c>; otherwise 403. A concurrent delete of the same comment is a lost race (<see cref="ConcurrencyConflictException"/>), which the caller repeats.
    /// </summary>
    public async Task DeleteAsync(Comment entity, bool allowModeration, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var caller = _caller.Current ?? throw EolentException.Unauthenticated();
        await _permissions.RequireAsync(caller, ConduitPermissions.CommentsDelete, cancellationToken).ConfigureAwait(false);
        if (entity.AuthorId != caller.Id && !(allowModeration && await _permissions.HasAsync(caller, ConduitPermissions.CommentsModerate, cancellationToken).ConfigureAwait(false)))
        {
            throw EolentException.Forbidden();
        }

        _store.Remove(entity);
        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The views of comments for the caller, in the same order, with a fixed number of queries (authors, follows of the caller).</summary>
    public async Task<IReadOnlyList<CommentView>> ViewManyAsync(IReadOnlyList<Comment> comments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(comments);
        if (comments.Count == 0)
        {
            return [];
        }

        var authorIds = comments.Select(static c => c.AuthorId).Distinct().ToList();
        var authors = (await _accounts.GetManyAsync(authorIds, cancellationToken).ConfigureAwait(false)).ToDictionary(static a => a.Id);
        var caller = _caller.Current;
        IReadOnlySet<Guid> followed = caller is null
            ? new HashSet<Guid>()
            : await _follows.FollowedAmongAsync(caller.Id, [.. authorIds.Where(id => id != caller.Id)], cancellationToken).ConfigureAwait(false);
        return
        [
            .. comments.Select(c =>
            {
                var author = authors.TryGetValue(c.AuthorId, out var found) ? found : throw new InvalidOperationException("A comment's author does not exist.");
                return new CommentView(c, new Profile(author.Id, author.Username, author.Bio, author.Image, followed.Contains(author.Id)));
            }),
        ];
    }

    /// <summary>How many rows the current tenant has.</summary>
    public Task<int> CountAsync(CancellationToken cancellationToken) => _store.CountAsync(cancellationToken);

    /// <summary>A page of the native list (keyset).</summary>
    public Task<CommentPage> ListAsync(int limit, CommentPosition? after, CancellationToken cancellationToken)
        => _store.ListAsync(limit, after, cancellationToken);

    /// <inheritdoc />
    public async Task<CommentInfo?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _store.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return entity is null ? null : Info(entity);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CommentInfo>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ids.Count, ICommentLookup.MaxItems);
        var found = await _store.GetManyAsync(ids, cancellationToken).ConfigureAwait(false);
        return [.. found.Select(Info)];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CommentInfo>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, ICommentLookup.MaxItems);
        var found = await _store.SearchAsync(text, limit, cancellationToken).ConfigureAwait(false);
        return [.. found.Select(Info)];
    }

    private static CommentInfo Info(Comment entity) => new(entity.Id, entity.Body);
}
