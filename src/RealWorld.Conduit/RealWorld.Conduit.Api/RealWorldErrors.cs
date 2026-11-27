using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Eolent.Kernel.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using RealWorld.Conduit.Application;

namespace RealWorld.Conduit.Api;

/// <summary>
/// The error format of the RealWorld surface: every error under <c>/api/</c> but not <c>/api/v1/</c> is an object with the one key <c>errors</c>, field to messages. The native API keeps
/// <c>application/problem+json</c>. Validation is 422 (<c>can't be blank</c>, <c>is invalid</c>), a taken username or address 409 (<c>has already been taken</c>), no caller 401 (<c>token: is missing</c>),
/// 403 and 404 name the resource (<c>forbidden</c>, <c>not found</c>).
/// </summary>
public static class RealWorldErrors
{
    private const string ResourceKey = "RealWorld.Conduit.Resource";

    /// <summary>
    /// Adds the branch for the surface. Call it after <c>UseEolentProblemDetails</c> and <c>UseRouting</c> and <b>before</b> <c>UseEolentAuthenticationCheck</c>: it must see the 401 that the authentication
    /// check throws and the empty 401, 403, 404 and 405 of the framework, and answer them before the problem-details middleware would.
    /// </summary>
    public static IApplicationBuilder UseConduitRealWorldErrors(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseWhen(IsSurface, static branch => branch.UseMiddleware<RealWorldErrorMiddleware>());
    }

    /// <summary>
    /// Names the resource that a 403, 404 or 409 of this request is about, where the path alone cannot tell: <c>/api/articles/{slug}/comments/{id}</c> is about the article until the slug is found and about the
    /// comment afterwards. Without it the resource comes from the path (<see cref="ResourceOf(PathString)"/>).
    /// </summary>
    public static void SetResource(HttpContext context, string resource)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrEmpty(resource);
        context.Items[ResourceKey] = resource;
    }

    /// <summary>The resource of a request: the one <see cref="SetResource"/> named, or the one its path names (<see cref="ResourceOf(PathString)"/>).</summary>
    public static string ResourceOf(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.TryGetValue(ResourceKey, out var named) && named is string resource ? resource : ResourceOf(context.Request.Path);
    }

    /// <summary>Whether the request is one of the surface: under <c>/api</c>, not under <c>/api/v1</c>.</summary>
    public static bool IsSurface(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) && !context.Request.Path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The status and the <c>errors</c> object of an exception of the application.</summary>
    public static (int Status, Dictionary<string, string[]> Errors) Map(EolentException exception, PathString path) => Map(exception, ResourceOf(path));

    /// <summary>The status and the <c>errors</c> object of an exception of the application about <paramref name="resource"/>.</summary>
    public static (int Status, Dictionary<string, string[]> Errors) Map(EolentException exception, string resource)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is EolentValidationException validation)
        {
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var item in validation.Items)
            {
                var field = FieldOf(item);
                var message = item.Code.EndsWith(".Required", StringComparison.Ordinal) ? "can't be blank" : "is invalid";
                errors[field] = errors.TryGetValue(field, out var earlier) ? [.. earlier, message] : [message];
            }

            return (StatusCodes.Status422UnprocessableEntity, errors.Count == 0 ? One("body", "is invalid") : errors);
        }

        return exception.Code switch
        {
            AccountService.UsernameTaken => (StatusCodes.Status409Conflict, One("username", "has already been taken")),
            AccountService.EmailTaken => (StatusCodes.Status409Conflict, One("email", "has already been taken")),
            _ => ForStatus(exception.Status, resource),
        };
    }

    /// <summary>The <c>errors</c> object of a status that carries no more than the status.</summary>
    public static (int Status, Dictionary<string, string[]> Errors) ForStatus(int status, PathString path) => ForStatus(status, ResourceOf(path));

    /// <summary>The <c>errors</c> object of a status about <paramref name="resource"/>.</summary>
    public static (int Status, Dictionary<string, string[]> Errors) ForStatus(int status, string resource) => status switch
    {
        StatusCodes.Status401Unauthorized => (status, One("token", "is missing")),
        StatusCodes.Status403Forbidden => (status, One(resource, "forbidden")),
        StatusCodes.Status404NotFound => (status, One(resource, "not found")),
        StatusCodes.Status405MethodNotAllowed => (status, One("method", "is not allowed")),
        StatusCodes.Status409Conflict or StatusCodes.Status412PreconditionFailed => (StatusCodes.Status409Conflict, One(resource, "was changed by another request")),
        StatusCodes.Status503ServiceUnavailable => (status, One("server", "is busy, try again")),
        >= 500 => (status, One("server", "could not handle the request")),
        _ => (status, One("request", "is invalid")),
    };

    /// <summary>The resource a path names, singular: <c>/api/articles/x/comments</c> is a comment, <c>/api/profiles/x</c> a profile, <c>/api/user</c> a user.</summary>
    public static string ResourceOf(PathString path)
    {
        var segments = (path.Value ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1).Where(static s => s is "users" or "user" or "profiles" or "articles" or "comments" or "tags" or "favorite" or "follow").ToList();
        return segments.Count == 0 ? "resource" : segments[^1] switch
        {
            "users" or "user" => "user",
            "profiles" or "follow" => "profile",
            "articles" or "favorite" => "article",
            "comments" => "comment",
            "tags" => "tag",
            var other => other,
        };
    }

    private static Dictionary<string, string[]> One(string field, string message) => new(StringComparer.Ordinal) { [field] = [message] };

    // /user/email and /email are both the field email: the surface wraps its bodies in {"user": ...}, and the rules name the field itself.
    private static string FieldOf(ValidationItem item)
    {
        if (item.BodyPath is { Length: > 1 } pointer)
        {
            var last = pointer.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            if (!string.IsNullOrEmpty(last))
            {
                return last;
            }
        }

        return string.IsNullOrEmpty(item.Parameter) ? "body" : item.Parameter;
    }
}

