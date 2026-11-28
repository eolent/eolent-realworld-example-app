using System;
using System.Collections.Generic;
using System.Linq;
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

/// <summary>A Comment as the native API shows it.</summary>
/// <param name="Id">The id.</param>
/// <param name="ArticleId">The article it comments on.</param>
/// <param name="AuthorId">The account that wrote it.</param>
/// <param name="Body">The body.</param>
/// <param name="Version">The concurrency token.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="UpdatedAt">When it last changed.</param>
public sealed record CommentResponse(Guid Id, Guid ArticleId, Guid AuthorId, string Body, string Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>The envelope of a list.</summary>
/// <param name="Items">The items.</param>
/// <param name="NextCursor">The cursor of the next page.</param>
/// <param name="TotalCount">The total, when asked for.</param>
public sealed record CommentListResponse(IReadOnlyList<CommentResponse> Items, string? NextCursor, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TotalCount = null);

/// <summary>The native operations of the Comment.</summary>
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
            .EolentOperation(Module, "conduitCommentsCreate", Tenancy.TenantScoped, "Comment", "Create a Comment written by the caller on an Article.")
            .Idempotent()
            .Accepts<CreateComment>("application/json")
            .EmitsETag()
            .Produces<CommentResponse>(StatusCodes.Status201Created);
        endpoints.MapGet("/api/v1/comments/{commentId}", (Func<string, HttpContext, CommentService, Task<IResult>>)GetAsync)
            .RequirePermission(ConduitPermissions.CommentsRead)
            .EolentOperation(Module, "conduitCommentsGet", Tenancy.TenantScoped, "Comment", "One Comment of the current tenant.")
            .EmitsETag()
            .Produces<CommentResponse>(StatusCodes.Status200OK);
        endpoints.MapDelete("/api/v1/comments/{commentId}", (Func<string, HttpContext, CommentService, Task<IResult>>)DeleteAsync)
            .RequirePermission(ConduitPermissions.CommentsDelete)
            .EolentOperation(Module, "conduitCommentsDelete", Tenancy.TenantScoped, "Comment", "Delete a Comment: the caller's own, or anybody's with Conduit.Comments.Moderate.")
            .Produces(StatusCodes.Status204NoContent);
        return endpoints;
    }

    private static CommentResponse Show(Comment e) => new(e.Id, e.ArticleId, e.AuthorId, e.Body, e.Version, e.CreatedAt, e.UpdatedAt);

    private static async Task<IResult> CreateAsync(HttpContext context, CommentService service)
    {
        var request = await context.Request.ReadFromJsonAsync<CreateComment>(context.RequestAborted).ConfigureAwait(false)
            ?? throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed")]);
        var entity = await service.CreateAsync(request, context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Created($"/api/v1/comments/{entity.Id}", Show(entity));
    }

    private static async Task<IResult> GetAsync(string commentId, HttpContext context, CommentService service)
    {
        var entity = await service.GetRequiredAsync(Native.ParseId(commentId), context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static async Task<IResult> DeleteAsync(string commentId, HttpContext context, CommentService service)
    {
        var entity = await service.GetRequiredAsync(Native.ParseId(commentId), context.RequestAborted).ConfigureAwait(false);
        await service.DeleteAsync(entity, moderation: true, context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ListAsync(HttpContext context, CommentService service, ListCursorCodec codec)
    {
        var request = Native.Parse(context.Request, Spec);
        var at = Native.Position(codec, CursorPurpose, request);
        var after = at is { } p ? new CommentPosition(p.CreatedAt, p.Id) : null;
        int? total = request.IncludeTotal ? await service.CountAsync(context.RequestAborted).ConfigureAwait(false) : null;
        var page = await service.ListAsync(request.Limit, after, context.RequestAborted).ConfigureAwait(false);
        var next = page.HasMore ? Native.Cursor(codec, CursorPurpose, request, page.Items[^1].CreatedAt, page.Items[^1].Id) : null;
        return Results.Json(new CommentListResponse([.. page.Items.Select(Show)], next, total));
    }
}
