using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Eolent.Kernel.AspNetCore;
using Eolent.Kernel.Errors;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using RealWorld.Conduit.Application;
using RealWorld.Conduit.Domain;

namespace RealWorld.Conduit.Api;

/// <summary>Names the resource of a RealWorld endpoint, for its 403 and 404 bodies (<c>{"errors":{"article":["not found"]}}</c>).</summary>
/// <param name="name">The resource name.</param>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class SurfaceResourceAttribute(string name) : Attribute
{
    /// <summary>The resource name.</summary>
    public string Name { get; } = name;
}

/// <summary>An error of the RealWorld surface with its field and message, answered as <c>{"errors":{"field":["message"]}}</c> by the error branch.</summary>
public sealed class SurfaceException : Exception
{
    /// <summary>Creates the error.</summary>
    public SurfaceException(int status, string field, string text)
        : base($"{status} {field} {text}")
    {
        Status = status;
        Field = field;
        Text = text;
    }

    /// <summary>Creates an unexpected error.</summary>
    public SurfaceException()
        : this(500, "server", "internal error")
    {
    }

    /// <summary>Creates an unexpected error.</summary>
    public SurfaceException(string message)
        : this(500, "server", message)
    {
    }

    /// <summary>Creates an unexpected error.</summary>
    public SurfaceException(string message, Exception innerException)
        : base(message, innerException)
    {
        Status = 500;
        Field = "server";
        Text = "internal error";
    }

    /// <summary>The HTTP status.</summary>
    public int Status { get; }

    /// <summary>The field or resource the message is about.</summary>
    public string Field { get; }

    /// <summary>The message.</summary>
    public string Text { get; }

    /// <summary>404 for the resource.</summary>
    public static SurfaceException NotFound(string resource) => new(404, resource, "not found");

    /// <summary>422 for a body that is not the expected JSON.</summary>
    public static SurfaceException BadBody() => new(422, "body", "is invalid");
}

/// <summary>
/// The RealWorld ("Conduit") surface under <c>/api</c>: plain minimal-API endpoints over the same application services as the native API, so each rule exists once. They are not Eolent operations
/// (not in the manifest or the OpenAPI description), but they go through the same security pipeline: an endpoint that needs a caller says so with <c>RequireAuthenticatedCaller()</c> or
/// <c>RequirePermission(...)</c>; a public read declares neither on purpose. The tenant is the fixed one.
/// </summary>
public static class RealWorldEndpoints
{
    private const int DefaultLimit = 20;
    private const int MaxLimit = 100;

    /// <summary>Maps the RealWorld surface.</summary>
    public static IEndpointRouteBuilder MapRealWorld(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var users = endpoints.MapGroup("/api").WithMetadata(new SurfaceResourceAttribute("user"));
        users.MapPost("/users", RegisterAsync);
        users.MapPost("/users/login", LoginAsync);
        users.MapGet("/user", CurrentAsync).RequireAuthenticatedCaller();
        users.MapPut("/user", UpdateUserAsync).RequireAuthenticatedCaller();

        var profiles = endpoints.MapGroup("/api/profiles").WithMetadata(new SurfaceResourceAttribute("profile"));
        profiles.MapGet("/{username}", ProfileAsync);
        profiles.MapPost("/{username}/follow", FollowAsync).RequireAuthenticatedCaller();
        profiles.MapDelete("/{username}/follow", UnfollowAsync).RequireAuthenticatedCaller();

        var articles = endpoints.MapGroup("/api/articles").WithMetadata(new SurfaceResourceAttribute("article"));
        articles.MapGet(string.Empty, ListArticlesAsync);
        articles.MapGet("/feed", FeedAsync).RequirePermission(ConduitPermissions.ArticlesRead);
        articles.MapGet("/{slug}", GetArticleAsync);
        articles.MapPost(string.Empty, CreateArticleAsync).RequirePermission(ConduitPermissions.ArticlesCreate);
        articles.MapPut("/{slug}", UpdateArticleAsync).RequirePermission(ConduitPermissions.ArticlesUpdate);
        articles.MapDelete("/{slug}", DeleteArticleAsync).RequirePermission(ConduitPermissions.ArticlesDelete);
        articles.MapPost("/{slug}/favorite", FavoriteAsync).RequireAuthenticatedCaller();
        articles.MapDelete("/{slug}/favorite", UnfavoriteAsync).RequireAuthenticatedCaller();

        var comments = endpoints.MapGroup("/api/articles/{slug}/comments").WithMetadata(new SurfaceResourceAttribute("comment"));
        comments.MapGet(string.Empty, ListCommentsAsync);
        comments.MapPost(string.Empty, CreateCommentAsync).RequirePermission(ConduitPermissions.CommentsCreate);
        comments.MapDelete("/{id}", DeleteCommentAsync).RequirePermission(ConduitPermissions.CommentsDelete);

        endpoints.MapGet("/api/tags", TagsAsync).WithMetadata(new SurfaceResourceAttribute("tag"));
        return endpoints;
    }

