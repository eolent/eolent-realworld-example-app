using System;
using System.Collections.Generic;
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
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Api;

/// <summary>The user of the RealWorld API: the caller's own account with its token. The e-mail address is shown to the account itself only.</summary>
/// <param name="Email">The e-mail address.</param>
/// <param name="Token">A new access token.</param>
/// <param name="Username">The username.</param>
/// <param name="Bio">The bio, or null.</param>
/// <param name="Image">The image address, or null.</param>
public sealed record RealWorldUser(string Email, string Token, string Username, string? Bio, string? Image);

/// <summary>The envelope <c>{"user": ...}</c> of the RealWorld API.</summary>
/// <param name="User">The user.</param>
public sealed record RealWorldUserEnvelope(RealWorldUser User);

/// <summary>
/// The RealWorld surface of accounts (<c>/api/users</c>, <c>/api/users/login</c>, <c>/api/user</c>): plain minimal-API endpoints over the same <see cref="AccountService"/> as the native API, outside the
/// <c>EolentOperation</c> pipeline (no manifest entry, no OpenAPI path) but inside the security pipeline: the endpoints that need a caller say so with <c>RequireAuthenticatedCaller</c>, the public ones declare nothing.
/// </summary>
public static class RealWorldUserEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Maps the endpoints. The host maps them next to <c>MapEolentConduit</c> and adds the error branch with <c>UseConduitRealWorldErrors</c>.</summary>
    public static IEndpointRouteBuilder MapConduitRealWorldUsers(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/users", (Func<HttpContext, AccountService, IAccessTokenIssuer, Task<IResult>>)RegisterAsync);
        endpoints.MapPost("/api/users/login", (Func<HttpContext, AccountService, IAccessTokenIssuer, Task<IResult>>)LoginAsync);
        endpoints.MapGet("/api/user", (Func<HttpContext, AccountService, IAccessTokenIssuer, Task<IResult>>)CurrentAsync)
            .RequireAuthenticatedCaller();
        endpoints.MapPut("/api/user", (Func<HttpContext, IServiceScopeFactory, IAccessTokenIssuer, Task<IResult>>)UpdateAsync)
            .RequireAuthenticatedCaller();
        return endpoints;
    }

    private static async Task<IResult> RegisterAsync(HttpContext context, AccountService service, IAccessTokenIssuer tokens)
    {
        var user = await ReadUserAsync(context).ConfigureAwait(false);
        var request = new Registration(Text(user, "username"), Text(user, "email"), Text(user, "password"));
        var account = await service.RegisterAsync(request, context.RequestAborted).ConfigureAwait(false);
        return Results.Json(Show(account, tokens), Json, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> LoginAsync(HttpContext context, AccountService service, IAccessTokenIssuer tokens)
    {
        var user = await ReadUserAsync(context).ConfigureAwait(false);
        var account = await service.AuthenticateAsync(new Credentials(Text(user, "email"), Text(user, "password")), context.RequestAborted).ConfigureAwait(false);
        return account is null
            ? Results.Json(new Dictionary<string, Dictionary<string, string[]>> { ["errors"] = new() { ["credentials"] = ["invalid"] } }, Json, statusCode: StatusCodes.Status401Unauthorized)
            : Results.Json(Show(account, tokens), Json);
    }

    private static async Task<IResult> CurrentAsync(HttpContext context, AccountService service, IAccessTokenIssuer tokens)
    {
        var account = await service.GetOwnAsync(context.RequestAborted).ConfigureAwait(false);
        return Results.Json(Show(account, tokens), Json);
    }

    // PUT carries no version: a lost race is repeated in a new scope (ConflictRetry) instead of failing; when the attempts are used up the error branch answers 503 {"errors":{"server":[...]}} with Retry-After.
    private static async Task<IResult> UpdateAsync(HttpContext context, IServiceScopeFactory scopes, IAccessTokenIssuer tokens)
    {
        var user = await ReadUserAsync(context).ConfigureAwait(false);
        var cleared = new HashSet<string>(StringComparer.Ordinal);
        var change = new UpdateAccount
        {
            Username = Text(user, "username", cleared),
            Email = Text(user, "email", cleared),
            Bio = Text(user, "bio", cleared),
            Image = Text(user, "image", cleared),
            Password = Text(user, "password", cleared),
            Cleared = cleared,
        };
        var account = await ConflictRetry.RunAsync(
            scopes,
            async (provider, token) =>
            {
                var service = provider.GetRequiredService<AccountService>();
                var entity = await service.GetOwnAsync(token).ConfigureAwait(false);
                await service.UpdateAsync(entity, change, token).ConfigureAwait(false);
                return entity;
            },
            new ConflictRetryOptions(),
            context.RequestAborted).ConfigureAwait(false);
        return Results.Json(Show(account, tokens), Json);
    }

    private static RealWorldUserEnvelope Show(Account account, IAccessTokenIssuer tokens)
        => new(new RealWorldUser(account.Email, tokens.Issue(account), account.Username, account.Bio, account.Image));

    // The body is {"user": {...}}; anything else is a validation error of the field user.
    private static async Task<JsonElement> ReadUserAsync(HttpContext context)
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

        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("user", out var user) || user.ValueKind == JsonValueKind.Null)
        {
            throw new EolentValidationException([ValidationItem.Required("/user")]);
        }

        return user.ValueKind == JsonValueKind.Object ? user : throw new EolentValidationException([ValidationItem.Invalid("/user")]);
    }

    // A text property: absent is null, null is null (and recorded in cleared, for a change), a string is its value, anything else is invalid.
    private static string? Text(JsonElement user, string name, HashSet<string>? cleared = null)
    {
        if (!user.TryGetProperty(name, out var value))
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
}
