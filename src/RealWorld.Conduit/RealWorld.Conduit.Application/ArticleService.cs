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
using Microsoft.Extensions.DependencyInjection;
using RealWorld.Conduit.Contracts;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Application;

/// <summary>The use cases of Article. Ownership is decided here, so the native API and the RealWorld surface obey the same rules.</summary>
public sealed class ArticleService : IArticleLookup
{
    private readonly IArticleStore _store;
    private readonly IUnitOfWork _unit;
    private readonly IIdGenerator _ids;
    private readonly TimeProvider _time;
    private readonly CurrentAccount _caller;
    private readonly IPermissionChecker _permissions;
    private readonly IDataErrors _errors;
    private readonly IConflictRetry _retry;
    private readonly IServiceScopeFactory _scopes;

    /// <summary>Creates the service.</summary>
    public ArticleService(IArticleStore store, IUnitOfWork unit, IIdGenerator ids, TimeProvider time, CurrentAccount caller, IPermissionChecker permissions, IDataErrors errors, IConflictRetry retry, IServiceScopeFactory scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        _scopes = scopes;
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(retry);
        _store = store;
        _unit = unit;
        _ids = ids;
        _time = time;
        _caller = caller;
        _permissions = permissions;
        _errors = errors;
        _retry = retry;
    }

