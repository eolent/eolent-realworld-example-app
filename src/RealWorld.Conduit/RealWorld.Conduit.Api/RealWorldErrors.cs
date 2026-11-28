using System;
using System.Collections.Generic;
using System.IO;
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
/// The error branch of the RealWorld surface: every error of a request under <c>/api</c> but not <c>/api/v1</c> is answered as <c>{"errors":{"field":["message"]}}</c> (validation 422, a taken name 409,
/// no token 401, 403 and 404 with the resource). It must sit before <c>UseEolentAuthenticationCheck</c> so that it sees the 401 of that check, and it buffers the response so that it also sees the empty
/// 401, 403, 404 and 405 of the framework and any problem details written further in. <c>/api/v1</c> keeps <c>application/problem+json</c>.
/// </summary>
public static partial class RealWorldErrors
{
    /// <summary>Whether a path belongs to the RealWorld surface: <c>/api</c> or below, except <c>/api/v1</c>.</summary>
    public static bool IsSurface(PathString path)
        => path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) && !path.StartsWithSegments("/api/v1", StringComparison.OrdinalIgnoreCase);

    /// <summary>Adds the branch. Call it after <c>UseEolentProblemDetails</c> and before <c>UseRouting</c> and <c>UseEolentAuthenticationCheck</c>.</summary>
    public static IApplicationBuilder UseRealWorldErrors(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseWhen(static context => IsSurface(context.Request.Path), static branch => branch.Use(HandleAsync));
    }

    private static async Task HandleAsync(HttpContext context, RequestDelegate next)
    {
        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await next(context).ConfigureAwait(false);
        }
        catch (Exception exception) when (!context.RequestAborted.IsCancellationRequested)
        {
            context.Response.Body = original;
            await WriteAsync(context, FromException(context, exception)).ConfigureAwait(false);
            return;
        }
        finally
        {
            context.Response.Body = original;
        }

        if (context.Response.StatusCode >= 400 && !IsSurfaceBody(context))
        {
            buffer.Position = 0;
            await WriteAsync(context, FromResponse(context, buffer)).ConfigureAwait(false);
            return;
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(original, context.RequestAborted).ConfigureAwait(false);
    }

    private static bool IsSurfaceBody(HttpContext context) => context.Items.ContainsKey(typeof(RealWorldErrors));

    private static (int Status, Dictionary<string, string[]> Errors) FromException(HttpContext context, Exception exception)
    {
        switch (exception)
        {
            case SurfaceException surface:
                return (surface.Status, One(surface.Field, surface.Text));
            case EolentValidationException validation:
                return (StatusCodes.Status422UnprocessableEntity, Validation(validation.Items));
            case EolentException { Code: ConduitErrors.TakenCode } taken:
                return (StatusCodes.Status409Conflict, One(taken.Arguments.TryGetValue("field", out var field) ? field?.ToString() ?? "username" : "username", "has already been taken"));
            case EolentException { Code: ConduitErrors.InvalidCredentialsCode }:
                return (StatusCodes.Status401Unauthorized, One("credentials", "invalid"));
            case EolentException eolent:
                if (eolent is EolentUnavailableException)
                {
                    context.Response.Headers.RetryAfter = "1";
                }

                return ByStatus(context, eolent.Status, eolent.Code);
            case BadHttpRequestException bad:
                return (bad.StatusCode is >= 400 and < 500 and not 413 ? StatusCodes.Status422UnprocessableEntity : bad.StatusCode, One("body", "is invalid"));
            case JsonException:
                return (StatusCodes.Status422UnprocessableEntity, One("body", "is invalid"));
            default:
                var logger = context.RequestServices.GetService(typeof(ILoggerFactory)) is ILoggerFactory factory ? factory.CreateLogger(typeof(RealWorldErrors)) : null;
                if (logger is not null)
                {
                    LogUnexpected(logger, exception, context.TraceIdentifier);
                }

                return (StatusCodes.Status500InternalServerError, One("server", "internal error"));
        }
    }

    private static (int Status, Dictionary<string, string[]> Errors) FromResponse(HttpContext context, MemoryStream body)
    {
        string? code = null;
        var items = new List<(string Field, string Text)>();
        if (body.Length > 0 && (context.Response.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            try
            {
                using var problem = JsonDocument.Parse(body);
                if (problem.RootElement.ValueKind == JsonValueKind.Object)
                {
                    code = problem.RootElement.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                    if (problem.RootElement.TryGetProperty("errors", out var list) && list.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in list.EnumerateArray())
                        {
                            var pointer = item.TryGetProperty("pointer", out var p) ? p.GetString() : item.TryGetProperty("parameter", out var q) ? q.GetString() : null;
                            var itemCode = item.TryGetProperty("code", out var ic) ? ic.GetString() : null;
                            items.Add((Field(pointer), Message(itemCode)));
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Not a problem document: the status alone decides.
            }
        }

        var status = context.Response.StatusCode;
        if (code == "Eolent.Validation" || items.Count > 0)
        {
            return (StatusCodes.Status422UnprocessableEntity, items.Count == 0 ? One("body", "is invalid") : items.GroupBy(static i => i.Field).ToDictionary(static g => g.Key, static g => g.Select(static i => i.Text).Distinct().ToArray()));
        }

        return ByStatus(context, status, code);
    }

    private static (int Status, Dictionary<string, string[]> Errors) ByStatus(HttpContext context, int status, string? code) => status switch
    {
        StatusCodes.Status401Unauthorized => (status, One("token", context.Request.Headers.Authorization.Count == 0 ? "is missing" : "is invalid")),
        StatusCodes.Status403Forbidden => (status, One(Resource(context), "forbidden")),
        StatusCodes.Status404NotFound => (status, One(Resource(context), "not found")),
        StatusCodes.Status405MethodNotAllowed => (status, One("method", "is not allowed")),
        StatusCodes.Status409Conflict => (status, One(Resource(context), "has changed, try again")),
        StatusCodes.Status412PreconditionFailed => (StatusCodes.Status409Conflict, One(Resource(context), "has changed, try again")),
        StatusCodes.Status413PayloadTooLarge => (status, One("body", "is too large")),
        StatusCodes.Status415UnsupportedMediaType => (StatusCodes.Status422UnprocessableEntity, One("body", "is invalid")),
        StatusCodes.Status503ServiceUnavailable => (status, One("server", "is busy, try again")),
        >= 400 and < 500 => (StatusCodes.Status422UnprocessableEntity, One(code == "Eolent.TenantRequired" ? "tenant" : "body", "is invalid")),
        _ => (StatusCodes.Status500InternalServerError, One("server", "internal error")),
    };

    private static Dictionary<string, string[]> Validation(IReadOnlyList<ValidationItem> items)
        => items.GroupBy(static i => Field(i.BodyPath ?? i.Parameter)).ToDictionary(static g => g.Key, static g => g.Select(static i => Message(i.Code)).Distinct().ToArray());

    private static string Field(string? pointer)
    {
        var name = (pointer ?? string.Empty).TrimStart('/').Split('/')[0];
        return name.Length == 0 ? "body" : name;
    }

    private static string Message(string? code) => code switch
    {
        "Eolent.Validation.Required" => "can't be blank",
        _ when code is not null && code.EndsWith(".NotEmpty", StringComparison.Ordinal) => "can't be blank",
        _ => "is invalid",
    };

    private static string Resource(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<SurfaceResourceAttribute>() is { } declared)
        {
            return declared.Name;
        }

        var segments = context.Request.Path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
        return segments.Length switch
        {
            >= 4 when segments[1] == "articles" && segments[3] == "comments" => "comment",
            >= 2 => segments[1] switch
            {
                "articles" => "article",
                "profiles" => "profile",
                "user" or "users" => "user",
                "tags" => "tag",
                _ => "resource",
            },
            _ => "resource",
        };
    }

    private static Dictionary<string, string[]> One(string field, string text) => new(StringComparer.Ordinal) { [field] = [text] };

    private static async Task WriteAsync(HttpContext context, (int Status, Dictionary<string, string[]> Errors) error)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        var allow = context.Response.Headers.Allow;
        var retry = context.Response.Headers.RetryAfter;
        var authenticate = context.Response.Headers.WWWAuthenticate;
        context.Response.Clear();
        if (error.Status == StatusCodes.Status405MethodNotAllowed && allow.Count > 0)
        {
            context.Response.Headers.Allow = allow;
        }

        if (error.Status == StatusCodes.Status503ServiceUnavailable)
        {
            context.Response.Headers.RetryAfter = retry.Count > 0 ? retry : "1";
        }

        if (error.Status == StatusCodes.Status401Unauthorized)
        {
            context.Response.Headers.WWWAuthenticate = authenticate.Count > 0 ? authenticate : "Token";
        }

        context.Items[typeof(RealWorldErrors)] = true;
        context.Response.StatusCode = error.Status;
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsJsonAsync(new { errors = error.Errors }, context.RequestAborted).ConfigureAwait(false);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "An unexpected error on the RealWorld surface (trace {TraceIdentifier}).")]
    private static partial void LogUnexpected(ILogger logger, Exception exception, string traceIdentifier);
}
