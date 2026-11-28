using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Manifests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Api;

/// <summary>An Article as the native API shows it.</summary>
/// <param name="Id">The id.</param>
/// <param name="Slug">The slug (made once from the title).</param>
/// <param name="Title">The title.</param>
/// <param name="Description">The description.</param>
/// <param name="Body">The body.</param>
/// <param name="AuthorId">The account that wrote it.</param>
/// <param name="Version">The concurrency token.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="UpdatedAt">When it last changed.</param>
public sealed record ArticleResponse(Guid Id, string Slug, string Title, string Description, string Body, Guid AuthorId, string Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>The envelope of a list.</summary>
/// <param name="Items">The items.</param>
/// <param name="NextCursor">The cursor of the next page.</param>
/// <param name="TotalCount">The total, when asked for.</param>
public sealed record ArticleListResponse(IReadOnlyList<ArticleResponse> Items, string? NextCursor, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TotalCount = null);

/// <summary>What a client of the native API sends to create an Article (the author is the caller).</summary>
/// <param name="Title">The title.</param>
/// <param name="Description">The description.</param>
/// <param name="Body">The body.</param>
public sealed record NewArticle(string Title, string Description, string Body);

/// <summary>The native operations of the Article.</summary>
public static class ArticleEndpoints
{
    private const string Module = ConduitEndpoints.Module;

    private const string CursorPurpose = "conduit-articles";

    private static readonly ListQuerySpec Spec = new()
    {
        Sortable = ["createdAt"],
        DefaultSort = new ListSort("createdAt", Descending: true),
    };

    /// <summary>Maps the operations of the Article.</summary>
    public static IEndpointRouteBuilder MapArticleOperations(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/articles", (Func<HttpContext, ArticleService, ListCursorCodec, Task<IResult>>)ListAsync)
            .RequirePermission(ConduitPermissions.ArticlesRead)
            .EolentOperation(Module, "conduitArticlesList", Tenancy.TenantScoped, "Article", "The Articles of the current tenant.")
            .EolentList(Spec)
            .Produces<ArticleListResponse>(StatusCodes.Status200OK);
        endpoints.MapPost("/api/v1/articles", (Func<HttpContext, ArticleService, Task<IResult>>)CreateAsync)
            .RequirePermission(ConduitPermissions.ArticlesCreate)
            .EolentOperation(Module, "conduitArticlesCreate", Tenancy.TenantScoped, "Article", "Create an Article written by the caller.")
            .Idempotent()
            .Accepts<NewArticle>("application/json")
            .EmitsETag()
            .Produces<ArticleResponse>(StatusCodes.Status201Created);
        endpoints.MapGet("/api/v1/articles/{articleId}", (Func<string, HttpContext, ArticleService, Task<IResult>>)GetAsync)
            .RequirePermission(ConduitPermissions.ArticlesRead)
            .EolentOperation(Module, "conduitArticlesGet", Tenancy.TenantScoped, "Article", "One Article of the current tenant.")
            .EmitsETag()
            .Produces<ArticleResponse>(StatusCodes.Status200OK);
        endpoints.MapPatch("/api/v1/articles/{articleId}", (Func<string, HttpContext, ArticleService, Task<IResult>>)UpdateAsync)
            .RequirePermission(ConduitPermissions.ArticlesUpdate)
            .EolentOperation(Module, "conduitArticlesUpdate", Tenancy.TenantScoped, "Article", "Change an Article of the caller's own (JSON Merge Patch); the slug does not change.")
            .Accepts<UpdateArticle>("application/merge-patch+json", "application/json")
            .RequiresIfMatch()
            .EmitsETag()
            .Produces<ArticleResponse>(StatusCodes.Status200OK);
        endpoints.MapDelete("/api/v1/articles/{articleId}", (Func<string, HttpContext, ArticleService, Task<IResult>>)DeleteAsync)
            .RequirePermission(ConduitPermissions.ArticlesDelete)
            .EolentOperation(Module, "conduitArticlesDelete", Tenancy.TenantScoped, "Article", "Delete an Article with its comments and favorites: the caller's own, or anybody's with Conduit.Articles.Moderate.")
            .Produces(StatusCodes.Status204NoContent);
        return endpoints;
    }

    private static ArticleResponse Show(Article e) => new(e.Id, e.Slug, e.Title, e.Description, e.Body, e.AuthorId, e.Version, e.CreatedAt, e.UpdatedAt);

    private static async Task<IResult> CreateAsync(HttpContext context, ArticleService service)
    {
        var request = await context.Request.ReadFromJsonAsync<NewArticle>(context.RequestAborted).ConfigureAwait(false)
            ?? throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed")]);
        var entity = await service.CreateAsync(new CreateArticle(request.Title, request.Description, request.Body), context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Created($"/api/v1/articles/{entity.Id}", Show(entity));
    }

    private static async Task<IResult> GetAsync(string articleId, HttpContext context, ArticleService service)
    {
        var entity = await service.GetRequiredAsync(Native.ParseId(articleId), context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static async Task<IResult> UpdateAsync(string articleId, HttpContext context, ArticleService service)
    {
        var id = Native.ParseId(articleId);

        // The precondition comes before the body is looked at: a stale or missing If-Match is 412 or 428 whatever the body says.
        var current = await service.GetRequiredAsync(id, context.RequestAborted).ConfigureAwait(false);
        context.Request.CheckIfMatch(current);
        var patch = await JsonSerializer.DeserializeAsync<JsonElement>(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        if (patch.ValueKind != JsonValueKind.Object)
        {
            throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed")]);
        }

        var cleared = new HashSet<string>();
        var change = new UpdateArticle
        {
            Title = Native.ReadText(patch, "title", cleared),
            Description = Native.ReadText(patch, "description", cleared),
            Body = Native.ReadText(patch, "body", cleared),
            Cleared = cleared,
        };

        // The use case runs through ConflictRetry like the PUT of the RealWorld surface, but each attempt loads the article again and checks If-Match against it: with a precondition the 412 is the
        // contract (the kernel refuses RetriesOnConflict beside RequiresIfMatch), so a change that lost the race to another version is 412, not a silent overwrite.
        var entity = await service.UpdateAsync((s, ct) => s.GetRequiredAsync(id, ct), context.Request.CheckIfMatch, change, context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static async Task<IResult> DeleteAsync(string articleId, HttpContext context, ArticleService service)
    {
        var entity = await service.GetRequiredAsync(Native.ParseId(articleId), context.RequestAborted).ConfigureAwait(false);
        await service.DeleteAsync(entity, moderation: true, context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ListAsync(HttpContext context, ArticleService service, ListCursorCodec codec)
    {
        var request = Native.Parse(context.Request, Spec);
        var at = Native.Position(codec, CursorPurpose, request);
        var after = at is { } p ? new ArticlePosition(p.CreatedAt, p.Id) : null;
        int? total = request.IncludeTotal ? await service.CountAsync(context.RequestAborted).ConfigureAwait(false) : null;
        var page = await service.ListAsync(request.Limit, after, context.RequestAborted).ConfigureAwait(false);
        var next = page.HasMore ? Native.Cursor(codec, CursorPurpose, request, page.Items[^1].CreatedAt, page.Items[^1].Id) : null;
        return Results.Json(new ArticleListResponse([.. page.Items.Select(Show)], next, total));
    }
}
