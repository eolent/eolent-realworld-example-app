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

/// <summary>A comment of the RealWorld API (the five properties of the specification). <c>id</c> is the comment's number; the author is a profile: no e-mail address.</summary>
/// <param name="Id">The comment's number.</param>
/// <param name="CreatedAt">When it was written (ISO 8601, UTC, milliseconds).</param>
/// <param name="UpdatedAt">When it was last changed (comments are never changed: the same instant).</param>
/// <param name="Body">The body.</param>
/// <param name="Author">The author.</param>
public sealed record RealWorldComment(long Id, string CreatedAt, string UpdatedAt, string Body, RealWorldProfile Author)
{
    /// <summary>The surface's view of a comment of the use cases.</summary>
    public static RealWorldComment Of(CommentView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var c = view.Comment;
        return new(c.Number, RealWorldTime.Of(c.CreatedAt), RealWorldTime.Of(c.UpdatedAt), c.Body, RealWorldProfile.Of(view.Author));
    }
}

/// <summary>The envelope <c>{"comment": ...}</c>.</summary>
/// <param name="Comment">The comment.</param>
public sealed record RealWorldCommentEnvelope(RealWorldComment Comment);

/// <summary>The envelope <c>{"comments": [...]}</c>.</summary>
/// <param name="Comments">The comments of the article, newest first.</param>
public sealed record RealWorldCommentList(IReadOnlyList<RealWorldComment> Comments);

/// <summary>
/// The RealWorld surface of comments (<c>/api/articles/{slug}/comments</c>) over <see cref="CommentService"/>, which holds every rule. The list is public on purpose and declares nothing (a token, when sent, decides
/// each author's <c>following</c>); writing and deleting declare <c>RequireAuthenticatedCaller</c>. The surface never moderates: a moderator deletes another's comment through the native operation only.
/// Errors name the article while the slug is being looked up and the comment afterwards, so an unknown article is <c>article: not found</c> and an unknown comment <c>comment: not found</c>.
/// </summary>
public static class RealWorldCommentEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Maps the endpoints.</summary>
    public static IEndpointRouteBuilder MapConduitRealWorldComments(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/articles/{slug}/comments", (Func<HttpContext, string, ArticleService, CommentService, Task<IResult>>)ListAsync);
        endpoints.MapPost("/api/articles/{slug}/comments", (Func<HttpContext, string, ArticleService, CommentService, Task<IResult>>)CreateAsync)
            .RequireAuthenticatedCaller();
        endpoints.MapDelete("/api/articles/{slug}/comments/{id}", (Func<HttpContext, string, string, IServiceScopeFactory, Task<IResult>>)DeleteAsync)
            .RequireAuthenticatedCaller();
        return endpoints;
    }

    private static async Task<IResult> ListAsync(HttpContext context, string slug, ArticleService articles, CommentService comments)
    {
        RealWorldErrors.SetResource(context, "article");
        var article = await articles.GetBySlugAsync(slug, context.RequestAborted).ConfigureAwait(false);
        var views = await comments.ListForArticleAsync(article.Id, context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new RealWorldCommentList([.. views.Select(RealWorldComment.Of)]), Json);
    }

    private static async Task<IResult> CreateAsync(HttpContext context, string slug, ArticleService articles, CommentService comments)
    {
        RealWorldErrors.SetResource(context, "article");
        var article = await articles.GetBySlugAsync(slug, context.RequestAborted).ConfigureAwait(false);
        var comment = await RealWorldJson.ReadEnvelopeAsync(context, "comment").ConfigureAwait(false);
        var body = ArticleJson.ReadText(comment, "body", null);
        RealWorldErrors.SetResource(context, "comment");
        var view = await comments.CreateAsync(new CreateComment(article.Id, body), context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new RealWorldCommentEnvelope(RealWorldComment.Of(view)), Json, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> DeleteAsync(HttpContext context, string slug, string id, IServiceScopeFactory scopes)
    {
        await ConflictRetry.RunAsync(
            scopes,
            async (provider, token) =>
            {
                RealWorldErrors.SetResource(context, "article");
                var article = await provider.GetRequiredService<ArticleService>().GetBySlugAsync(slug, token).ConfigureAwait(false);
                RealWorldErrors.SetResource(context, "comment");

                // A number that is not a whole number names no comment: the same 404 as an unknown one.
                if (!long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    throw EolentException.NotFound();
                }

                var service = provider.GetRequiredService<CommentService>();
                var entity = await service.GetOnArticleAsync(article.Id, number, token).ConfigureAwait(false);
                await service.DeleteAsync(entity, allowModeration: false, token).ConfigureAwait(false);
            },
            new ConflictRetryOptions(),
            context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }
}

/// <summary>The times of the RealWorld API.</summary>
internal static class RealWorldTime
{
    // Milliseconds in UTC: what the database keeps (microseconds) and what was just written show the same instant the same way.
    public static string Of(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