    /// <summary>Creates an Article written by the caller, with a slug of its own (duplicate titles are allowed).</summary>
    public async Task<Article> CreateAsync(CreateArticle request, CancellationToken cancellationToken)
    {
        try
        {
            return await CreateOnceAsync(request, unique: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (_errors.IsDuplicate(exception))
        {
            // A concurrent create took the same slug between the check and the commit: once more, in a new unit of work, with a suffix that is unique by construction.
            var scope = _scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                return await scope.ServiceProvider.GetRequiredService<ArticleService>().CreateOnceAsync(request, unique: true, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<Article> CreateOnceAsync(CreateArticle request, bool unique, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var author = _caller.RequireId();
        new CreateArticleValidator().Validate(request).ThrowIfInvalid();
        var tags = ConduitRules.CleanTags(request.TagList);
        var now = _time.GetUtcNow();
        var id = _ids.NewId();
        var slug = ConduitRules.Slugify(request.Title);
        if (unique || await _store.SlugExistsAsync(slug, cancellationToken).ConfigureAwait(false))
        {
            slug = $"{slug}-{id.ToString("N")[^10..]}";
        }

        var entity = new Article { Id = id, Slug = slug, AuthorId = author, Title = request.Title, Description = request.Description, Body = request.Body, CreatedAt = now, UpdatedAt = now };
        _store.Add(entity);
        for (var i = 0; i < tags.Count; i++)
        {
            _store.AddTag(new ArticleTag { Id = _ids.NewId(), ArticleId = id, Position = i, Name = tags[i] });
        }

        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        return entity;
    }

    /// <summary>One Article of the current tenant; 404 when there is none.</summary>
    public async Task<Article> GetRequiredAsync(Guid id, CancellationToken cancellationToken)
        => await _store.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    /// <summary>The Article with this slug; 404 when there is none.</summary>
    public async Task<Article> GetBySlugAsync(string slug, CancellationToken cancellationToken)
        => await _store.GetBySlugAsync(slug ?? string.Empty, cancellationToken).ConfigureAwait(false) ?? throw EolentException.NotFound();

    /// <summary>
    /// Changes an article of the caller's own (403 for another's), running again in a new unit of work when it loses a race (<see cref="IConflictRetry"/>). <paramref name="precondition"/>
    /// sees the freshly loaded article first: the native operation checks If-Match there, so a stale version is still 412.
    /// </summary>
    public Task<Article> UpdateAsync(Func<ArticleService, CancellationToken, Task<Article>> load, Action<Article>? precondition, UpdateArticle change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(load);
        ArgumentNullException.ThrowIfNull(change);
        return _retry.RunAsync(
            async (services, token) =>
            {
                var service = services.GetRequiredService<ArticleService>();
                var entity = await load(service, cancellationToken).ConfigureAwait(false);
                precondition?.Invoke(entity);
                await service.ApplyAsync(entity, change, cancellationToken).ConfigureAwait(false);
                return entity;
            },
            cancellationToken);
    }

    private async Task ApplyAsync(Article entity, UpdateArticle change, CancellationToken cancellationToken)
    {
        if (entity.AuthorId != _caller.RequireId())
        {
            throw EolentException.Forbidden();
        }

        foreach (var field in new[] { "title", "description", "body" })
        {
            if (change.Cleared.Contains(field))
            {
                throw ConduitErrors.Required(field);
            }
        }

        if (change.Cleared.Contains("tagList"))
        {
            throw ConduitErrors.Invalid("tagList");
        }

        new UpdateArticleValidator().Validate(change).ThrowIfInvalid();
        var changed = false;
        if (change.Title is not null && change.Title != entity.Title)
        {
            entity.Title = change.Title;
            changed = true;
        }

        if (change.Description is not null && change.Description != entity.Description)
        {
            entity.Description = change.Description;
            changed = true;
        }

        if (change.Body is not null && change.Body != entity.Body)
        {
            entity.Body = change.Body;
            changed = true;
        }

        if (change.TagList is not null)
        {
            var tags = ConduitRules.CleanTags(change.TagList);
            var rows = await _store.GetTagsAsync(entity.Id, cancellationToken).ConfigureAwait(false);
            if (!rows.Select(static r => r.Name).SequenceEqual(tags, StringComparer.Ordinal))
            {
                _store.RemoveTags(rows);
                for (var i = 0; i < tags.Count; i++)
                {
                    _store.AddTag(new ArticleTag { Id = _ids.NewId(), ArticleId = entity.Id, Position = i, Name = tags[i] });
                }

                changed = true;
            }
        }

        if (changed)
        {
            entity.UpdatedAt = _time.GetUtcNow();
        }

        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes an article with its tags, comments and favorites. The author may; anybody else only through the native operation (<paramref name="moderation"/>) and only with the moderate permission
    /// (the endpoint has already checked the delete permission). Otherwise 403.
    /// </summary>
    public async Task DeleteAsync(Article entity, bool moderation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var caller = _caller.Caller ?? throw EolentException.Unauthenticated();
        if (entity.AuthorId != caller.Id
            && !(moderation && await _permissions.HasAsync(caller, ConduitPermissions.ArticlesModerate, cancellationToken).ConfigureAwait(false)))
        {
            throw EolentException.Forbidden();
        }

        _store.Remove(entity);
        await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The caller favorites the article (once: a repeat, also a concurrent one, leaves one row and is no error).</summary>
    public async Task FavoriteAsync(Article entity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var me = _caller.RequireId();
        if (await _store.GetFavoriteAsync(me, entity.Id, cancellationToken).ConfigureAwait(false) is not null)
        {
            return;
        }

        _store.AddFavorite(new Favorite { AccountId = me, ArticleId = entity.Id, CreatedAt = _time.GetUtcNow() });
        try
        {
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (_errors.IsDuplicate(exception))
        {
            // The same account favorited the same article at the same moment: the row exists, which is the outcome asked for.
        }
    }

    /// <summary>The caller no longer favorites the article.</summary>
    public async Task UnfavoriteAsync(Article entity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var me = _caller.RequireId();
        var row = await _store.GetFavoriteAsync(me, entity.Id, cancellationToken).ConfigureAwait(false);
        if (row is not null)
        {
            _store.RemoveFavorite(row);
            await _unit.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>How many rows the current tenant has.</summary>
    public Task<int> CountAsync(CancellationToken cancellationToken) => _store.CountAsync(cancellationToken);

    /// <summary>A page of the list.</summary>
    public Task<ArticlePage> ListAsync(int limit, ArticlePosition? after, CancellationToken cancellationToken)
        => _store.ListAsync(limit, after, cancellationToken);

    /// <inheritdoc />
    public async Task<ArticleInfo?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _store.GetAsync(id, cancellationToken).ConfigureAwait(false);
        return entity is null ? null : Info(entity);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ArticleInfo>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ids.Count, IArticleLookup.MaxItems);
        var found = await _store.GetManyAsync(ids, cancellationToken).ConfigureAwait(false);
        return [.. found.Select(Info)];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ArticleInfo>> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, IArticleLookup.MaxItems);
        var found = await _store.SearchAsync(text, limit, cancellationToken).ConfigureAwait(false);
        return [.. found.Select(Info)];
    }

    private static ArticleInfo Info(Article entity) => new(entity.Id, entity.Title);
}
