using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Data;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Manifests;
using RealWorld.Conduit.Application;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace RealWorld.Conduit.Api;

/// <summary>An Article as the native API shows it: <c>id</c>, <c>createdAt</c> and <c>updatedAt</c> are on every persisted resource (spec/api-conventions.md section 4); <c>version</c> is the concurrency token. The author is its id, never an e-mail address.</summary>
public sealed record ArticleResponse(Guid Id, string Slug, string Title, string Description, string Body, IReadOnlyList<string> TagList, Guid AuthorId, string Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>An item of the native list: an article without its body.</summary>
public sealed record ArticleSummaryResponse(Guid Id, string Slug, string Title, string Description, IReadOnlyList<string> TagList, Guid AuthorId, string Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>The envelope of a list (spec/api-conventions.md section 5).</summary>
public sealed record ArticleListResponse(IReadOnlyList<ArticleSummaryResponse> Items, string? NextCursor, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TotalCount = null);

/// <summary>
/// The native operations of the Article. Each is declared once, with <c>EolentOperation</c>: the OpenAPI description and the manifest <c>operations</c> are generated from these declarations. The rules (the author is
/// the caller, own articles only, moderation of deletes) are in <see cref="ArticleService"/>, shared with the RealWorld surface.
/// </summary>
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
            .EolentOperation(Module, "conduitArticlesList", Tenancy.TenantScoped, "Article", "The Articles of the current tenant, newest first, without their bodies.")
            .EolentList(Spec)
            .Produces<ArticleListResponse>(StatusCodes.Status200OK);
        endpoints.MapPost("/api/v1/articles", (Func<HttpContext, ArticleService, Task<IResult>>)CreateAsync)
            .RequirePermission(ConduitPermissions.ArticlesCreate)
            .EolentOperation(Module, "conduitArticlesCreate", Tenancy.TenantScoped, "Article", "Write an Article; its author is the caller.")
            .Idempotent()
            .Accepts<CreateArticle>("application/json")
            .EmitsETag()
            .Produces<ArticleResponse>(StatusCodes.Status201Created);
        endpoints.MapGet("/api/v1/articles/{articleId}", (Func<string, HttpContext, ArticleService, Task<IResult>>)GetAsync)
            .RequirePermission(ConduitPermissions.ArticlesRead)
            .EolentOperation(Module, "conduitArticlesGet", Tenancy.TenantScoped, "Article", "One Article of the current tenant.")
            .EmitsETag()
            .Produces<ArticleResponse>(StatusCodes.Status200OK);

        // No If-Match: the change is last-write-wins (decision 9 of the brief, like PUT on the RealWorld surface), and a lost race is repeated (ConflictRetry); 503 when the attempts are used up.
        endpoints.MapPatch("/api/v1/articles/{articleId}", (Func<string, HttpContext, IServiceScopeFactory, Task<IResult>>)UpdateAsync)
            .RequirePermission(ConduitPermissions.ArticlesUpdate)
            .EolentOperation(Module, "conduitArticlesUpdate", Tenancy.TenantScoped, "Article", "Change an own Article (JSON Merge Patch): title, description, body and tags; the slug does not change.")
            .Accepts<UpdateArticle>("application/merge-patch+json", "application/json")
            .RetriesOnConflict()
            .EmitsETag()
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .Produces<ArticleResponse>(StatusCodes.Status200OK);

        // Own articles; another's with Conduit.Articles.Moderate as well (the only place where moderation applies).
        endpoints.MapDelete("/api/v1/articles/{articleId}", (Func<string, HttpContext, ArticleService, Task<IResult>>)DeleteAsync)
            .RequirePermission(ConduitPermissions.ArticlesDelete)
            .EolentOperation(Module, "conduitArticlesDelete", Tenancy.TenantScoped, "Article", "Delete an own Article, or another's with Conduit.Articles.Moderate.")
            .RequiresIfMatch()
            .Produces(StatusCodes.Status204NoContent);
        return endpoints;
    }

    private static ArticleResponse Show(ArticleView view)
    {
        var a = view.Article;
        return new(a.Id, a.Slug, a.Title, a.Description, a.Body, view.TagList, a.AuthorId, a.Version, a.CreatedAt, a.UpdatedAt);
    }

    private static ArticleSummaryResponse Summary(ArticleView view)
    {
        var a = view.Article;
        return new(a.Id, a.Slug, a.Title, a.Description, view.TagList, a.AuthorId, a.Version, a.CreatedAt, a.UpdatedAt);
    }

    private static async Task<IResult> CreateAsync(HttpContext context, ArticleService service)
    {
        // A body that is not JSON is a Malformed validation error (the problem-details middleware); a body that is JSON but not valid is the use case's.
        var request = await context.Request.ReadFromJsonAsync<CreateArticle>(context.RequestAborted).ConfigureAwait(false)
            ?? throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed")]);
        var view = await service.CreateAsync(request, context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(view.Article);
        return Results.Created($"/api/v1/articles/{view.Article.Id}", Show(view));
    }

    private static async Task<IResult> GetAsync(string articleId, HttpContext context, ArticleService service)
    {
        var entity = await service.GetRequiredAsync(ParseId(articleId), context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(await service.ViewAsync(entity, context.RequestAborted).ConfigureAwait(false)));
    }

    private static async Task<IResult> UpdateAsync(string articleId, HttpContext context, IServiceScopeFactory scopes)
    {
        var id = ParseId(articleId);
        var patch = await JsonSerializer.DeserializeAsync<JsonElement>(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        if (patch.ValueKind != JsonValueKind.Object)
        {
            throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed")]);
        }

        var change = ArticleJson.ReadChange(patch);
        var view = await ConflictRetry.RunAsync(
            scopes,
            async (provider, token) =>
            {
                var service = provider.GetRequiredService<ArticleService>();
                var entity = await service.GetRequiredAsync(id, token).ConfigureAwait(false);
                // No If-Match is required (last write wins, retried on a lost race), but one that the client sends is a precondition and is evaluated: a stale version is 412, never silently overwritten.
                if (context.Request.Headers.IfMatch.Count > 0)
                {
                    context.Request.CheckIfMatch(entity);
                }

                await service.UpdateAsync(entity, change, token).ConfigureAwait(false);
                return await service.ViewAsync(entity, token).ConfigureAwait(false);
            },
            new ConflictRetryOptions(),
            context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(view.Article);
        return Results.Ok(Show(view));
    }

    private static async Task<IResult> DeleteAsync(string articleId, HttpContext context, ArticleService service)
    {
        var entity = await service.GetRequiredAsync(ParseId(articleId), context.RequestAborted).ConfigureAwait(false);
        context.Request.CheckIfMatch(entity);
        await service.DeleteAsync(entity, allowModeration: true, context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ListAsync(HttpContext context, ArticleService service, ListCursorCodec codec)
    {
        var request = ListQueryParser.Parse(context.Request, Spec);
        var sort = request.Sort[0];
        if (request.Sort.Count > 1 || sort.Property != "createdAt" || !sort.Descending)
        {
            // Newest first only.
            throw new EolentValidationException([ValidationItem.InvalidParameter("sort")]);
        }

        ArticlePosition? after = null;
        if (request.Cursor is not null)
        {
            var position = codec.Decode(CursorPurpose, request, request.Cursor);
            if (position is null || position.Count != 2 || !Guid.TryParse(position[1], out var id)
                || !DateTimeOffset.TryParse(position[0], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var created))
            {
                throw new EolentValidationException([ValidationItem.InvalidParameter("cursor")]);
            }

            after = new ArticlePosition(created, id);
        }

        int? total = request.IncludeTotal ? await service.CountAsync(context.RequestAborted).ConfigureAwait(false) : null;
        var page = await service.ListAsync(request.Limit, after, context.RequestAborted).ConfigureAwait(false);
        string? next = null;
        if (page.HasMore)
        {
            var last = page.Items[^1];
            next = codec.Encode(CursorPurpose, request, [last.CreatedAt.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture), last.Id.ToString()]);
        }

        var views = await service.ViewManyAsync(page.Items, context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new ArticleListResponse([.. views.Select(Summary)], next, total));
    }

    // An id that is not a UUID names nothing, like an id of another tenant: the same 404.
    private static Guid ParseId(string text) => Guid.TryParse(text, out var id) ? id : throw EolentException.NotFound();
}

/// <summary>Reads the JSON of an article change, for both surfaces: an absent property is left alone, null is recorded in <c>Cleared</c>, a value of the wrong type is invalid.</summary>
internal static class ArticleJson
{
    public static UpdateArticle ReadChange(JsonElement article)
    {
        var cleared = new HashSet<string>(StringComparer.Ordinal);
        return new UpdateArticle
        {
            Title = ReadText(article, "title", cleared),
            Description = ReadText(article, "description", cleared),
            Body = ReadText(article, "body", cleared),
            TagList = ReadTags(article, cleared),
            Cleared = cleared,
        };
    }

    public static string? ReadText(JsonElement article, string name, HashSet<string>? cleared)
    {
        if (!article.TryGetProperty(name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            cleared?.Add(name);
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new EolentValidationException([ValidationItem.Invalid("/" + name)]);
    }

    public static IReadOnlyList<string>? ReadTags(JsonElement article, HashSet<string>? cleared)
    {
        if (!article.TryGetProperty("tagList", out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            cleared?.Add("tagList");
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(static e => e.ValueKind != JsonValueKind.String))
        {
            throw new EolentValidationException([ValidationItem.Invalid("/tagList")]);
        }

        return [.. value.EnumerateArray().Select(static e => e.GetString()!)];
    }
}