/// <summary>The middleware of the branch of <see cref="RealWorldErrors.UseConduitRealWorldErrors"/>.</summary>
internal sealed partial class RealWorldErrorMiddleware
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly RequestDelegate _next;
    private readonly ILogger<RealWorldErrorMiddleware> _logger;

    public RealWorldErrorMiddleware(RequestDelegate next, ILogger<RealWorldErrorMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        catch (EolentException exception) when (!context.Response.HasStarted)
        {
            var (status, errors) = RealWorldErrors.Map(exception, RealWorldErrors.ResourceOf(context));
            if (status >= 500)
            {
                LogFailure(_logger, exception.Code, exception);
            }

            await WriteAsync(context, status, errors, exception.Status == StatusCodes.Status503ServiceUnavailable).ConfigureAwait(false);
            return;
        }
        catch (Exception exception) when (!context.Response.HasStarted && IsUnreadableBody(exception))
        {
            await WriteAsync(context, StatusCodes.Status422UnprocessableEntity, new Dictionary<string, string[]> { ["body"] = ["is invalid"] }, false).ConfigureAwait(false);
            return;
        }
#pragma warning disable CA1031 // Every error of the surface is answered in its format; the exception goes to the log.
        catch (Exception exception) when (!context.Response.HasStarted && exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogFailure(_logger, "Internal", exception);
            var (status, errors) = RealWorldErrors.ForStatus(StatusCodes.Status500InternalServerError, RealWorldErrors.ResourceOf(context));
            await WriteAsync(context, status, errors, false).ConfigureAwait(false);
            return;
        }

        // The framework's own empty answers: no endpoint (404), another method (405), and a 401 or 403 that nothing wrote a body for.
        var response = context.Response;
        if (!response.HasStarted && response.StatusCode >= 400 && response.ContentLength is null && string.IsNullOrEmpty(response.ContentType))
        {
            var (status, errors) = RealWorldErrors.ForStatus(response.StatusCode, RealWorldErrors.ResourceOf(context));
            await WriteAsync(context, status, errors, false).ConfigureAwait(false);
        }
    }

    private static bool IsUnreadableBody(Exception exception) => exception is JsonException or BadHttpRequestException || exception.InnerException is JsonException;

    private static async Task WriteAsync(HttpContext context, int status, Dictionary<string, string[]> errors, bool retryAfter)
    {
        var response = context.Response;
        response.Clear();
        response.StatusCode = status;
        response.Headers.CacheControl = "no-store";
        if (retryAfter)
        {
            response.Headers.RetryAfter = "2";
        }

        await response.WriteAsJsonAsync(new ErrorBody(errors), Json, "application/json; charset=utf-8", context.RequestAborted).ConfigureAwait(false);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "A request of the RealWorld API failed ({Code}).")]
    private static partial void LogFailure(ILogger logger, string code, Exception exception);

    private sealed record ErrorBody(Dictionary<string, string[]> Errors);
}
