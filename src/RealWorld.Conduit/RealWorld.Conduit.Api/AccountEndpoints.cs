using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Audit;
using Eolent.Kernel.Errors;
using Eolent.Kernel.Manifests;
using Eolent.Kernel.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Api;

/// <summary>An Account as the native API shows it to a moderator: with the e-mail address, without the password hash and the moderator flag.</summary>
/// <param name="Id">The id.</param>
/// <param name="Username">The username.</param>
/// <param name="Email">The e-mail address.</param>
/// <param name="Bio">The bio.</param>
/// <param name="Image">The image.</param>
/// <param name="Version">The concurrency token.</param>
/// <param name="CreatedAt">When it was created.</param>
/// <param name="UpdatedAt">When it last changed.</param>
public sealed record AccountResponse(Guid Id, string Username, string Email, string? Bio, string? Image, string Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>The envelope of a list (spec/api-conventions.md section 5).</summary>
/// <param name="Items">The items.</param>
/// <param name="NextCursor">The cursor of the next page.</param>
/// <param name="TotalCount">The total, when asked for.</param>
public sealed record AccountListResponse(IReadOnlyList<AccountResponse> Items, string? NextCursor, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TotalCount = null);

/// <summary>The body of <c>set-moderator</c>: <c>{"moderator": true}</c> promotes, <c>false</c> demotes. It is the only record that carries the flag.</summary>
/// <param name="Moderator">Whether the account is a moderator.</param>
public sealed record SetModerator(bool Moderator);

/// <summary>The native operations of the Account. Accounts are made by registration only (<c>POST /api/users</c>), so there is no create and no delete.</summary>
public static class AccountEndpoints
{
    private const string Module = ConduitEndpoints.Module;

    private const string CursorPurpose = "conduit-accounts";

    private static readonly ListQuerySpec Spec = new()
    {
        Sortable = ["createdAt"],
        DefaultSort = new ListSort("createdAt", Descending: true),
    };

    /// <summary>Maps the operations of the Account.</summary>
    public static IEndpointRouteBuilder MapAccountOperations(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/v1/accounts", (Func<HttpContext, AccountService, ListCursorCodec, Task<IResult>>)ListAsync)
            .RequirePermission(ConduitPermissions.AccountsRead)
            .EolentOperation(Module, "conduitAccountsList", Tenancy.TenantScoped, "Account", "The Accounts of the current tenant, with their e-mail addresses (each read is audited).")
            .EolentList(Spec)
            .Produces<AccountListResponse>(StatusCodes.Status200OK);
        endpoints.MapGet("/api/v1/accounts/{accountId}", (Func<string, HttpContext, AccountService, Task<IResult>>)GetAsync)
            .RequirePermission(ConduitPermissions.AccountsRead)
            .EolentOperation(Module, "conduitAccountsGet", Tenancy.TenantScoped, "Account", "One Account of the current tenant, with its e-mail address (the read is audited).")
            .EmitsETag()
            .Produces<AccountResponse>(StatusCodes.Status200OK);
        endpoints.MapPatch("/api/v1/accounts/{accountId}", (Func<string, HttpContext, AccountService, Task<IResult>>)UpdateAsync)
            .RequirePermission(ConduitPermissions.AccountsUpdate)
            .EolentOperation(Module, "conduitAccountsUpdate", Tenancy.TenantScoped, "Account", "Change an Account (JSON Merge Patch): username, e-mail, bio and image.")
            .Accepts<UpdateAccount>("application/merge-patch+json", "application/json")
            .RequiresIfMatch()
            .EmitsETag()
            .Produces<AccountResponse>(StatusCodes.Status200OK);
        endpoints.MapPost("/api/v1/accounts/{accountId}/actions/set-moderator", (Func<string, HttpContext, AccountService, Task<IResult>>)SetModeratorAsync)
            .RequirePermission(ConduitPermissions.AccountsSetModerator)
            .EolentOperation(Module, "conduitAccountsSetModerator", Tenancy.TenantScoped, "Account", "Promote or demote a moderator; the last moderator cannot be demoted (409).")
            .Accepts<SetModerator>("application/json")
            .RetriesOnConflict()
            .Produces<AccountResponse>(StatusCodes.Status200OK);
        return endpoints;
    }

    internal static AccountResponse Show(Account entity) => new(entity.Id, entity.Username, entity.Email, entity.Bio, entity.Image, entity.Version, entity.CreatedAt, entity.UpdatedAt);

    private static async Task<IResult> GetAsync(string accountId, HttpContext context, AccountService service)
    {
        var entity = await service.GetRequiredAsync(Native.ParseId(accountId), context.RequestAborted).ConfigureAwait(false);
        await AuditReadAsync([entity], context).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static async Task<IResult> UpdateAsync(string accountId, HttpContext context, AccountService service)
    {
        var entity = await service.GetRequiredAsync(Native.ParseId(accountId), context.RequestAborted).ConfigureAwait(false);
        context.Request.CheckIfMatch(entity);
        var patch = await JsonSerializer.DeserializeAsync<JsonElement>(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        if (patch.ValueKind != JsonValueKind.Object)
        {
            throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed")]);
        }

        // A JSON Merge Patch: an absent property is left alone, null clears an optional field. The moderator flag and the password are not part of it: a property that is not listed here is ignored.
        var cleared = new HashSet<string>();
        var change = new UpdateAccount
        {
            Username = Native.ReadText(patch, "username", cleared),
            Email = Native.ReadText(patch, "email", cleared),
            Bio = Native.ReadText(patch, "bio", cleared),
            Image = Native.ReadText(patch, "image", cleared),
            Cleared = cleared,
        };
        await service.UpdateAsync(entity, change, context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static async Task<IResult> SetModeratorAsync(string accountId, HttpContext context, AccountService service)
    {
        var id = Native.ParseId(accountId);
        var body = await JsonSerializer.DeserializeAsync<JsonElement>(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("moderator", out var flag) || flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new EolentValidationException([ValidationItem.Required("/moderator")]);
        }

        var entity = await service.SetModeratorAsync(id, flag.GetBoolean(), context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static async Task<IResult> ListAsync(HttpContext context, AccountService service, ListCursorCodec codec)
    {
        var request = Native.Parse(context.Request, Spec);
        var at = Native.Position(codec, CursorPurpose, request);
        var after = at is { } p ? new AccountPosition(p.CreatedAt, p.Id) : null;
        int? total = request.IncludeTotal ? await service.CountAsync(context.RequestAborted).ConfigureAwait(false) : null;
        var page = await service.ListAsync(request.Limit, after, context.RequestAborted).ConfigureAwait(false);
        await AuditReadAsync(page.Items, context).ConfigureAwait(false);
        var next = page.HasMore ? Native.Cursor(codec, CursorPurpose, request, page.Items[^1].CreatedAt, page.Items[^1].Id) : null;
        return Results.Json(new AccountListResponse([.. page.Items.Select(Show)], next, total));
    }

    // The e-mail address of another account has one reader, the moderator, and each read is in the audit log (the kernel does not record reads yet: auditReads is refused, so it is an action entry).
    private static async Task AuditReadAsync(IReadOnlyList<Account> accounts, HttpContext context)
    {
        if (accounts.Count == 0)
        {
            return;
        }

        var trail = context.RequestServices.GetRequiredService<IAuditTrail>();
        var unit = context.RequestServices.GetRequiredService<IUnitOfWork>();

        foreach (var account in accounts)
        {
            trail.RecordAction(Module, "Account", account.Id.ToString(), "read-email");
        }

        await unit.CommitAsync(context.RequestAborted).ConfigureAwait(false);
    }
}
