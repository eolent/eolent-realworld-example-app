using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eolent.Kernel.Authorization;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Identifiers;
using Eolent.Kernel.Persistence;
using Eolent.Kernel.Validation;
using RealWorld.Conduit.Contracts;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The use cases of Comment. Ownership is decided here, so both surfaces obey the same rules.</summary>
public sealed class CommentService : ICommentLookup
{
    private readonly ICommentStore _store;
    private readonly IArticleStore _articles;
    private readonly IUnitOfWork _unit;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _time;
    private readonly CurrentAccount _caller;
    private readonly IPermissionChecker _permissions;

    /// <summary>Creates the service.</summary>
    public CommentService(ICommentStore store, IArticleStore articles, IUnitOfWork unit, IIdGenerator ids, TimeProvider time, CurrentAccount caller, IPermissionChecker permissions)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(articles);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(permissions);
        _store = store;
        _articles = articles;
        _unit = unit;
        _ids = ids;
        _time = time;
        _caller = caller;
        _permissions = permissions;
    }

    /// <summary>Creates a Comment written by the caller on an existing article (an unknown article is a validation error of <c>articleId</c>).</summary>
    public async Task<Comment> CreateAsync(CreateComment request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var author = _caller.RequireId();
        new CreateCommentValidator().Validate(request).ThrowIfInvalid();
        if (await _articles.GetAsync(request.ArticleId, cancellationToken).ConfigureAwait(false) is null)
        {
            throw ConduitErrors.Invalid("articleId");
        }

        var now = _time.GetUtcNow();
        var entity = new Comment { Id = _ids.NewId(), ArticleId = request.ArticleId, AuthorId = author, Body = request.Body, CreatedAt = now, UpdatedAt = now };
        _store.Add(entity);
        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        return entity;
    }

    /// <summary>One Comment of the current tenant; 404 when there is none.</summary>
    public async Task<Comment> GetRequiredAsync(Guid id, CancellationToken cancellationToken)
        => await _store.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    /// <summary>The comment of an article by its number, or null.</summary>
    public Task<Comment?> FindAsync(Guid articleId, long number, CancellationToken cancellationToken) => _store.GetByNumberAsync(articleId, number, cancellationToken);

    /// <summary>Deletes a comment. The author may; anybody else only through the native operation (<paramref name="moderation"/>) with the moderate permission. Otherwise 403.</summary>
    public async Task DeleteAsync(Comment entity, bool moderation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var caller = _caller.Caller ?? throw EolentException.Unauthenticated();
        if (entity.AuthorId != caller.Id
            && !(moderation && await _permissions.HasAsync(caller, ConduitPermissions.CommentsModerate, cancellationToken).ConfigureAwait(false)))
        {
            throw EolentException.Forbidden();
        }

        _store.Remove(entity);
        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How many rows the current tenant has.</summary>
    public Task<int> CountAsync(CancellationToken cancellationToken) => _store.CountAsync(cancellationToken);

    /// <summary>A page of the list.</summary>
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

    private static CommentInfo Info(Comment entity) => new(entity.Id, entity.Body.Length > 80 ? entity.Body[..80] : entity.Body);
}
