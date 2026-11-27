using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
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

/// <summary>An Account as the native API shows it (to a moderator: <c>Conduit.Accounts.Read</c>). The password hash and the moderator flag are not in it, on purpose. <c>id</c>, <c>createdAt</c> and <c>updatedAt</c> are on every persisted resource (spec/api-conventions.md section 4); <c>version</c> is the concurrency token.</summary>
public sealed record AccountResponse(Guid Id, string Username, string Email, string? Bio, string? Image, string Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>The body of the action <c>set-moderator</c>.</summary>
/// <param name="Moderator">True to promote, false to demote.</param>
public sealed record SetModerator(bool? Moderator);

/// <summary>The envelope of a list (spec/api-conventions.md section 5).</summary>
public sealed record AccountListResponse(IReadOnlyList<AccountResponse> Items, string? NextCursor, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TotalCount = null);

/// <summary>The operations of the Account. Each is declared once, with <c>EolentOperation</c>: the OpenAPI description and the manifest <c>operations</c> are generated from these declarations.</summary>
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
            .EolentOperation(Module, "conduitAccountsList", Tenancy.TenantScoped, "Account", "The Accounts of the current tenant.")
            .EolentList(Spec)
            .Produces<AccountListResponse>(StatusCodes.Status200OK);
        endpoints.MapGet("/api/v1/accounts/{accountId}", (Func<string, HttpContext, AccountService, Task<IResult>>)GetAsync)
            .RequirePermission(ConduitPermissions.AccountsRead)
            .EolentOperation(Module, "conduitAccountsGet", Tenancy.TenantScoped, "Account", "One Account of the current tenant.")
            .EmitsETag()
            .Produces<AccountResponse>(StatusCodes.Status200OK);
        endpoints.MapPatch("/api/v1/accounts/{accountId}", (Func<string, HttpContext, AccountService, Task<IResult>>)UpdateAsync)
            .RequirePermission(ConduitPermissions.AccountsUpdate)
            .EolentOperation(Module, "conduitAccountsUpdate", Tenancy.TenantScoped, "Account", "Change an Account (JSON Merge Patch): username, e-mail address, bio, image and password.")
            .Accepts<UpdateAccount>("application/merge-patch+json", "application/json")
            .RequiresIfMatch()
            .EmitsETag()
            .Produces<AccountResponse>(StatusCodes.Status200OK);

        // The only way to change the moderator flag; it is mapped nowhere under /api/*. The last moderator cannot be demoted (409 Conduit.Accounts.LastModerator).
        endpoints.MapPost("/api/v1/accounts/{accountId}/actions/set-moderator", (Func<string, HttpContext, AccountService, Task<IResult>>)SetModeratorAsync)
            .RequirePermission(ConduitPermissions.AccountsSetModerator)
            .EolentOperation(Module, "conduitAccountsSetModerator", Tenancy.TenantScoped, "Account", "Promote an account to moderator or demote it; the last moderator cannot be demoted.")
            .Accepts<SetModerator>("application/json")
            .EmitsETag()
            .Produces<AccountResponse>(StatusCodes.Status200OK);
        return endpoints;
    }

    private static AccountResponse Show(Account entity) => new(entity.Id, entity.Username, entity.Email, entity.Bio, entity.Image, entity.Version, entity.CreatedAt, entity.UpdatedAt);

    private static async Task<IResult> SetModeratorAsync(string accountId, HttpContext context, AccountService service)
    {
        var id = ParseId(accountId);
        var request = await context.Request.ReadFromJsonAsync<SetModerator>(context.RequestAborted).ConfigureAwait(false)
            ?? throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed")]);
        if (request.Moderator is not { } moderator)
        {
            throw new EolentValidationException([ValidationItem.Required("/moderator")]);
        }

        var entity = await service.SetModeratorAsync(id, moderator, context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static async Task<IResult> GetAsync(string accountId, HttpContext context, AccountService service)
    {
        var entity = await service.GetRequiredAsync(ParseId(accountId), context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static async Task<IResult> UpdateAsync(string accountId, HttpContext context, AccountService service)
    {
        var entity = await service.GetRequiredAsync(ParseId(accountId), context.RequestAborted).ConfigureAwait(false);

        // The precondition comes before the body is looked at: a stale or missing If-Match is 412 or 428 whatever the body says.
        context.Request.CheckIfMatch(entity);

        var patch = await JsonSerializer.DeserializeAsync<JsonElement>(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        if (patch.ValueKind != JsonValueKind.Object)
        {
            throw new EolentValidationException([new ValidationItem("Eolent.Validation.Malformed")]);
        }

        // JSON Merge Patch: a property that is absent is left alone, null clears an optional field, a value of the wrong type is invalid.
        var cleared = new HashSet<string>();
        var change = new UpdateAccount
        {
            Username = ReadText(patch, "username", cleared),
            Email = ReadText(patch, "email", cleared),
            Bio = ReadText(patch, "bio", cleared),
            Image = ReadText(patch, "image", cleared),
            Password = ReadText(patch, "password", cleared),
            Cleared = cleared,
        };
        await service.UpdateAsync(entity, change, context.RequestAborted).ConfigureAwait(false);
        context.Response.SetETag(entity);
        return Results.Ok(Show(entity));
    }

    private static string? ReadText(JsonElement patch, string name, HashSet<string> cleared)
    {
        if (!patch.TryGetProperty(name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            cleared.Add(name);
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new EolentValidationException([ValidationItem.Invalid("/" + name)]);
    }

    private static async Task<IResult> ListAsync(HttpContext context, AccountService service, ListCursorCodec codec)
    {
        var request = ListQueryParser.Parse(context.Request, Spec);
        var sort = request.Sort[0];
        if (request.Sort.Count > 1 || sort.Property != "createdAt" || !sort.Descending)
        {
            // Newest first only; add the sorts the entity needs here and in Spec.
            throw new EolentValidationException([ValidationItem.InvalidParameter("sort")]);
        }

        AccountPosition? after = null;
        if (request.Cursor is not null)
        {
            var position = codec.Decode(CursorPurpose, request, request.Cursor);
            if (position is null || position.Count != 2 || !Guid.TryParse(position[1], out var id)
                || !DateTimeOffset.TryParse(position[0], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var created))
            {
                throw new EolentValidationException([ValidationItem.InvalidParameter("cursor")]);
            }

            after = new AccountPosition(created, id);
        }

        int? total = request.IncludeTotal ? await service.CountAsync(context.RequestAborted).ConfigureAwait(false) : null;
        var page = await service.ListAsync(request.Limit, after, context.RequestAborted).ConfigureAwait(false);
        string? next = null;
        if (page.HasMore)
        {
            var last = page.Items[^1];
            next = codec.Encode(CursorPurpose, request, [last.CreatedAt.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture), last.Id.ToString()]);
        }

        return Results.Json(new AccountListResponse([.. page.Items.Select(Show)], next, total));
    }

    // An id that is not a UUID names nothing, like an id of another tenant: the same 404.
    private static Guid ParseId(string text) => Guid.TryParse(text, out var id) ? id : throw EolentException.NotFound();
}
