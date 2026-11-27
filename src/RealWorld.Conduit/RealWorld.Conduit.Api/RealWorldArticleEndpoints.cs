using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Data;
using Eolent.Kernel.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RealWorld.Conduit.Application;

namespace RealWorld.Conduit.Api;

/// <summary>An article of the RealWorld API (the ten properties of the specification). The author is a profile: no e-mail address.</summary>
/// <param name="Slug">The slug.</param>
/// <param name="Title">The title.</param>
/// <param name="Description">The description.</param>
/// <param name="Body">The body.</param>
/// <param name="TagList">The tags, in the order they were sent.</param>
/// <param name="CreatedAt">When it was written (ISO 8601, UTC, milliseconds).</param>
/// <param name="UpdatedAt">When it was last changed.</param>
/// <param name="Favorited">Whether the caller favorited it.</param>
/// <param name="FavoritesCount">How many accounts favorited it.</param>
/// <param name="Author">The author.</param>
public sealed record RealWorldArticle(string Slug, string Title, string Description, string Body, IReadOnlyList<string> TagList, string CreatedAt, string UpdatedAt, bool Favorited, int FavoritesCount, RealWorldProfile Author);

/// <summary>An item of a RealWorld list: an article without its body (nine properties).</summary>
/// <param name="Slug">The slug.</param>
/// <param name="Title">The title.</param>
/// <param name="Description">The description.</param>
/// <param name="TagList">The tags, in the order they were sent.</param>
/// <param name="CreatedAt">When it was written.</param>
/// <param name="UpdatedAt">When it was last changed.</param>
/// <param name="Favorited">Whether the caller favorited it.</param>
/// <param name="FavoritesCount">How many accounts favorited it.</param>
/// <param name="Author">The author.</param>
public sealed record RealWorldArticleItem(string Slug, string Title, string Description, IReadOnlyList<string> TagList, string CreatedAt, string UpdatedAt, bool Favorited, int FavoritesCount, RealWorldProfile Author);

/// <summary>The envelope <c>{"article": ...}</c>.</summary>
/// <param name="Article">The article.</param>
public sealed record RealWorldArticleEnvelope(RealWorldArticle Article);

/// <summary>The envelope <c>{"articles": [...], "articlesCount": n}</c>; the count is of all matching articles, not of the page.</summary>
/// <param name="Articles">The page.</param>
/// <param name="ArticlesCount">How many match in all.</param>
public sealed record RealWorldArticleList(IReadOnlyList<RealWorldArticleItem> Articles, int ArticlesCount);

/// <summary>The envelope <c>{"tags": [...]}</c>.</summary>
/// <param name="Tags">Every tag in use.</param>
public sealed record RealWorldTagList(IReadOnlyList<string> Tags);

