using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Manifests;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace RealWorld.Conduit.Api;

/// <summary>
/// A Comment as the native API shows it: <c>id</c>, <c>createdAt</c> and <c>updatedAt</c> are on every persisted resource (spec/api-conventions.md section 4); <c>version</c> is the concurrency token; <c>number</c>
/// is the id the RealWorld API shows. The author is its id, never an e-mail address.
/// </summary>
public sealed record CommentResponse(Guid Id, long Number, Guid ArticleId, Guid AuthorId, string Body, string Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>The envelope of a list (spec/api-conventions.md section 5).</summary>
public sealed record CommentListResponse(IReadOnlyList<CommentResponse> Items, string? NextCursor, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TotalCount = null);

/// <summary>
/// The native operations of the Comment. Each is declared once, with <c>EolentOperation</c>: the OpenAPI description and the manifest <c>operations</c> are generated from these declarations. The rules (the author is
/// the caller, own comments only, moderation of deletes) are in <see cref="CommentService"/>, shared with the RealWorld surface. A comment is never changed: there is no update.
/// </summary>
public static class CommentEndpoints
{
    private const string Module = ConduitEndpoints.Module;

    private const string CursorPurpose = "conduit-comments";

    private static readonly ListQuerySpec Spec = new()
    {
        Sortable = ["createdAt"],
        DefaultSort = new ListSort("createdAt", Descending: true),
    };

    /// <summary>Maps the operations of the Comment.</summary>
    public static IEndpointRouteBuilder MapCommentOperations(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/comments", (Func<HttpContext, CommentService, ListCursorCodec, Task<IResult>>)ListAsync)
            .RequirePermission(ConduitPermissions.CommentsRead)
            .EolentOperation(Module, "conduitCommentsList", Tenancy.TenantScoped, "Comment", "The Comments of the current tenant.")
            .EolentList(Spec)
            .Produces<CommentListResponse>(StatusCodes.Status200OK);
        endpoints.MapPost("/api/v1/comments", (Func<HttpContext, CommentService, Task<IResult>>)CreateAsync)
            .RequirePermission(ConduitPermissions.CommentsCreate)
            .EolentOperation(Module, "conduitCommentsCreate", Tenancy.TenantScoped, "Comment", "Write a Comment on an Article; its author is the caller.")
            .Idempotent()
            .Accepts<CreateComment>("application/json")
            .EmitsETag()
            .Produces<CommentResponse>(StatusCodes.Status201Created);
        endpoints.MapGet("/api/v1/comments/{commentId}", (Func<string, HttpContext, CommentService, Task<IResult>>)GetAsync)
            .RequirePermission(ConduitPermissions.CommentsRead)
            .EolentOperation(Module, "conduitCommentsGet", Tenancy.TenantScoped, "Comment", "One Comment of the current tenant.")
            .EmitsETag()
            .Produces<CommentResponse>(StatusCodes.Status200OK);

        // Own comments; another's with Conduit.Comments.Moderate as well (the only place where moderation applies).
        endpoints.MapDelete("/api/v1/comments/{commentId}", (Func<string, HttpContext, CommentService, Task<IResult>>)DeleteAsync)
            .RequirePermission(ConduitPermissions.CommentsDelete)
            .EolentOperation(Module, "conduitCommentsDelete", Tenancy.TenantScoped, "Comment", "Delete an own Comment, or another's with Conduit.Comments.Moderate.")
            .RequiresIfMatch()
            .Produces(StatusCodes.Status204NoContent);
        return endpoints;
    }

    private static CommentResponse Show(Comment entity) => new(entity.Id, entity.Number, entity.ArticleId, entity.AuthorId, entity.Body, entity.Version, entity.CreatedAt, entity.UpdatedAt);

    private static async Task<IResult> CreateAsync(HttpContext context, CommentService service)
    {
        // A body that is not JSON is a Malformed validation error (the problem-details middleware); a body that is JSON but not valid is the use case's.
        var request = await context.Request.ReadFromJsonAsync<CreateComment>(context.RequestAborted).ConfigureAwait(false)
            ?? throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed")]);
        var entity = (await service.CreateAsync(request, context.RequestAborted).ConfigureAwait(false)).Comment;
        context.Response.SetETag(entity);
        return Results.Created($"/api/v1/comments/{entity.Id}", Show(entity));
    }

    private static async Task<IResult> GetAsync(string commentId, HttpContext context, CommentService service)
    {
        var entity = await service.GetRequiredAsync(ParseId(commentId), context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static async Task<IResult> DeleteAsync(string commentId, HttpContext context, CommentService service)
    {
        var entity = await service.GetRequiredAsync(ParseId(commentId), context.RequestAborted).ConfigureAwait(false);
        context.Request.CheckIfMatch(entity);
        await service.DeleteAsync(entity, allowModeration: true, context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ListAsync(HttpContext context, CommentService service, ListCursorCodec codec)
    {
        var request = ListQueryParser.Parse(context.Request, Spec);
        var sort = request.Sort[0];
        if (request.Sort.Count > 1 || sort.Property != "createdAt" || !sort.Descending)
        {
            // Newest first only; add the sorts the entity needs here and in Spec.
            throw new EolentValidationException([ValidationItem.InvalidParameter("sort")]);
        }

        CommentPosition? after = null;
        if (request.Cursor is not null)
        {
            var position = codec.Decode(CursorPurpose, request, request.Cursor);
            if (position is null || position.Count != 2 || !Guid.TryParse(position[1], out var id)
                || !DateTimeOffset.TryParse(position[0], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var created))
            {
                throw new EolentValidationException([ValidationItem.InvalidParameter("cursor")]);
            }

            after = new CommentPosition(created, id);
        }

        int? total = request.IncludeTotal ? await service.CountAsync(context.RequestAborted).ConfigureAwait(false) : null;
        var page = await service.ListAsync(request.Limit, after, context.RequestAborted).ConfigureAwait(false);
        string? next = null;
        if (page.HasMore)
        {
            var last = page.Items[^1];
            next = codec.Encode(CursorPurpose, request, [last.CreatedAt.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture), last.Id.ToString()]);
        }

        return Results.Json(new CommentListResponse([.. page.Items.Select(Show)], next, total));
    }

    // An id that is not a UUID names nothing, like an id of another tenant: the same 404.
    private static Guid ParseId(string text) => Guid.TryParse(text, out var id) ? id : throw EolentException.NotFound();
}