    // ---- users

    private static async Task<IResult> RegisterAsync(HttpContext context, AccountService accounts, IAccessTokens tokens)
    {
        var user = await ReadAsync(context, "user").ConfigureAwait(false);
        var account = await accounts.RegisterAsync(new RegisterAccount(Text(user, "username"), Text(user, "email"), Text(user, "password")), context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new { user = User(account, tokens) }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> LoginAsync(HttpContext context, AccountService accounts, IAccessTokens tokens)
    {
        var user = await ReadAsync(context, "user").ConfigureAwait(false);
        var account = await accounts.SignInAsync(new SignIn(Text(user, "email"), Text(user, "password")), context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new { user = User(account, tokens) });
    }

    private static async Task<IResult> CurrentAsync(HttpContext context, AccountService accounts, IAccessTokens tokens)
    {
        var account = await accounts.GetCurrentAsync(context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new { user = User(account, tokens) });
    }

    private static async Task<IResult> UpdateUserAsync(HttpContext context, AccountService accounts, IAccessTokens tokens)
    {
        var user = await ReadAsync(context, "user").ConfigureAwait(false);

        // username, email, bio, image and password only: anything else (isModerator included) is ignored.
        var cleared = new HashSet<string>();
        var change = new UpdateAccount
        {
            Username = Patch(user, "username", cleared),
            Email = Patch(user, "email", cleared),
            Bio = Patch(user, "bio", cleared),
            Image = Patch(user, "image", cleared),
            Password = Patch(user, "password", cleared),
            Cleared = cleared,
        };
        var account = await accounts.UpdateCurrentAsync(change, context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new { user = User(account, tokens) });
    }

    // ---- profiles

    private static async Task<IResult> ProfileAsync(string username, HttpContext context, AccountService accounts)
        => Results.Json(new { profile = Profile(await accounts.GetProfileAsync(username, context.RequestAborted).ConfigureAwait(false)) });

    private static async Task<IResult> FollowAsync(string username, HttpContext context, AccountService accounts)
        => Results.Json(new { profile = Profile(await accounts.FollowAsync(username, context.RequestAborted).ConfigureAwait(false)) });

    private static async Task<IResult> UnfollowAsync(string username, HttpContext context, AccountService accounts)
        => Results.Json(new { profile = Profile(await accounts.UnfollowAsync(username, context.RequestAborted).ConfigureAwait(false)) });

    // ---- articles

    private static async Task<IResult> ListArticlesAsync(HttpContext context, IConduitReader reader, CurrentAccount caller)
    {
        var (offset, limit) = Paging(context.Request);
        var q = context.Request.Query;
        var page = await reader.ListArticlesAsync(new ArticleQuery(Query(q["tag"]), Query(q["author"]), Query(q["favorited"]), offset, limit), caller.Id, context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new { articles = page.Items.Select(ListItem).ToList(), articlesCount = page.Total });
    }

    private static async Task<IResult> FeedAsync(HttpContext context, IConduitReader reader, CurrentAccount caller)
    {
        var (offset, limit) = Paging(context.Request);
        var page = await reader.FeedAsync(caller.RequireId(), offset, limit, context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new { articles = page.Items.Select(ListItem).ToList(), articlesCount = page.Total });
    }

    private static async Task<IResult> GetArticleAsync(string slug, HttpContext context, ArticleService articles, IConduitReader reader, CurrentAccount caller)
    {
        var entity = await FindArticleAsync(articles, slug, context).ConfigureAwait(false);
        return await ArticleResultAsync(reader, entity.Id, caller, context).ConfigureAwait(false);
    }

    private static async Task<IResult> CreateArticleAsync(HttpContext context, ArticleService articles, IConduitReader reader, CurrentAccount caller)
    {
        var body = await ReadAsync(context, "article").ConfigureAwait(false);
        var request = new CreateArticle(Text(body, "title") ?? string.Empty, Text(body, "description") ?? string.Empty, Text(body, "body") ?? string.Empty, Tags(body, allowNull: true));
        var entity = await articles.CreateAsync(request, context.RequestAborted).ConfigureAwait(false);
        return await ArticleResultAsync(reader, entity.Id, caller, context, StatusCodes.Status201Created).ConfigureAwait(false);
    }

    private static async Task<IResult> UpdateArticleAsync(string slug, HttpContext context, ArticleService articles, IConduitReader reader, CurrentAccount caller)
    {
        var body = await ReadAsync(context, "article").ConfigureAwait(false);
        var cleared = new HashSet<string>();
        if (body.TryGetProperty("tagList", out var tags) && tags.ValueKind == JsonValueKind.Null)
        {
            cleared.Add("tagList");
        }

        var change = new UpdateArticle
        {
            Title = Patch(body, "title", cleared),
            Description = Patch(body, "description", cleared),
            Body = Patch(body, "body", cleared),
            TagList = Tags(body, allowNull: true),
            Cleared = cleared,
        };

        // No If-Match on this surface: the use case runs through ConflictRetry, so a lost race is run again instead of failing.
        await FindArticleAsync(articles, slug, context).ConfigureAwait(false);
        var entity = await articles.UpdateAsync((s, ct) => s.GetBySlugAsync(slug, ct), null, change, context.RequestAborted).ConfigureAwait(false);
        return await ArticleResultAsync(reader, entity.Id, caller, context).ConfigureAwait(false);
    }

    private static async Task<IResult> DeleteArticleAsync(string slug, HttpContext context, ArticleService articles)
    {
        var entity = await FindArticleAsync(articles, slug, context).ConfigureAwait(false);
        await articles.DeleteAsync(entity, moderation: false, context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> FavoriteAsync(string slug, HttpContext context, ArticleService articles, IConduitReader reader, CurrentAccount caller)
    {
        var entity = await FindArticleAsync(articles, slug, context).ConfigureAwait(false);
        await articles.FavoriteAsync(entity, context.RequestAborted).ConfigureAwait(false);
        return await ArticleResultAsync(reader, entity.Id, caller, context).ConfigureAwait(false);
    }

    private static async Task<IResult> UnfavoriteAsync(string slug, HttpContext context, ArticleService articles, IConduitReader reader, CurrentAccount caller)
    {
        var entity = await FindArticleAsync(articles, slug, context).ConfigureAwait(false);
        await articles.UnfavoriteAsync(entity, context.RequestAborted).ConfigureAwait(false);
        return await ArticleResultAsync(reader, entity.Id, caller, context).ConfigureAwait(false);
    }

    // ---- comments

    private static async Task<IResult> ListCommentsAsync(string slug, HttpContext context, ArticleService articles, IConduitReader reader, CurrentAccount caller)
    {
        var article = await FindArticleAsync(articles, slug, context).ConfigureAwait(false);
        var views = await reader.ListCommentsAsync(article.Id, caller.Id, context.RequestAborted).ConfigureAwait(false);
        return Results.Json(new { comments = views.Select(Comment).ToList() });
    }

    private static async Task<IResult> CreateCommentAsync(string slug, HttpContext context, ArticleService articles, CommentService comments, IConduitReader reader, CurrentAccount caller)
    {
        var body = await ReadAsync(context, "comment").ConfigureAwait(false);
        var article = await FindArticleAsync(articles, slug, context).ConfigureAwait(false);
        var entity = await comments.CreateAsync(new CreateComment(article.Id, Text(body, "body") ?? string.Empty), context.RequestAborted).ConfigureAwait(false);
        var view = await reader.GetCommentAsync(entity.Id, caller.Id, context.RequestAborted).ConfigureAwait(false) ?? throw SurfaceException.NotFound("comment");
        return Results.Json(new { comment = Comment(view) }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> DeleteCommentAsync(string slug, string id, HttpContext context, ArticleService articles, CommentService comments)
    {
        var article = await FindArticleAsync(articles, slug, context).ConfigureAwait(false);
        var entity = long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? await comments.FindAsync(article.Id, number, context.RequestAborted).ConfigureAwait(false)
            : null;
        if (entity is null)
        {
            throw SurfaceException.NotFound("comment");
        }

        await comments.DeleteAsync(entity, moderation: false, context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> TagsAsync(HttpContext context, IConduitReader reader)
        => Results.Json(new { tags = await reader.TagsAsync(context.RequestAborted).ConfigureAwait(false) });

    // ---- shapes

    private static object User(Account account, IAccessTokens tokens)
        => new { email = account.Email, token = tokens.Issue(account), username = account.Username, bio = account.Bio, image = account.Image };

    private static object Profile(ProfileView p) => new { username = p.Username, bio = p.Bio, image = p.Image, following = p.Following };

    private static object Article(ArticleView a) => new
    {
        slug = a.Slug,
        title = a.Title,
        description = a.Description,
        body = a.Body,
        tagList = a.TagList,
        createdAt = Time(a.CreatedAt),
        updatedAt = Time(a.UpdatedAt),
        favorited = a.Favorited,
        favoritesCount = a.FavoritesCount,
        author = Profile(a.Author),
    };

    // A list item has no body (the RealWorld specification since 2024).
    private static object ListItem(ArticleView a) => new
    {
        slug = a.Slug,
        title = a.Title,
        description = a.Description,
        tagList = a.TagList,
        createdAt = Time(a.CreatedAt),
        updatedAt = Time(a.UpdatedAt),
        favorited = a.Favorited,
        favoritesCount = a.FavoritesCount,
        author = Profile(a.Author),
    };

    private static object Comment(CommentView c) => new { id = c.Number, createdAt = Time(c.CreatedAt), updatedAt = Time(c.UpdatedAt), body = c.Body, author = Profile(c.Author) };

    private static string Time(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    // ---- reading

    private static async Task<IResult> ArticleResultAsync(IConduitReader reader, Guid id, CurrentAccount caller, HttpContext context, int status = StatusCodes.Status200OK)
    {
        var view = await reader.GetArticleAsync(id, caller.Id, context.RequestAborted).ConfigureAwait(false) ?? throw SurfaceException.NotFound("article");
        return Results.Json(new { article = Article(view) }, statusCode: status);
    }

    private static async Task<Article> FindArticleAsync(ArticleService articles, string slug, HttpContext context)
    {
        try
        {
            return await articles.GetBySlugAsync(slug, context.RequestAborted).ConfigureAwait(false);
        }
        catch (EolentException exception) when (exception.Status == StatusCodes.Status404NotFound)
        {
            throw SurfaceException.NotFound("article");
        }
    }

    private static async Task<JsonElement> ReadAsync(HttpContext context, string wrapper)
    {
        JsonElement document;
        try
        {
            document = await JsonSerializer.DeserializeAsync<JsonElement>(context.Request.Body, cancellationToken: context.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            throw SurfaceException.BadBody();
        }

        return document.ValueKind == JsonValueKind.Object && document.TryGetProperty(wrapper, out var inner) && inner.ValueKind == JsonValueKind.Object
            ? inner
            : throw new SurfaceException(422, wrapper, "can't be blank");
    }

    private static string? Text(JsonElement body, string name)
        => !body.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null ? null
            : value.ValueKind == JsonValueKind.String ? value.GetString() : throw new SurfaceException(422, name, "is invalid");

    private static string? Patch(JsonElement body, string name, HashSet<string> cleared)
    {
        if (body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Null)
        {
            cleared.Add(name);
            return null;
        }

        return Text(body, name);
    }

    private static List<string>? Tags(JsonElement body, bool allowNull)
    {
        if (!body.TryGetProperty("tagList", out var value) || (allowNull && value.ValueKind == JsonValueKind.Null))
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(static t => t.ValueKind != JsonValueKind.String))
        {
            throw new SurfaceException(422, "tagList", "is invalid");
        }

        return [.. value.EnumerateArray().Select(static t => t.GetString()!)];
    }

    private static string? Query(Microsoft.Extensions.Primitives.StringValues value) => string.IsNullOrEmpty(value) ? null : value.ToString();

    private static (int Offset, int Limit) Paging(HttpRequest request)
    {
        var offset = 0;
        var limit = DefaultLimit;
        if (request.Query.TryGetValue("offset", out var o) && !string.IsNullOrEmpty(o) && (!int.TryParse(o, NumberStyles.None, CultureInfo.InvariantCulture, out offset) || offset < 0))
        {
            throw new SurfaceException(422, "offset", "is invalid");
        }

        if (request.Query.TryGetValue("limit", out var l) && !string.IsNullOrEmpty(l) && (!int.TryParse(l, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit < 1))
        {
            throw new SurfaceException(422, "limit", "is invalid");
        }

        return (offset, Math.Min(limit, MaxLimit));
    }
}
