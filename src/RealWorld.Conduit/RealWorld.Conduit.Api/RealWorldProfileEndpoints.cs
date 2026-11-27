using System;
using System.Text.Json;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RealWorld.Conduit.Application;

namespace RealWorld.Conduit.Api;

/// <summary>A profile of the RealWorld API: username, bio, image and whether the caller follows it. No e-mail address.</summary>
/// <param name="Username">The username.</param>
/// <param name="Bio">The bio, or null.</param>
/// <param name="Image">The image address, or null.</param>
/// <param name="Following">Whether the caller follows the account (false for an anonymous caller).</param>
public sealed record RealWorldProfile(string Username, string? Bio, string? Image, bool Following)
{
    /// <summary>The surface's view of a profile of the use cases.</summary>
    public static RealWorldProfile Of(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new(profile.Username, profile.Bio, profile.Image, profile.Following);
    }
}

/// <summary>The envelope <c>{"profile": ...}</c> of the RealWorld API.</summary>
/// <param name="Profile">The profile.</param>
public sealed record RealWorldProfileEnvelope(RealWorldProfile Profile);

/// <summary>
/// The RealWorld surface of profiles (<c>/api/profiles/{username}</c> and its <c>/follow</c>) over <see cref="ProfileService"/>. The read is public on purpose (it declares nothing, and a token, when sent, decides
/// <c>following</c>); following and unfollowing declare <c>RequireAuthenticatedCaller</c>, so the kernel's authentication check answers 401 before the handler runs.
/// </summary>
public static class RealWorldProfileEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Maps the endpoints.</summary>
    public static IEndpointRouteBuilder MapConduitRealWorldProfiles(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet("/api/profiles/{username}", (Func<HttpContext, string, ProfileService, Task<IResult>>)GetAsync);
        endpoints.MapPost("/api/profiles/{username}/follow", (Func<HttpContext, string, IServiceScopeFactory, Task<IResult>>)FollowAsync)
            .RequireAuthenticatedCaller();
        endpoints.MapDelete("/api/profiles/{username}/follow", (Func<HttpContext, string, IServiceScopeFactory, Task<IResult>>)UnfollowAsync)
            .RequireAuthenticatedCaller();
        return endpoints;
    }

    private static async Task<IResult> GetAsync(HttpContext context, string username, ProfileService service)
        => Show(await service.GetAsync(username, context.RequestAborted).ConfigureAwait(false));

    // Follow and unfollow run through ConflictRetry like PUT /api/user: a concurrent unfollow of the same pair is a lost race that the next attempt resolves (nothing left to delete).
    private static async Task<IResult> FollowAsync(HttpContext context, string username, IServiceScopeFactory scopes)
        => Show(await ConflictRetry.RunAsync(scopes, (provider, token) => provider.GetRequiredService<ProfileService>().FollowAsync(username, token), new ConflictRetryOptions(), context.RequestAborted).ConfigureAwait(false));

    private static async Task<IResult> UnfollowAsync(HttpContext context, string username, IServiceScopeFactory scopes)
        => Show(await ConflictRetry.RunAsync(scopes, (provider, token) => provider.GetRequiredService<ProfileService>().UnfollowAsync(username, token), new ConflictRetryOptions(), context.RequestAborted).ConfigureAwait(false));

    private static IResult Show(Profile profile) => Results.Json(new RealWorldProfileEnvelope(RealWorldProfile.Of(profile)), Json);
}