/// <summary>
/// The RealWorld surface of articles and tags over <see cref="ArticleService"/>, which holds every rule. Reads (the list, one article, the tags) are public on purpose and declare nothing; everything else declares
/// <c>RequireAuthenticatedCaller</c>, so the kernel answers 401 before a handler runs. Changes have no version on this surface: PUT and DELETE run through <c>ConflictRetry</c>, and an exhausted retry is the error
/// branch's 503 <c>{"errors":{"server":["is busy, try again"]}}</c> with <c>Retry-After</c>. The surface never moderates: a moderator deletes another's article through the native operation only.
/// </summary>
public static class RealWorldArticleEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Maps the endpoints.</summary>
    public static IEndpointRouteBuilder MapConduitRealWorldArticles(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/articles", (Func<HttpContext, ArticleService, Task<IResult>>)ListAsync);
        endpoints.MapGet("/api/articles/feed", (Func<HttpContext, ArticleService, Task<IResult>>)FeedAsync)
            .RequireAuthenticatedCaller();
        endpoints.MapPost("/api/articles", (Func<HttpContext, ArticleService, Task<IResult>>)CreateAsync)
            .RequireAuthenticatedCaller();
        endpoints.MapGet("/api/articles/{slug}", (Func<HttpContext, string, ArticleService, Task<IResult>>)GetAsync);
        endpoints.MapPut("/api/articles/{slug}", (Func<HttpContext, string, IServiceScopeFactory, Task<IResult>>)UpdateAsync)
            .RequireAuthenticatedCaller();
        endpoints.MapDelete("/api/articles/{slug}", (Func<HttpContext, string, IServiceScopeFactory, Task<IResult>>)DeleteAsync)
            .RequireAuthenticatedCaller();

        // Favorite and unfavorite: idempotent, run through ConflictRetry (a concurrent favorite of the same pair is a lost race; the next attempt finds the row).
        endpoints.MapPost("/api/articles/{slug}/favorite", (Func<HttpContext, string, IServiceScopeFactory, Task<IResult>>)FavoriteAsync)
            .RequireAuthenticatedCaller();
        endpoints.MapDelete("/api/articles/{slug}/favorite", (Func<HttpContext, string, IServiceScopeFactory, Task<IResult>>)UnfavoriteAsync)
            .RequireAuthenticatedCaller();
        endpoints.MapGet("/api/tags", (Func<HttpContext, ArticleService, Task<IResult>>)TagsAsync);
        return endpoints;
    }

    /// <summary>The surface's view of an article of the use cases.</summary>
    public static RealWorldArticle Of(ArticleView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var a = view.Article;
        return new(a.Slug, a.Title, a.Description, a.Body, view.TagList, Time(a.CreatedAt), Time(a.UpdatedAt), view.Favorited, view.FavoritesCount, RealWorldProfile.Of(view.Author));
    }

    /// <summary>The surface's view of an article in a list: no body.</summary>
    public static RealWorldArticleItem ItemOf(ArticleView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var a = view.Article;
        return new(a.Slug, a.Title, a.Description, view.TagList, Time(a.CreatedAt), Time(a.UpdatedAt), view.Favorited, view.FavoritesCount, RealWorldProfile.Of(view.Author));
    }

    private static string Time(DateTimeOffset at) => RealWorldTime.Of(at);

    private static async Task<IResult> ListAsync(HttpContext context, ArticleService service)
    {
        var query = context.Request.Query;
        var filter = new ArticleFilter(Text(query, "tag"), Text(query, "author"), Text(query, "favorited"), Number(query, "offset"), Number(query, "limit"));
        return List(await service.ListAsync(filter, context.RequestAborted).ConfigureAwait(false));
    }

    private static async Task<IResult> FeedAsync(HttpContext context, ArticleService service)
    {
        var query = context.Request.Query;
        return List(await service.FeedAsync(Number(query, "offset"), Number(query, "limit"), context.RequestAborted).ConfigureAwait(false));
    }

    private static async Task<IResult> CreateAsync(HttpContext context, ArticleService service)
    {
        var article = await RealWorldJson.ReadEnvelopeAsync(context, "article").ConfigureAwait(false);

        // A null tagList on create is no tags (the field is optional); on a change it is refused, as the suite asks.
        var request = new CreateArticle(
            ArticleJson.ReadText(article, "title", null),
            ArticleJson.ReadText(article, "description", null),
            ArticleJson.ReadText(article, "body", null),
            ArticleJson.ReadTags(article, null));
        var view = await service.CreateAsync(request, context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new RealWorldArticleEnvelope(Of(view)), Json, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> GetAsync(HttpContext context, string slug, ArticleService service)
    {
        var entity = await service.GetBySlugAsync(slug, context.RequestAborted).ConfigureAwait(false);
        return Show(await service.ViewAsync(entity, context.RequestAborted).ConfigureAwait(false));
    }

    private static async Task<IResult> UpdateAsync(HttpContext context, string slug, IServiceScopeFactory scopes)
    {
        var change = ArticleJson.ReadChange(await RealWorldJson.ReadEnvelopeAsync(context, "article").ConfigureAwait(false));
        var view = await ConflictRetry.RunAsync(
            scopes,
            async (provider, token) =>
            {
                var service = provider.GetRequiredService<ArticleService>();
                var entity = await service.GetBySlugAsync(slug, token).ConfigureAwait(false);
                await service.UpdateAsync(entity, change, token).ConfigureAwait(false);
                return await service.ViewAsync(entity, token).ConfigureAwait(false);
            },
            new ConflictRetryOptions(),
            context.RequestAborted).ConfigureAwait(false);
        return Show(view);
    }

    private static async Task<IResult> DeleteAsync(HttpContext context, string slug, IServiceScopeFactory scopes)
    {
        await ConflictRetry.RunAsync(
            scopes,
            async (provider, token) =>
            {
                var service = provider.GetRequiredService<ArticleService>();
                var entity = await service.GetBySlugAsync(slug, token).ConfigureAwait(false);
                await service.DeleteAsync(entity, allowModeration: false, token).ConfigureAwait(false);
            },
            new ConflictRetryOptions(),
            context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static Task<IResult> FavoriteAsync(HttpContext context, string slug, IServiceScopeFactory scopes)
        => ChangeFavoriteAsync(context, slug, scopes, favorite: true);

    private static Task<IResult> UnfavoriteAsync(HttpContext context, string slug, IServiceScopeFactory scopes)
        => ChangeFavoriteAsync(context, slug, scopes, favorite: false);

    private static async Task<IResult> ChangeFavoriteAsync(HttpContext context, string slug, IServiceScopeFactory scopes, bool favorite)
    {
        var view = await ConflictRetry.RunAsync(
            scopes,
            async (provider, token) =>
            {
                var service = provider.GetRequiredService<ArticleService>();
                var entity = await service.GetBySlugAsync(slug, token).ConfigureAwait(false);
                return favorite
                    ? await service.FavoriteAsync(entity, token).ConfigureAwait(false)
                    : await service.UnfavoriteAsync(entity, token).ConfigureAwait(false);
            },
            new ConflictRetryOptions(),
            context.RequestAborted).ConfigureAwait(false);
        return Show(view);
    }

    private static async Task<IResult> TagsAsync(HttpContext context, ArticleService service)
        => Results.Json(new RealWorldTagList(await service.TagsAsync(context.RequestAborted).ConfigureAwait(false)), Json);

    private static IResult Show(ArticleView view) => Results.Json(new RealWorldArticleEnvelope(Of(view)), Json);

    private static IResult List(ArticleViewSlice slice) => Results.Json(new RealWorldArticleList([.. slice.Items.Select(ItemOf)], slice.Total), Json);

    private static string? Text(IQueryCollection query, string name)
        => query.TryGetValue(name, out var values) && !string.IsNullOrEmpty(values.ToString()) ? values.ToString() : null;

    // A paging parameter: absent or empty is the default, a whole number is its value, anything else is invalid (422 on the parameter's name).
    private static int? Number(IQueryCollection query, string name)
    {
        var text = Text(query, name);
        if (text is null)
        {
            return null;
        }

        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new EolentValidationException([ValidationItem.InvalidParameter(name)]);
    }
}

/// <summary>The request bodies of the RealWorld API: <c>{"&lt;name&gt;": {...}}</c>.</summary>
internal static class RealWorldJson
{
    /// <summary>The object under <paramref name="name"/>; a body that is not JSON is invalid (<c>body</c>), a missing or null one is blank and another kind is invalid (the field <paramref name="name"/>).</summary>
    public static async Task<JsonElement> ReadEnvelopeAsync(HttpContext context, string name)
    {
        JsonElement body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<JsonElement>(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed", "/body", null, null)]);
        }

        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty(name, out var inner) || inner.ValueKind == JsonValueKind.Null)
        {
            throw new EolentValidationException([ValidationItem.Required("/" + name)]);
        }

        return inner.ValueKind == JsonValueKind.Object ? inner : throw new EolentValidationException([ValidationItem.Invalid("/" + name)]);
    }
}
